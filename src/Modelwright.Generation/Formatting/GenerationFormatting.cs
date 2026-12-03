using Modelwright.Core;

namespace Modelwright.Generation;

internal sealed class GenerationFormatting
{
    private readonly List<Registration> formatters = [];

    private readonly record struct Registration(string? Name, FormatterStage Stage, IGenerationFormatter? Instance, Lazy<IGenerationFormatter>? Factory);

    internal bool IsConfigured => formatters.Count != 0;

    /// <summary>Registers a formatter at the end of its stage's execution order.</summary>
    internal void Register(IGenerationFormatter formatter, FormatterStage stage)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        ValidateStage(stage);
        formatters.Add(new(null, stage, formatter, null));
    }

    /// <summary>Defers construction of a scoped formatter until the stage has a candidate to format.</summary>
    internal void Register(string name, Func<IGenerationFormatter> resolve, FormatterStage stage)
    {
        ValidateStage(stage);
        formatters.Add(new(name, stage, null, new(resolve)));
    }

    private static void ValidateStage(FormatterStage stage)
    {
        if (stage is not (FormatterStage.BeforeMerge or FormatterStage.AfterMerge))
            throw new ArgumentOutOfRangeException(nameof(stage));
    }

    /// <summary>Runs the applicable formatters for one stage and reports whether any ran, along with the candidate and first failure.</summary>
    internal async ValueTask<(RegionOutput Candidate, bool Applied, Diagnostic? Error)> ApplyAsync(
        RegionOutput candidate,
        FormatterStage stage,
        GenerationFormattingContext context,
        string transformation,
        CancellationToken cancellationToken,
        bool markersAreOperative = true
    )
    {
        var applied = false;
        foreach (var registration in formatters)
        {
            if (registration.Stage != stage)
                continue;

            var formatter = registration.Instance;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                formatter ??= registration.Factory!.Value;
                if (!formatter.AppliesTo(context.DestinationPath))
                    continue;
                applied = true;
                var text = await formatter.FormatAsync(TextLines.NormalizeLf(candidate.Text), context, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException(GenerationDiagnostics.FormattingReturnedNull);
                cancellationToken.ThrowIfCancellationRequested();
                text = TextLines.NormalizeLf(text);
                if (text == candidate.Text)
                    continue;

                GenerationManifest.Utf8.GetByteCount(text);
                // Create-only output is unmanaged, so marker text has no special meaning here.
                if (!markersAreOperative)
                {
                    candidate = new(text, []);
                    continue;
                }
                // Offsets may change during formatting; reparse before handing the candidate to the next formatter or to merging.
                var parsed = ProtectedRegionParser.Parse(text, context.DestinationPath);
                if (parsed.Diagnostics.Count != 0)
                    return Failure(parsed.Diagnostics[0].Message);
                if (!MarkersMatch(candidate.Regions, parsed.Regions))
                    return Failure(GenerationDiagnostics.FormattingChangedMarkers);
                candidate = new(text, parsed.Regions);
            }
            catch (OperationCanceledException)
            {
                return Failure(GenerationDiagnostics.FormattingCancelled);
            }
            catch (Exception exception)
            {
                return Failure(exception.Message);
            }

            (RegionOutput, bool, Diagnostic) Failure(string message) =>
                (
                    candidate,
                    applied,
                    GenerationDiagnostics.FormatterFailed(
                        stage,
                        formatter?.GetType().Name ?? registration.Name!,
                        context.DestinationPath,
                        transformation,
                        message
                    )
                );
        }
        return (candidate, applied, null);
    }

    /// <summary>Checks that formatting preserved the region IDs, enabled states and comment styles in order.</summary>
    private static bool MarkersMatch(IReadOnlyList<ProtectedRegion> before, IReadOnlyList<ProtectedRegion> after)
    {
        if (before.Count != after.Count)
            return false;
        for (var i = 0; i < before.Count; i++)
        {
            if (before[i].Id != after[i].Id || before[i].Enabled != after[i].Enabled || before[i].Style != after[i].Style)
                return false;
        }
        return true;
    }
}
