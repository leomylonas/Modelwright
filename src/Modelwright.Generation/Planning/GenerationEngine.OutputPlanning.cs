using Modelwright.Core;

namespace Modelwright.Generation;

public sealed partial class GenerationEngine
{
    /// <summary>The state shared by the steps of one planning run.</summary>
    private sealed class PlanState(GenerationPathPolicy policy, string canonicalRoot, bool useCrLf, bool schemaOnly, List<Diagnostic> diagnostics)
    {
        internal GenerationPathPolicy Policy { get; } = policy;
        internal string CanonicalRoot { get; } = canonicalRoot;
        internal bool UseCrLf { get; } = useCrLf;
        internal bool SchemaOnly { get; } = schemaOnly;
        internal List<Diagnostic> Diagnostics { get; } = diagnostics;
        internal Dictionary<string, OwnedOutput> Owned { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal List<PlannedFile> Files { get; } = [];
        internal List<ManifestEntry> Entries { get; } = [];

        /// <summary>Writes that must wait until every move has written its new destination, so a move's source stays intact.</summary>
        internal List<PlannedFile>? WritesAfterMoves { get; set; }

        /// <summary>The root-relative path being planned, reported if an I/O failure interrupts planning.</summary>
        internal string? CurrentPath { get; set; }
    }

    /// <summary>The formatted candidate before merging and the final text after merging and formatting.</summary>
    private readonly record struct FormattedOutput(RegionOutput Candidate, RegionOutput Final);

    /// <summary>Plans every emitted output in destination order, adding its file, manifest entry and warnings to the state.</summary>
    private async Task<Diagnostic?> PlanOutputsAsync(
        PlanState state,
        List<(ValidatedGenerationPath Path, GenerationEmission Emission)> destinations,
        OutputIdentities identities,
        CancellationToken cancellationToken
    )
    {
        state.Entries.EnsureCapacity(destinations.Count);
        foreach (var (path, emission) in destinations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await PlanOutputAsync(state, path, emission, identities, cancellationToken).ConfigureAwait(false) is { } error)
                return error;
        }

        if (state.WritesAfterMoves is not null)
            state.Files.AddRange(state.WritesAfterMoves);
        return null;
    }

    /// <summary>Plans one emitted output: ownership matching, rendering, formatting, merging and its manifest entry.</summary>
    private async Task<Diagnostic?> PlanOutputAsync(
        PlanState state,
        ValidatedGenerationPath path,
        GenerationEmission emission,
        OutputIdentities identities,
        CancellationToken cancellationToken
    )
    {
        var currentPath = state.CurrentPath = path.RelativePath;
        if (identities.Match(currentPath, emission, out var previous, out var atDestination) is { } conflict)
            return conflict;
        if (atDestination is null && GenerationFileSystem.GetAttributesIfPresent(path.FullPath) is not null)
        {
            if (emission.Mode != OutputMode.CreateOnly)
                return GenerationDiagnostics.UnownedDestination(currentPath, emission.Transformation);
            state.Files.Add(PlannedFile.SkipUnowned(path));
            return null;
        }

        var existing = atDestination?.Content;
        var moveFrom = previous is not null && previous.Path.RelativePath != currentPath ? previous.Path.RelativePath : null;

        if (emission.Mode == OutputMode.CreateOnly && existing is not null)
        {
            // Taking an existing managed file out of ownership preserves its content, including any custom bodies.
            if (atDestination?.Regions is { } released)
                foreach (var region in released.Regions)
                    if (region.Enabled)
                        state.Diagnostics.Add(GenerationDiagnostics.RegionUnmanaged(currentPath, region.Id, emission.Transformation));
            state.Files.Add(new(path, GenerationDestinationKind.Output, existing, existing));
            return null;
        }

        string text;
        try
        {
            text = TextLines.NormalizeLf(emission.Render() ?? throw new InvalidOperationException(GenerationDiagnostics.RenderingReturnedNull));
            // Reject invalid UTF-16 before parsing or hashing so the renderer receives the diagnostic.
            GenerationManifest.Utf8.GetByteCount(text);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return GenerationDiagnostics.RenderError(emission.Transformation, emission.Template, currentPath, exception);
        }

        if (emission.Mode == OutputMode.CreateOnly)
        {
            // Create-only output is unmanaged, so its text has no regions and nothing is merged or recorded.
            var (scaffold, scaffoldError) = await FormatAsync(state, currentPath, emission, new(text, []), null, cancellationToken).ConfigureAwait(false);
            if (scaffoldError is not null)
                return scaffoldError;
            var canonicalScaffold = GenerationManifest.Utf8.GetBytes(scaffold.Final.Text);
            state.Files.Add(new(path, GenerationDestinationKind.Output, null, WithOutputLineEndings(canonicalScaffold, state.UseCrLf)));
            return null;
        }

        var regions = ProtectedRegionParser.Parse(text, currentPath);
        if (regions.Diagnostics.Count != 0)
            return regions.Diagnostics[0] with { Transformation = emission.Transformation };
        if (emission.Mode == OutputMode.Overwrite && regions.Regions.Count != 0)
            return GenerationDiagnostics.MarkersInOverwriteOutput(currentPath, regions.Regions[0].Id, emission.Transformation);

        var (formatted, formatError) = await FormatAsync(state, currentPath, emission, new(text, regions.Regions), previous, cancellationToken)
            .ConfigureAwait(false);
        if (formatError is not null)
            return formatError;

        var canonical = GenerationManifest.Utf8.GetBytes(formatted.Final.Text);
        var content = WithOutputLineEndings(canonical, state.UseCrLf);
        ManifestEntry entry;
        if (emission.Mode == OutputMode.Overwrite)
        {
            entry = GenerationManifest.Overwrite(currentPath, emission, canonical);
            if (previous?.Regions is { } replaced)
                RegionOutput.WarnOfRemovedRegions(replaced.Regions, currentPath, emission.Transformation, state.Diagnostics);
        }
        else
        {
            // The structure is final, but the pre-merge candidate supplies defaults for enabled regions.
            entry = GenerationManifest.PreserveRegions(currentPath, emission, formatted.Final.StructuralHash(), formatted.Final.Baselines(formatted.Candidate));
            previous?.Regions?.WarnOfResetRegions(previous.Entry, entry, state.Diagnostics);
        }

        // Keep the move's source intact until its new destination has been written.
        var writes = previous is null && atDestination is not null ? state.WritesAfterMoves ??= [] : state.Files;
        writes.Add(new(path, GenerationDestinationKind.Output, existing, content, moveFrom));
        state.Entries.Add(entry);
        return null;
    }

    /// <summary>Formats a rendered output before and after merging the enabled region bodies of its previous version.</summary>
    private async Task<(FormattedOutput Result, Diagnostic? Error)> FormatAsync(
        PlanState state,
        string currentPath,
        GenerationEmission emission,
        RegionOutput rendered,
        OwnedOutput? previous,
        CancellationToken cancellationToken
    )
    {
        // Create-only output is unmanaged, so marker text has no special meaning to its formatters.
        var markersAreOperative = emission.Mode != OutputMode.CreateOnly;
        var context = new GenerationFormattingContext(currentPath, state.CanonicalRoot);
        var (candidate, beforeError) = await formatting
            .ApplyAsync(rendered, FormatterStage.BeforeMerge, context, emission.Transformation, cancellationToken, markersAreOperative)
            .ConfigureAwait(false);
        if (beforeError is not null)
            return (default, beforeError);

        var merged = candidate;
        if (emission.Mode == OutputMode.PreserveRegions && previous?.Regions is { } oldRegions)
        {
            var mergedText = candidate.Merge(oldRegions, currentPath, emission.Transformation, state.Diagnostics);
            if (mergedText != candidate.Text)
            {
                // Splicing bodies or changing enabled tokens shifts ranges needed by formatting and hashing.
                var parsed = ProtectedRegionParser.Parse(mergedText, currentPath);
                if (parsed.Diagnostics.Count != 0)
                    return (default, parsed.Diagnostics[0] with { Transformation = emission.Transformation });
                merged = new(mergedText, parsed.Regions);
            }
        }

        var (final, afterError) = await formatting
            .ApplyAsync(merged, FormatterStage.AfterMerge, context, emission.Transformation, cancellationToken, markersAreOperative)
            .ConfigureAwait(false);
        return (new(candidate, final), afterError);
    }
}
