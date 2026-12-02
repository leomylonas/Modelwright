using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>Checks recorded ownership without loading models, running generation, or writing files.</summary>
/// <param name="paths">The path policy configuration for the manifest and its managed files.</param>
/// <param name="defaultRoot">The repository root to use when the call does not supply an override.</param>
public sealed class GenerationOwnershipValidator(GenerationPathOptions paths, string? defaultRoot = null)
{
    /// <summary>Validates all managed files, or only the selected root-relative file, against the manifest.</summary>
    /// <remarks>The manifest is always checked. A file not listed in it, including create-only output, is unowned.</remarks>
    public GenerationOwnershipValidationResult ValidateOwnership(string? file = null, string? root = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidatedGenerationPath manifestPath;
        GenerationPathPolicy policy;
        string? currentPath = root ?? defaultRoot;
        try
        {
            var canonicalRoot = GenerationRoot.Resolve(root, defaultRoot);
            if (!GenerationPathPolicy.TryCreate(canonicalRoot, paths, out var createdPolicy, out var error))
                return new([error]);
            policy = createdPolicy;
            currentPath = paths.ManifestPath;
            if (!policy.TryValidate(currentPath, GenerationDestinationKind.Manifest, out var validatedManifest, out error))
                return new([error]);
            manifestPath = validatedManifest;
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            return new([GenerationDiagnostics.IoError(currentPath, exception)]);
        }

        if (!GenerationManifest.TryLoad(policy, manifestPath, inspectOwnedPaths: false, cancellationToken, out var manifest, out var manifestError))
            return new([manifestError]);
        var (_, entries, ownedPaths) = manifest;

        string? selectedPath = null;
        if (file is not null && !GenerationPathPolicy.TryNormalizeFilePath(file, out selectedPath))
            return new([GenerationDiagnostics.InvalidPath(file, GenerationDiagnostics.PathReasons.InvalidSelectedPath)]);

        var diagnostics = new List<Diagnostic>();
        for (var index = 0; index < entries.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (selectedPath is not null && ownedPaths[index].RelativePath != selectedPath)
                continue;
            CheckFile(policy, manifestPath, ownedPaths[index], entries[index], diagnostics, cancellationToken);
            if (selectedPath is not null)
                return new(diagnostics);
        }
        return new(diagnostics, unownedPath: selectedPath);
    }

    /// <summary>Validates a selected file's destination, generated structure and disabled-region defaults.</summary>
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
        RegionOutput? regions;
        Diagnostic? integrityError;
        try
        {
            integrityError = OwnedFileIntegrity.ReadAndCheck(entry, manifestPath, path, out content, out regions);
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            diagnostics.Add(GenerationDiagnostics.IoError(path.RelativePath, exception));
            return;
        }
        // Planning can recreate a missing managed file, but standalone validation reports it as an error.
        if (content is null)
        {
            diagnostics.Add(GenerationDiagnostics.OwnedFileMissing(entry));
            return;
        }
        if (integrityError is not null)
        {
            diagnostics.Add(integrityError);
            return;
        }
        if (regions is null)
            return;
        // Structural integrity excludes all region bodies; only disabled bodies must match their defaults.
        foreach (var region in regions.Regions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!region.Enabled && GenerationManifest.HashText(regions.Text.AsSpan()[region.Body]) != entry.RegionBaselines![region.Id])
                diagnostics.Add(GenerationDiagnostics.DisabledRegionChanged(region.Id, entry));
        }
    }
}

/// <summary>Ownership diagnostics and, for a selected file, its unowned path if it is not managed.</summary>
public sealed class GenerationOwnershipValidationResult
{
    /// <summary>Captures sorted diagnostics and the normalized path of an unowned selection, if any.</summary>
    internal GenerationOwnershipValidationResult(IEnumerable<Diagnostic> diagnostics, string? unownedPath = null)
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
