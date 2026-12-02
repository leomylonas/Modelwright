using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>Recognizes full-line protected-region markers without rewriting their source text.</summary>
public static class ProtectedRegionParser
{
    /// <summary>Parses ordered regions from text, or reports the first malformed marker and returns no regions.</summary>
    /// <param name="text">The original file content.</param>
    /// <param name="path">The optional file path for diagnostics.</param>
    /// <returns>Ordered regions on success or one error diagnostic on failure.</returns>
    public static ProtectedRegionParseResult Parse(string text, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        HashSet<string>? ids = null;
        List<ProtectedRegion>? regions = null;
        OpeningMarker? opening = null;
        var source = text.AsSpan();

        for (int start = 0, lineNumber = 0; start < source.Length; lineNumber++)
        {
            var endOfLine = source[start..].IndexOfAny('\r', '\n');
            var line = endOfLine < 0 ? source[start..] : source.Slice(start, endOfLine);
            var next = endOfLine < 0 ? source.Length : start + endOfLine + 1;
            if (next < source.Length && source[next - 1] == '\r' && source[next] == '\n')
            {
                next++;
            }

            var lineStart = start;
            start = next;
            if (!ProtectedRegionMarkerLine.IsReserved(line, out var valid, out var marker))
            {
                continue;
            }

            var location = new MarkerLocation(lineNumber, line.Length);
            if (!valid)
            {
                return Error(location, path, "Malformed protected-region marker.");
            }

            var id = line[marker.Id];
            if (marker.EnabledToken is { } token)
            {
                if (opening is { } parent)
                {
                    return Error(
                        location,
                        path,
                        $"Protected region '{id}' cannot be nested inside '{parent.Id}'.",
                        id.ToString()
                    );
                }

                var regionId = id.ToString();
                ids ??= new HashSet<string>(StringComparer.Ordinal);
                if (!ids.Add(regionId))
                {
                    return Error(
                        location,
                        path,
                        $"Duplicate protected-region ID '{regionId}'.",
                        regionId,
                        "GEN004"
                    );
                }

                var enabledToken = (lineStart + token.Start.Value)..(lineStart + token.End.Value);
                opening = new OpeningMarker(
                    regionId,
                    marker.Style,
                    marker.Enabled,
                    lineStart..next,
                    enabledToken,
                    location
                );
                continue;
            }

            if (opening is not { } open)
            {
                return Error(
                    location,
                    path,
                    $"Closing marker for protected region '{id}' has no opening marker.",
                    id.ToString()
                );
            }

            if (!id.SequenceEqual(open.Id))
            {
                return Error(
                    location,
                    path,
                    $"Closing marker ID '{id}' does not match opening ID '{open.Id}'.",
                    id.ToString()
                );
            }

            if (marker.Style != open.Style)
            {
                return Error(
                    location,
                    path,
                    $"Closing marker for protected region '{open.Id}' uses {marker.Style} style instead of {open.Style} style.",
                    open.Id
                );
            }

            regions ??= [];
            regions.Add(
                new ProtectedRegion(
                    open.Id,
                    open.Enabled,
                    open.Style,
                    open.Span,
                    open.Span.End..lineStart,
                    lineStart..next,
                    open.EnabledToken
                )
            );
            opening = null;
        }

        return opening is { } unclosed
            ? Error(
                unclosed.Location,
                path,
                $"Protected region '{unclosed.Id}' has no closing marker.",
                unclosed.Id
            )
            : new ProtectedRegionParseResult(regions ?? (IReadOnlyList<ProtectedRegion>)[], []);
    }

    private static ProtectedRegionParseResult Error(
        MarkerLocation location,
        string? path,
        string message,
        string? id = null,
        string code = "GEN003"
    ) =>
        new(
            [],
            [
                new Diagnostic(
                    code,
                    DiagnosticSeverity.Error,
                    message,
                    new SourceRange(
                        new SourcePosition(location.Line, 0),
                        new SourcePosition(location.Line, location.Length)
                    ),
                    path,
                    id
                ),
            ]
        );

    private readonly record struct MarkerLocation(int Line, int Length);

    private readonly record struct OpeningMarker(
        string Id,
        ProtectedRegionStyle Style,
        bool Enabled,
        Range Span,
        Range EnabledToken,
        MarkerLocation Location
    );
}
