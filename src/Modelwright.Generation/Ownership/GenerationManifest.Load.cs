using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Modelwright.Core;
using ManifestReasons = Modelwright.Generation.GenerationDiagnostics.ManifestReasons;

namespace Modelwright.Generation;

internal sealed partial record GenerationManifest
{
    /// <summary>Loads and validates manifest entries, optionally inspecting all of their destinations on disk.</summary>
    internal static bool TryLoad(
        GenerationPathPolicy policy,
        ValidatedGenerationPath manifestPath,
        bool inspectOwnedPaths,
        CancellationToken cancellationToken,
        out LoadedManifest manifest,
        [NotNullWhen(false)] out Diagnostic? error
    )
    {
        manifest = default;
        byte[]? content;
        ManifestEntry[] entries;
        try
        {
            content = GenerationFiles.Read(manifestPath.FullPath);
            entries = Parse(content);
        }
        catch (DuplicateStableOutputIdException exception)
        {
            error = GenerationDiagnostics.DuplicateStableOutputId(exception.StableId, manifestPath.RelativePath);
            return false;
        }
        catch (JsonException exception)
        {
            error = GenerationDiagnostics.InvalidOwnershipManifest(manifestPath, exception.Message);
            return false;
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            error = GenerationDiagnostics.IoError(manifestPath.OriginalPath, exception);
            return false;
        }

        ValidatedGenerationPath[] ownedPaths = entries.Length == 0 ? [] : new ValidatedGenerationPath[entries.Length];
        for (var index = 0; index < entries.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[index];
            ValidatedGenerationPath? path;
            if (inspectOwnedPaths)
            {
                if (!policy.TryValidate(entry.Path, policy.OwnedKind(entry), out path, out error))
                {
                    if (!GenerationPathPolicy.TryNormalizeFilePath(entry.Path, out _))
                        error = InvalidOwnedPath(manifestPath, entry.Path, error);
                    return false;
                }
            }
            // Standalone validation inspects only the files it selects after checking the whole manifest.
            else if (!policy.TryDescribeOwnershipPath(entry, out path, out error))
            {
                error = InvalidOwnedPath(manifestPath, entry.Path, error);
                return false;
            }

            if (path.RelativePath != entry.Path)
            {
                error = GenerationDiagnostics.InvalidOwnershipManifest(manifestPath, ManifestReasons.NonCanonicalOwnedPath(entry.Path));
                return false;
            }
            ownedPaths[index] = path;
        }

        if (GenerationPathPolicy.ValidateDistinct(ownedPaths) is { } collision)
        {
            error = GenerationDiagnostics.InvalidOwnershipManifest(manifestPath, ManifestReasons.InconsistentOwnership(collision));
            return false;
        }

        manifest = new(content, entries, ownedPaths);
        error = null;
        return true;
    }

    /// <summary>Reports an invalid owned path as an error in the manifest that declared it.</summary>
    private static Diagnostic InvalidOwnedPath(ValidatedGenerationPath manifestPath, string path, Diagnostic error) =>
        GenerationDiagnostics.InvalidOwnershipManifest(manifestPath, ManifestReasons.InvalidOwnedPath(path, error));

    internal readonly record struct LoadedManifest(byte[]? Content, ManifestEntry[] Entries, ValidatedGenerationPath[] OwnedPaths);
}
