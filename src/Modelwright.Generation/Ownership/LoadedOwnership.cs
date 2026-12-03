using System.Diagnostics.CodeAnalysis;
using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>The recorded ownership of one run: the path policy, the loaded manifest and the way to read each owned file.</summary>
/// <remarks>Planning and standalone validation both load it, so they agree on how ownership is established and read.</remarks>
internal sealed class LoadedOwnership
{
    private readonly GenerationManifest.LoadedManifest manifest;

    private LoadedOwnership(
        string canonicalRoot,
        GenerationPathPolicy policy,
        ValidatedGenerationPath manifestPath,
        GenerationManifest.LoadedManifest manifest
    ) => (CanonicalRoot, Policy, ManifestPath, this.manifest) = (canonicalRoot, policy, manifestPath, manifest);

    internal string CanonicalRoot { get; }
    internal GenerationPathPolicy Policy { get; }
    internal ValidatedGenerationPath ManifestPath { get; }
    internal byte[]? ManifestContent => manifest.Content;
    internal int Count => manifest.Entries.Length;

    /// <summary>Resolves the root, builds the path policy and loads the manifest, or reports why ownership cannot be established.</summary>
    /// <remarks>With <c>inspectOwnedPaths</c> every owned destination is inspected on disk now; otherwise that is left to the files a caller reads.</remarks>
    internal static bool TryOpen(
        GenerationPathOptions options,
        string? root,
        string? defaultRoot,
        bool inspectOwnedPaths,
        CancellationToken cancellationToken,
        [NotNullWhen(true)] out LoadedOwnership? ownership,
        [NotNullWhen(false)] out Diagnostic? error
    )
    {
        ownership = null;
        // An I/O failure is reported against whatever ownership loading was working on when it happened.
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

            ownership = new(canonicalRoot, policy, manifestPath, manifest);
            return true;
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            error = GenerationDiagnostics.IoError(currentPath, exception);
            return false;
        }
    }

    /// <summary>Describes one manifest entry with its validated path, without reading the file.</summary>
    internal OwnedOutput Describe(int index) => new(manifest.OwnedPaths[index], null, manifest.Entries[index], null);

    /// <summary>Reads the file of a described entry and checks it against the entry.</summary>
    /// <remarks>
    /// A missing file is not an error here: the result's <see cref="OwnedOutput.Content"/> is null and the caller decides, because planning can
    /// recreate it while standalone validation reports it. <paramref name="error"/> is an I/O failure or an integrity violation.
    /// </remarks>
    internal OwnedOutput Read(OwnedOutput described, out Diagnostic? error)
    {
        error = null;
        try
        {
            var content = GenerationFiles.Read(described.Path.FullPath);
            if (content is null)
                return described;
            error = OwnedFileIntegrity.Check(described.Entry, ManifestPath, content, out var regions);
            return described with { Content = content, Regions = regions };
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            error = GenerationDiagnostics.IoError(described.Path.RelativePath, exception);
            return described;
        }
    }
}
