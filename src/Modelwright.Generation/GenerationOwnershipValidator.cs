using System.Text.Json;
using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>Checks recorded ownership without loading models, running generation, or writing files.</summary>
public sealed class GenerationOwnershipValidator(
    GenerationPathOptions paths,
    string? defaultRoot = null
)
{
    /// <summary>Validates all managed files, or only the selected root-relative file, against the manifest.</summary>
    /// <remarks>The manifest is always checked. A file not listed in it, including create-only output, is unowned.</remarks>
    public GenerationOwnershipValidationResult ValidateOwnership(
        string? file = null,
        string? root = null,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidatedGenerationPath manifestPath;
        GenerationPathPolicy policy;
        ManifestEntry[] manifest;
        string? currentPath = root ?? defaultRoot;
        try
        {
            var canonicalRoot = GenerationRoot.Resolve(root, defaultRoot);
            if (
                !GenerationPathPolicy.TryCreate(
                    canonicalRoot,
                    paths,
                    out var createdPolicy,
                    out var error
                )
            )
                return new([error]);
            policy = createdPolicy;
            currentPath = paths.ManifestPath;
            if (
                !policy.TryValidate(
                    currentPath,
                    GenerationDestinationKind.Manifest,
                    out var validatedManifest,
                    out error
                )
            )
                return new([error]);
            manifestPath = validatedManifest;
            try
            {
                manifest = GenerationManifest.Read(GenerationFiles.Read(manifestPath.FullPath));
            }
            catch (DuplicateStableOutputIdException exception)
            {
                return new([exception.ToDiagnostic(manifestPath.RelativePath)]);
            }
            catch (JsonException exception)
            {
                return new([OwnedFileIntegrity.ManifestError(manifestPath, exception.Message)]);
            }
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            return new([GenerationFiles.IoError(currentPath, exception)]);
        }

        var ownedPaths = new ValidatedGenerationPath[manifest.Length];
        for (var index = 0; index < manifest.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = manifest[index].Path;
            if (
                !policy.TryDescribeOwnershipPath(
                    manifest[index],
                    out var destination,
                    out var error
                )
            )
                return new([
                    OwnedFileIntegrity.ManifestError(
                        manifestPath,
                        $"Invalid owned path '{path}': {error.Message}"
                    ),
                ]);
            if (destination.RelativePath != path)
                return new([
                    OwnedFileIntegrity.ManifestError(
                        manifestPath,
                        $"Owned path '{path}' is not canonical."
                    ),
                ]);
            ownedPaths[index] = destination;
        }

        if (GenerationPathPolicy.ValidateDistinct(ownedPaths) is { } collision)
            return new([
                OwnedFileIntegrity.ManifestError(
                    manifestPath,
                    $"Inconsistent ownership at '{collision.Path}': {collision.Message}"
                ),
            ]);

        string? selectedPath = null;
        if (file is not null && !GenerationPathPolicy.TryNormalizeFilePath(file, out selectedPath))
            return new([
                new(
                    "GEN011",
                    DiagnosticSeverity.Error,
                    "The selected file must be a valid root-relative file path.",
                    Path: file
                ),
            ]);

        var diagnostics = new List<Diagnostic>();
        for (var index = 0; index < manifest.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (selectedPath is not null && ownedPaths[index].RelativePath != selectedPath)
                continue;
            CheckFile(
                policy,
                manifestPath,
                ownedPaths[index],
                manifest[index],
                diagnostics,
                cancellationToken
            );
            if (selectedPath is not null)
                return new(diagnostics);
        }
        return new(diagnostics, unownedPath: selectedPath);
    }

    private static void CheckFile(
        GenerationPathPolicy policy,
        ValidatedGenerationPath manifestPath,
        ValidatedGenerationPath path,
        ManifestEntry entry,
        List<Diagnostic> diagnostics,
        CancellationToken cancellationToken
    )
    {
        if (policy.Inspect(path) is { } pathError)
        {
            diagnostics.Add(pathError);
            return;
        }

        byte[]? content;
        try
        {
            content = GenerationFiles.Read(path.FullPath);
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            diagnostics.Add(GenerationFiles.IoError(path.RelativePath, exception));
            return;
        }
        if (content is null)
        {
            diagnostics.Add(
                new(
                    "GEN006",
                    DiagnosticSeverity.Error,
                    "The owned file is missing.",
                    Path: entry.Path,
                    Transformation: entry.Transformation
                )
            );
            return;
        }
        if (
            OwnedFileIntegrity.Check(entry, manifestPath, content, out var regions) is
            { } integrityError
        )
        {
            diagnostics.Add(integrityError);
            return;
        }
        if (regions is null)
            return;
        foreach (var region in regions.Regions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (
                !region.Enabled
                && GenerationManifest.HashText(regions.Text.AsSpan()[region.Body])
                    != entry.RegionBaselines![region.Id]
            )
            {
                diagnostics.Add(
                    new(
                        "GEN002",
                        DiagnosticSeverity.Error,
                        $"Disabled region '{region.Id}' differs from its generated default.",
                        Path: entry.Path,
                        Identifier: region.Id,
                        Transformation: entry.Transformation
                    )
                );
            }
        }
    }
}

/// <summary>Ownership diagnostics and, for a selected file, its unowned path if it is not managed.</summary>
public sealed class GenerationOwnershipValidationResult
{
    internal GenerationOwnershipValidationResult(
        IEnumerable<Diagnostic> diagnostics,
        string? unownedPath = null
    )
    {
        Diagnostics = Diagnostic.Sorted(diagnostics);
        UnownedPath = unownedPath;
    }

    /// <summary>Diagnostics in deterministic order.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Whether ownership validation completed without an error.</summary>
    public bool IsValid => Diagnostics.Count == 0;

    /// <summary>The canonical path of an explicitly selected file absent from the manifest; otherwise null.</summary>
    public string? UnownedPath { get; }
}
