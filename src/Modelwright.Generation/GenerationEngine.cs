using System.Text;
using System.Text.Json;
using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>Runs registered transformations and plans their text outputs.</summary>
public sealed partial class GenerationEngine(GenerationPathOptions paths, string? defaultRoot = null)
{
    private readonly List<(string Name, Action<WorkspaceSnapshot, GenerationEmissionContext> Run)> transformations = [];

    /// <summary>Registers a transformation to run in registration order on each valid workspace.</summary>
    public GenerationEngine RegisterTransformation(string name, Action<WorkspaceSnapshot, GenerationEmissionContext> transformation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(transformation);
        transformations.Add((name, transformation));
        return this;
    }

    /// <summary>Plans the whole workspace without modifying the repository.</summary>
    public GenerationPlan Plan(WorkspaceSnapshot workspace, string? root = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var diagnostics = new List<Diagnostic>(workspace.Diagnostics);
        if (!workspace.IsValid)
            return new(diagnostics);

        string? currentPath = root ?? defaultRoot;
        try
        {
            var canonicalRoot = GenerationRoot.Resolve(root, defaultRoot);
            if (!GenerationPathPolicy.TryCreate(canonicalRoot, paths, out var policy, out var error))
                return Failure(error);
            currentPath = paths.ManifestPath;
            if (!policy.TryValidate(currentPath, GenerationDestinationKind.Manifest, out var manifestPath, out error))
                return Failure(error);

            var manifestBytes = GenerationFiles.Read(manifestPath.FullPath);
            ManifestEntry[] manifest;
            try
            {
                manifest = GenerationManifest.Read(manifestBytes);
            }
            catch (DuplicateStableOutputIdException exception)
            {
                return Failure(exception.ToDiagnostic(manifestPath.RelativePath));
            }
            catch (JsonException exception)
            {
                return Failure(ManifestError(manifestPath, exception.Message));
            }

            var owned = new Dictionary<string, OwnedOutput>(StringComparer.OrdinalIgnoreCase);
            var ownedPaths = new List<ValidatedGenerationPath>();
            foreach (var entry in manifest)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!policy.TryValidate(entry.Path, GenerationDestinationKind.Output, out var path, out error))
                    return Failure(error);
                if (path.RelativePath != entry.Path)
                    return Failure(ManifestError(manifestPath, $"Owned path '{entry.Path}' is not canonical."));
                ownedPaths.Add(path);
            }

            if (GenerationPathPolicy.ValidateDistinct(ownedPaths) is { } collision)
                return Failure(ManifestError(manifestPath, $"Inconsistent ownership at '{collision.Path}': {collision.Message}"));

            for (var index = 0; index < manifest.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = ownedPaths[index];
                currentPath = path.RelativePath;
                var existing = GenerationFiles.Read(path.FullPath);
                var entry = manifest[index];
                RegionOutput? regions = null;
                if (existing is not null)
                {
                    string? hash;
                    if (entry.Mode == GenerationManifest.PreserveRegionsMode)
                    {
                        string text;
                        try
                        {
                            text = GenerationManifest.Utf8.GetString(existing);
                        }
                        catch (DecoderFallbackException)
                        {
                            return Failure(StructureModified(currentPath));
                        }
                        var parsed = ProtectedRegionParser.Parse(text, currentPath);
                        if (parsed.Diagnostics.Count != 0)
                            return Failure(parsed.Diagnostics[0]);
                        regions = new(text, parsed.Regions);
                        hash = regions.StructuralHash();
                    }
                    else
                    {
                        hash = OverwriteHash(existing);
                    }
                    if (hash != entry.StructuralHash)
                        return Failure(StructureModified(currentPath));
                    if (regions is not null && (regions.Regions.Count != entry.RegionBaselines!.Count ||
                        regions.Regions.Any(region => !entry.RegionBaselines.ContainsKey(region.Id))))
                        return Failure(ManifestError(manifestPath, $"Region baselines do not match the owned structure of '{currentPath}'."));
                }
                owned.Add(path.RelativePath, new(path, existing, entry, regions));
            }

            var emissions = new List<GenerationEmission>();
            foreach (var (name, run) in transformations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    run(workspace, new GenerationEmissionContext(emissions, name));
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return Failure(RenderError(name, null, null, exception));
                }
            }

            var destinations = new List<(ValidatedGenerationPath Path, GenerationEmission Emission)>(emissions.Count);
            foreach (var emission in emissions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!policy.TryValidate(emission.Path, GenerationDestinationKind.Output, out var path, out error))
                    return Failure(error with { Transformation = emission.Transformation });
                destinations.Add((path, emission));
            }
            destinations.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path.RelativePath, right.Path.RelativePath));
            for (var index = 1; index < destinations.Count; index++)
            {
                var relativePath = destinations[index].Path.RelativePath;
                if (relativePath == destinations[index - 1].Path.RelativePath)
                    return Failure(new("GEN007", DiagnosticSeverity.Error, "The destination was emitted more than once.", Path: relativePath));
            }

            if (GenerationPathPolicy.ValidateDistinct(destinations.Select(destination => destination.Path)) is { } duplicate)
                return Failure(duplicate);

            var identities = new OutputIdentities(owned);
            foreach (var (path, emission) in destinations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (identities.AddDestination(path, emission) is { } duplicateId)
                    return Failure(duplicateId);
            }

            var files = new List<PlannedFile>();
            List<PlannedFile>? reuseAfterMoves = null;
            var entries = new List<ManifestEntry>(destinations.Count);
            foreach (var (path, emission) in destinations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                currentPath = path.RelativePath;
                if (identities.Match(currentPath, emission, out var previous, out var atDestination) is { } conflict)
                    return Failure(conflict);
                if (atDestination is null && GenerationFileSystem.GetAttributesIfPresent(path.FullPath) is not null)
                {
                    if (emission.Mode == GenerationMode.CreateOnly)
                    {
                        files.Add(PlannedFile.SkipUnowned(path));
                        continue;
                    }
                    return Failure(new("GEN008", DiagnosticSeverity.Error, "The destination exists and is not owned by the manifest.",
                        Path: currentPath, Transformation: emission.Transformation));
                }

                var existing = atDestination?.Content;
                var moveFrom = previous is not null && previous.Path.RelativePath != currentPath ? previous.Path.RelativePath : null;
                // Keep the move's source intact until its new destination has been written.
                var writes = previous is null && atDestination is not null ? reuseAfterMoves ??= [] : files;

                if (emission.Mode == GenerationMode.CreateOnly && existing is not null)
                {
                    if (atDestination?.Regions is { } released)
                        foreach (var region in released.Regions)
                            if (region.Enabled)
                                diagnostics.Add(new("GEN005", DiagnosticSeverity.Warning,
                                    $"Enabled region '{region.Id}' will no longer be managed; its contents will be preserved.",
                                    Path: currentPath, Identifier: region.Id, Transformation: emission.Transformation));
                    files.Add(new(path, GenerationDestinationKind.Output, existing, existing));
                    continue;
                }

                string text;
                try
                {
                    text = GenerationManifest.Normalize(emission.Render() ?? throw new InvalidOperationException("Rendering returned null instead of text."));
                    // Reject invalid UTF-16 before parsing or hashing so the renderer receives the diagnostic.
                    GenerationManifest.Utf8.GetByteCount(text);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return Failure(RenderError(emission.Transformation, emission.Template, currentPath, exception));
                }

                if (emission.Mode == GenerationMode.CreateOnly)
                {
                    files.Add(new(path, GenerationDestinationKind.Output, null, GenerationManifest.Utf8.GetBytes(text)));
                    continue;
                }

                var regions = ProtectedRegionParser.Parse(text, currentPath);
                if (regions.Diagnostics.Count != 0)
                    return Failure(regions.Diagnostics[0] with { Transformation = emission.Transformation });
                if (emission.Mode == GenerationMode.Overwrite)
                {
                    if (regions.Regions.Count != 0)
                        return Failure(new("GEN003", DiagnosticSeverity.Error, "Overwrite outputs cannot contain protected-region markers.",
                            Path: currentPath, Identifier: regions.Regions[0].Id, Transformation: emission.Transformation));
                    var content = GenerationManifest.Utf8.GetBytes(text);
                    var entry = GenerationManifest.Overwrite(currentPath, emission, content);
                    if (previous?.Regions is { } oldRegions)
                        RegionOutput.WarnOfRemovedRegions(oldRegions.Regions, entry, diagnostics);
                    writes.Add(new(path, GenerationDestinationKind.Output, existing, content, moveFrom));
                    entries.Add(entry);
                }
                else
                {
                    var candidate = new RegionOutput(text, regions.Regions);
                    // Merging changes only the state tokens and bodies; neither affects the structural hash.
                    var entry = GenerationManifest.PreserveRegions(currentPath, emission, candidate.StructuralHash(), candidate.Baselines());
                    var merged = previous?.Regions is { } oldRegions
                        ? candidate.Merge(oldRegions, previous.Entry, entry, diagnostics)
                        : text;
                    writes.Add(new(path, GenerationDestinationKind.Output, existing, GenerationManifest.Utf8.GetBytes(merged), moveFrom));
                    entries.Add(entry);
                }
            }

            if (reuseAfterMoves is not null)
                files.AddRange(reuseAfterMoves);

            foreach (var stale in owned.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => item.Value))
            {
                if (identities.IsFinalPath(stale.Path.RelativePath))
                    continue;
                if (!identities.IsContinuing(stale.Entry))
                    stale.Regions?.WarnOfStaleDeletion(stale.Entry, diagnostics);
                files.Add(new(stale.Path, GenerationDestinationKind.Output, stale.Content, null));
            }

            files.Add(new(manifestPath, GenerationDestinationKind.Manifest, manifestBytes, GenerationManifest.Write(entries)));
            return new(diagnostics, policy, files);
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            return Failure(GenerationFiles.IoError(currentPath, exception));
        }

        GenerationPlan Failure(Diagnostic diagnostic) => new(diagnostics.Append(diagnostic));
    }

    private static string? OverwriteHash(byte[] content)
    {
        try
        {
            var text = GenerationManifest.Utf8.GetString(content);
            return text.Contains('\r') ? GenerationManifest.HashText(text) : GenerationManifest.Hash(content);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static Diagnostic StructureModified(string path) =>
        new("GEN001", DiagnosticSeverity.Error, "The owned file differs from its generated structure.", Path: path);

    private sealed record OwnedOutput(ValidatedGenerationPath Path, byte[]? Content, ManifestEntry Entry, RegionOutput? Regions);

    private static Diagnostic ManifestError(ValidatedGenerationPath path, string message) =>
        new("GEN012", DiagnosticSeverity.Error, $"Invalid ownership manifest: {message}", Path: path.RelativePath);

    private static Diagnostic RenderError(string transformation, string? template, string? path, Exception exception) =>
        new("GEN014", DiagnosticSeverity.Error,
            $"Transformation '{transformation}'{(template is null ? "" : $" (template '{template}')")} failed: {exception.Message}",
            Path: path, Transformation: transformation);
}
