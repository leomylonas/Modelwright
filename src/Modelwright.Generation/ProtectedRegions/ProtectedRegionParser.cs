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
            // Treat CRLF as one line break while retaining both characters in the marker range.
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
                return Error(GenerationDiagnostics.MalformedMarker(path, location.Range));
            }

            var id = line[marker.Id];
            if (marker.EnabledToken is { } token)
            {
                if (opening is { } parent)
                {
                    return Error(GenerationDiagnostics.NestedRegion(path, location.Range, id.ToString(), parent.Id));
                }

                var regionId = id.ToString();
                ids ??= new HashSet<string>(StringComparer.Ordinal);
                if (!ids.Add(regionId))
                {
                    return Error(GenerationDiagnostics.DuplicateRegion(path, location.Range, regionId));
                }

                // Convert line-relative token offsets to offsets in the source text.
                var enabledToken = (lineStart + token.Start.Value)..(lineStart + token.End.Value);
                opening = new OpeningMarker(regionId, marker.Style, marker.Enabled, lineStart..next, enabledToken, location);
                continue;
            }

            if (opening is not { } open)
            {
                return Error(GenerationDiagnostics.MissingOpeningMarker(path, location.Range, id.ToString()));
            }

            if (!id.SequenceEqual(open.Id))
            {
                return Error(GenerationDiagnostics.MismatchedClosingId(path, location.Range, id.ToString(), open.Id));
            }

            if (marker.Style != open.Style)
            {
                return Error(GenerationDiagnostics.MismatchedMarkerStyle(path, location.Range, open.Id, marker.Style, open.Style));
            }

            regions ??= [];
            regions.Add(new ProtectedRegion(open.Id, open.Enabled, open.Style, open.Span, open.Span.End..lineStart, lineStart..next, open.EnabledToken));
            opening = null;
        }

        return opening is { } unclosed
            ? Error(GenerationDiagnostics.MissingClosingMarker(path, unclosed.Location.Range, unclosed.Id))
            : new ProtectedRegionParseResult(regions ?? (IReadOnlyList<ProtectedRegion>)[], []);
    }

    /// <summary>Returns a parse failure without exposing partial regions.</summary>
    private static ProtectedRegionParseResult Error(Diagnostic diagnostic) => new([], [diagnostic]);

    private readonly record struct MarkerLocation(int Line, int Length)
    {
        internal SourceRange Range => new(new(Line, 0), new(Line, Length));
    }

    private readonly record struct OpeningMarker(string Id, ProtectedRegionStyle Style, bool Enabled, Range Span, Range EnabledToken, MarkerLocation Location);
}
