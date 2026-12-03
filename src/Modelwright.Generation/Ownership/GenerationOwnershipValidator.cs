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
        if (!LoadedOwnership.TryOpen(paths, root, defaultRoot, inspectOwnedPaths: false, cancellationToken, out var ownership, out var error))
            return new([error]);

        string? selectedPath = null;
        if (file is not null && !GenerationPathPolicy.TryNormalizeFilePath(file, out selectedPath))
            return new([GenerationDiagnostics.InvalidPath(file, GenerationDiagnostics.PathReasons.InvalidSelectedPath)]);

        var diagnostics = new List<Diagnostic>();
        for (var index = 0; index < ownership.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var described = ownership.Describe(index);
            if (selectedPath is not null && !IsSameFile(ownership.CanonicalRoot, described.Path.RelativePath, selectedPath))
                continue;
            CheckFile(ownership, described, diagnostics, cancellationToken);
            if (selectedPath is not null)
                return new(diagnostics);
        }
        return new(diagnostics, unownedPath: selectedPath);
    }

    /// <summary>Decides whether a selected spelling names the owned file, so a distinct file differing only by case is not mistaken for it.</summary>
    /// <remarks>An exact match always counts. A different spelling counts only if the filesystem resolves it to the owned file's stored name.</remarks>
    private static bool IsSameFile(string root, string owned, string selected)
    {
        if (string.Equals(owned, selected, StringComparison.Ordinal))
            return true;
        if (!string.Equals(owned, selected, StringComparison.OrdinalIgnoreCase))
            return false;

        var directory = root;
        var segments = selected.Split('/');
        var ownedSegments = owned.Split('/');
        for (var index = 0; index < segments.Length; index++)
        {
            if (string.Equals(segments[index], ownedSegments[index], StringComparison.Ordinal))
            {
                directory = Path.Combine(directory, segments[index]);
                continue;
            }

            // A listed entry with exactly the selected spelling is a separate file. Otherwise the filesystem must resolve it to the stored name.
            var stored = Path.Combine(directory, ownedSegments[index]);
            var selectedPath = Path.Combine(directory, segments[index]);
            if (!Path.Exists(stored) || !Path.Exists(selectedPath) || ListsExactly(directory, segments[index]))
                return false;
            directory = stored;
        }
        return true;
    }

    private static bool ListsExactly(string directory, string name)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            if (string.Equals(Path.GetFileName(entry), name, StringComparison.Ordinal))
                return true;
        return false;
    }

    /// <summary>Validates a selected file's destination, generated structure and disabled-region defaults.</summary>
    private static void CheckFile(LoadedOwnership ownership, OwnedOutput described, List<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        if (ownership.Policy.Inspect(described.Path) is { } pathError)
        {
            diagnostics.Add(pathError);
            return;
        }

        var (_, content, entry, regions) = ownership.Read(described, out var error);
        if (error is not null)
        {
            diagnostics.Add(error);
            return;
        }
        // Planning can recreate a missing managed file, but standalone validation reports it as an error.
        if (content is null)
        {
            diagnostics.Add(GenerationDiagnostics.OwnedFileMissing(entry));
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
