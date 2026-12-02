using Modelwright.Core;

namespace Modelwright.Generation;

internal sealed class GenerationFormatting
{
    private readonly List<(IGenerationFormatter Formatter, FormatterStage Stage)> formatters = [];

    internal bool IsConfigured => formatters.Count != 0;

    internal void Register(IGenerationFormatter formatter, FormatterStage stage)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        if (stage is not (FormatterStage.BeforeMerge or FormatterStage.AfterMerge))
            throw new ArgumentOutOfRangeException(nameof(stage));
        formatters.Add((formatter, stage));
    }

    internal async ValueTask<(RegionOutput Candidate, Diagnostic? Error)> ApplyAsync(
        RegionOutput candidate,
        FormatterStage stage,
        GenerationFormattingContext context,
        string transformation,
        CancellationToken cancellationToken,
        bool markersAreOperative = true
    )
    {
        foreach (var (formatter, registeredStage) in formatters)
        {
            if (registeredStage != stage)
                continue;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!formatter.AppliesTo(context.DestinationPath))
                    continue;
                var text = await formatter
                    .FormatAsync(candidate.Text, context, cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new InvalidOperationException(
                        "Formatting returned null instead of text."
                    );
                cancellationToken.ThrowIfCancellationRequested();
                if (text == candidate.Text)
                    continue;

                GenerationManifest.Utf8.GetByteCount(text);
                if (!markersAreOperative)
                {
                    candidate = new(text, []);
                    continue;
                }
                var parsed = ProtectedRegionParser.Parse(text, context.DestinationPath);
                if (parsed.Diagnostics.Count != 0)
                    return Failure(formatter, parsed.Diagnostics[0].Message);
                if (!MarkersMatch(candidate.Regions, parsed.Regions))
                    return Failure(
                        formatter,
                        "Formatting changed protected-region boundaries, IDs, states, or ordering."
                    );
                candidate = new(text, parsed.Regions);
            }
            catch (OperationCanceledException)
            {
                return Failure(formatter, "Formatting was canceled.");
            }
            catch (Exception exception)
            {
                return Failure(formatter, exception.Message);
            }
        }
        return (candidate, null);

        (RegionOutput, Diagnostic) Failure(IGenerationFormatter formatter, string message) =>
            (
                candidate,
                new(
                    "GEN017",
                    DiagnosticSeverity.Error,
                    $"{stage} formatter '{formatter.GetType().Name}' failed: {message}",
                    Path: context.DestinationPath,
                    Transformation: transformation
                )
            );
    }

    private static bool MarkersMatch(
        IReadOnlyList<ProtectedRegion> before,
        IReadOnlyList<ProtectedRegion> after
    )
    {
        if (before.Count != after.Count)
            return false;
        for (var i = 0; i < before.Count; i++)
        {
            if (
                before[i].Id != after[i].Id
                || before[i].Enabled != after[i].Enabled
                || before[i].Style != after[i].Style
            )
                return false;
        }
        return true;
    }
}
