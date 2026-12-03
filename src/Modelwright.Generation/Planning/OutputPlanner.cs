using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>Plans every emitted output of one run: ownership matching, rendering, formatting, merging and manifest entries.</summary>
/// <param name="formatting">The registered formatters.</param>
/// <param name="state">The run state that receives planned files, entries and warnings.</param>
/// <param name="identities">The stable-ID and destination matching shared with schema and stale-file planning.</param>
internal sealed class OutputPlanner(GenerationFormatting formatting, PlanState state, OutputIdentities identities)
{
    /// <summary>The staged candidate, final text and bodies exempt from CRLF conversion.</summary>
    private readonly record struct FormattedOutput(RegionOutput Candidate, RegionOutput Final, List<int>? PreservedBodies);

    /// <summary>Plans every emitted output in destination order, adding its file, manifest entry and warnings to the state.</summary>
    internal async Task<Diagnostic?> PlanAsync(
        List<(ValidatedGenerationPath Path, GenerationEmission Emission)> destinations,
        CancellationToken cancellationToken
    )
    {
        state.Entries.EnsureCapacity(destinations.Count);
        foreach (var (path, emission) in destinations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await PlanOutputAsync(path, emission, cancellationToken).ConfigureAwait(false) is { } error)
                return error;
        }
        return null;
    }

    /// <summary>Plans one emitted output: ownership matching, rendering, formatting, merging and its manifest entry.</summary>
    private async Task<Diagnostic?> PlanOutputAsync(ValidatedGenerationPath path, GenerationEmission emission, CancellationToken cancellationToken)
    {
        var currentPath = state.CurrentPath = path.RelativePath;
        if (identities.Match(currentPath, emission, out var previous, out var atDestination) is { } conflict)
            return conflict;
        var decision = OutputDecision.Decide(
            currentPath,
            emission,
            previous,
            atDestination,
            unownedFileAtDestination: atDestination is null && GenerationFileSystem.GetAttributesIfPresent(path.FullPath) is not null
        );
        switch (decision.Action)
        {
            case OutputAction.Reject:
                return decision.Error;
            case OutputAction.SkipUnowned:
                state.Files.Add(PlannedFile.SkipUnowned(path));
                return null;
            case OutputAction.Release:
                // Taking an existing managed file out of ownership preserves its content, including any custom bodies.
                if (atDestination?.Regions is { } released)
                    foreach (var region in released.Regions)
                        if (region.Enabled)
                            state.Diagnostics.Add(GenerationDiagnostics.RegionUnmanaged(currentPath, region.Id, emission.Transformation));
                state.Files.Add(new(path, GenerationDestinationKind.Output, atDestination!.Content, atDestination.Content));
                return null;
            case OutputAction.Scaffold:
                return await PlanScaffoldAsync(path, emission, cancellationToken).ConfigureAwait(false);
            case OutputAction.Write:
                return await PlanWriteAsync(path, emission, previous, atDestination, decision, cancellationToken).ConfigureAwait(false);
            default:
                throw new InvalidOperationException($"Unhandled output action {decision.Action}.");
        }
    }

    /// <summary>Renders a candidate to LF text, or reports why it cannot be rendered.</summary>
    internal static Diagnostic? Render(Func<string?> render, string transformation, string? template, string currentPath, out string text)
    {
        try
        {
            text = TextLines.NormalizeLf(render() ?? throw new InvalidOperationException(GenerationDiagnostics.RenderingReturnedNull));
            // Reject invalid UTF-16 before parsing or hashing so the renderer receives the diagnostic.
            GenerationManifest.Utf8.GetByteCount(text);
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            text = "";
            return GenerationDiagnostics.RenderError(transformation, template, currentPath, exception);
        }
    }

    /// <summary>Plans a create-only output that does not exist yet: unmanaged, so its text has no regions and nothing is merged or recorded.</summary>
    private async Task<Diagnostic?> PlanScaffoldAsync(ValidatedGenerationPath path, GenerationEmission emission, CancellationToken cancellationToken)
    {
        var currentPath = path.RelativePath;
        if (Render(emission.Render, emission.Transformation, emission.Template, currentPath, out var text) is { } renderError)
            return renderError;

        var (scaffold, scaffoldError) = await FormatAsync(
                currentPath,
                emission.Transformation,
                new(text, []),
                markersAreOperative: false,
                null,
                cancellationToken
            )
            .ConfigureAwait(false);
        if (scaffoldError is not null)
            return scaffoldError;
        var canonicalScaffold = GenerationManifest.Utf8.GetBytes(scaffold.Final.Text);
        state.Files.Add(new(path, GenerationDestinationKind.Output, null, state.WithOutputLineEndings(canonicalScaffold)));
        return null;
    }

    /// <summary>Plans a managed output: rendering, region parsing, formatting, merging and its manifest entry.</summary>
    private async Task<Diagnostic?> PlanWriteAsync(
        ValidatedGenerationPath path,
        GenerationEmission emission,
        OwnedOutput? previous,
        OwnedOutput? atDestination,
        OutputDecision decision,
        CancellationToken cancellationToken
    )
    {
        var currentPath = path.RelativePath;
        var existing = atDestination?.Content;
        if (Render(emission.Render, emission.Transformation, emission.Template, currentPath, out var text) is { } renderError)
            return renderError;

        var regions = ProtectedRegionParser.Parse(text, currentPath);
        if (regions.Diagnostics.Count != 0)
            return regions.Diagnostics[0] with { Transformation = emission.Transformation };
        if (emission.Mode == OutputMode.Overwrite && regions.Regions.Count != 0)
            return GenerationDiagnostics.MarkersInOverwriteOutput(currentPath, regions.Regions[0].Id, emission.Transformation);

        var (formatted, formatError) = await FormatAsync(
                currentPath,
                emission.Transformation,
                new(text, regions.Regions),
                markersAreOperative: emission.Mode != OutputMode.CreateOnly,
                mergeFrom: emission.Mode == OutputMode.PreserveRegions ? previous?.Regions : null,
                cancellationToken
            )
            .ConfigureAwait(false);
        if (formatError is not null)
            return formatError;

        byte[] content;
        ManifestEntry entry;
        if (emission.Mode == OutputMode.Overwrite)
        {
            var canonical = GenerationManifest.Utf8.GetBytes(formatted.Final.Text);
            content = state.WithOutputLineEndings(canonical);
            entry = GenerationManifest.Overwrite(currentPath, emission, canonical);
            if (previous?.Regions is { } replaced)
                RegionOutput.WarnOfRemovedRegions(replaced.Regions, currentPath, emission.Transformation, state.Diagnostics);
        }
        else
        {
            content = formatted.PreservedBodies is { } preserved
                ? GenerationManifest.Utf8.GetBytes(formatted.Final.WithCrLfOutside(preserved))
                : state.WithOutputLineEndings(GenerationManifest.Utf8.GetBytes(formatted.Final.Text));
            // The structure is final, but the pre-merge candidate supplies defaults for enabled regions.
            entry = GenerationManifest.PreserveRegions(currentPath, emission, formatted.Final.StructuralHash(), formatted.Final.Baselines(formatted.Candidate));
            previous?.Regions?.WarnOfResetRegions(previous.Entry, entry, state.Diagnostics);
        }

        state.Files.Add(new(path, GenerationDestinationKind.Output, existing, content, decision.MoveFrom) { ReassignsOwnedPath = decision.ReassignsOwnedPath });
        state.Entries.Add(entry);
        return null;
    }

    /// <summary>Formats a rendered output before and after merging the enabled region bodies of its previous version.</summary>
    private async Task<(FormattedOutput Result, Diagnostic? Error)> FormatAsync(
        string currentPath,
        string transformation,
        RegionOutput rendered,
        bool markersAreOperative,
        RegionOutput? mergeFrom,
        CancellationToken cancellationToken
    )
    {
        var context = new GenerationFormattingContext(currentPath, state.CanonicalRoot);
        var (candidate, _, beforeError) = await formatting
            .ApplyAsync(rendered, FormatterStage.BeforeMerge, context, transformation, cancellationToken, markersAreOperative)
            .ConfigureAwait(false);
        if (beforeError is not null)
            return (default, beforeError);

        var merged = candidate;
        List<int>? preservedBodies = null;
        if (mergeFrom is { } oldRegions)
        {
            var mergedText = candidate.Merge(oldRegions, currentPath, transformation, state.Diagnostics, state.UseCrLf, out preservedBodies);
            if (mergedText != candidate.Text)
            {
                // Splicing bodies or changing enabled tokens shifts ranges needed by formatting and hashing.
                var parsed = ProtectedRegionParser.Parse(mergedText, currentPath);
                if (parsed.Diagnostics.Count != 0)
                    return (default, parsed.Diagnostics[0] with { Transformation = transformation });
                merged = new(mergedText, parsed.Regions);
            }
        }

        var (final, afterApplied, afterError) = await formatting
            .ApplyAsync(merged, FormatterStage.AfterMerge, context, transformation, cancellationToken, markersAreOperative)
            .ConfigureAwait(false);
        return (new(candidate, final, afterApplied ? null : preservedBodies), afterError);
    }
}
