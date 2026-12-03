using System.Diagnostics.CodeAnalysis;
using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>The recorded ownership of one run: the path policy, the loaded manifest and the way to read each owned file.</summary>
/// <remarks>Planning and standalone validation both open a session, so they agree on how ownership is established and read.</remarks>
internal sealed class OwnershipSession
{
    private OwnershipSession(
        string canonicalRoot,
        GenerationPathPolicy policy,
        ValidatedGenerationPath manifestPath,
        GenerationManifest.LoadedManifest manifest
    ) => (CanonicalRoot, Policy, ManifestPath, Manifest) = (canonicalRoot, policy, manifestPath, manifest);

    internal string CanonicalRoot { get; }
    internal GenerationPathPolicy Policy { get; }
    internal ValidatedGenerationPath ManifestPath { get; }
    internal GenerationManifest.LoadedManifest Manifest { get; }

    /// <summary>Resolves the root, builds the path policy and loads the manifest, or reports why ownership cannot be established.</summary>
    /// <remarks>With <c>inspectOwnedPaths</c> every owned destination is inspected on disk now; otherwise that is left to the files a caller reads.</remarks>
    internal static bool TryOpen(
        GenerationPathOptions options,
        string? root,
        string? defaultRoot,
        bool inspectOwnedPaths,
        CancellationToken cancellationToken,
        [NotNullWhen(true)] out OwnershipSession? session,
        [NotNullWhen(false)] out Diagnostic? error
    )
    {
        session = null;
        // An I/O failure is reported against whatever the session was working on when it happened.
        string? currentPath = root ?? defaultRoot;
        try
        {
            var canonicalRoot = GenerationRoot.Resolve(root, defaultRoot);
            if (!GenerationPathPolicy.TryCreate(canonicalRoot, options, out var policy, out error))
                return false;
            currentPath = options.ManifestPath;
            if (!policy.TryValidateManifest(currentPath, out var manifestPath, out error))
                return false;
            if (!GenerationManifest.TryLoad(policy, manifestPath, inspectOwnedPaths, cancellationToken, out var manifest, out error))
                return false;

            session = new(canonicalRoot, policy, manifestPath, manifest);
            return true;
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            error = GenerationDiagnostics.IoError(currentPath, exception);
            return false;
        }
    }

    /// <summary>Reads the file of one manifest entry and checks it against the entry.</summary>
    /// <remarks>
    /// A missing file is not an error here: <see cref="OwnedFile.Content"/> is null and the caller decides, because planning can
    /// recreate it while standalone validation reports it. <see cref="OwnedFile.Error"/> is an I/O failure or an integrity violation.
    /// </remarks>
    internal OwnedFile Read(int index)
    {
        var entry = Manifest.Entries[index];
        var path = Manifest.OwnedPaths[index];
        try
        {
            var content = GenerationFiles.Read(path.FullPath);
            if (content is null)
                return new(null, null, null);
            var error = OwnedFileIntegrity.Check(entry, ManifestPath, content, out var regions);
            return new(content, regions, error);
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            return new(null, null, GenerationDiagnostics.IoError(path.RelativePath, exception));
        }
    }
}

/// <summary>The outcome of reading one owned file: absent, failed, or present with its parsed regions.</summary>
/// <param name="Content">The file bytes, or null if the file is absent or could not be read.</param>
/// <param name="Regions">The parsed regions of a preserved-region file that passed its checks.</param>
/// <param name="Error">An I/O failure or integrity violation, if any.</param>
internal readonly record struct OwnedFile(byte[]? Content, RegionOutput? Regions, Diagnostic? Error);
