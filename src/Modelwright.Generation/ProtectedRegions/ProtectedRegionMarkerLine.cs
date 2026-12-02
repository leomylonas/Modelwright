namespace Modelwright.Generation;

internal readonly record struct ProtectedRegionMarkerLine(ProtectedRegionStyle Style, Range Id, Range? EnabledToken, bool Enabled)
{
    private const string HorizontalWhitespace = " \t";

    /// <summary>Distinguishes ordinary comments from reserved marker lines, which may be valid or malformed.</summary>
    /// <param name="line">One source line without its line ending.</param>
    /// <param name="valid">Whether the reserved line parses as a complete marker.</param>
    /// <param name="marker">The parsed marker, with ranges relative to the original line, when valid.</param>
    /// <returns>True for marker-shaped lines, even when malformed.</returns>
    public static bool IsReserved(ReadOnlySpan<char> line, out bool valid, out ProtectedRegionMarkerLine marker)
    {
        var originalLength = line.Length;
        line = line.TrimStart(HorizontalWhitespace);
        valid = false;
        marker = default;

        if (!TryReadPrefix(ref line, out var style))
        {
            return false;
        }

        var payload = line.TrimStart(HorizontalWhitespace);
        // Maintain the payload offset so attribute ranges can refer back to the original line.
        var offset = originalLength - payload.Length;
        payload = payload.TrimEnd(HorizontalWhitespace);
        var completeComment = TryReadSuffix(ref payload, style);
        var rest = payload;
        if (!Consume(ref rest, "<"))
        {
            return false;
        }

        var closing = Consume(ref rest, "/");
        if (!Consume(ref rest, "protected") || (!rest.IsEmpty && (char.IsLetterOrDigit(rest[0]) || rest[0] is '_' or '-' or '.' or ':')))
        {
            return false;
        }

        // After recognizing the exact reserved name, report malformed syntax rather than ignoring the line as a comment.
        if (!completeComment || !TryReadAttribute(payload, ref rest, "id", out var id) || !ProtectedRegionMarkers.IsValidId(payload[id]))
        {
            return true;
        }

        Range? enabledToken = null;
        var enabled = false;
        if (!closing)
        {
            if (!TryReadAttribute(payload, ref rest, "enabled", out var token))
            {
                return true;
            }

            var value = payload[token];
            enabled = value.SequenceEqual("true");
            if (!enabled && !value.SequenceEqual("false"))
            {
                return true;
            }

            enabledToken = Shift(token, offset);
        }

        if (!rest.TrimStart(HorizontalWhitespace).SequenceEqual(">"))
        {
            return true;
        }

        marker = new ProtectedRegionMarkerLine(style, Shift(id, offset), enabledToken, enabled);
        valid = true;
        return true;
    }

    /// <summary>Recognizes a supported comment opener and consumes it from the start of the line.</summary>
    private static bool TryReadPrefix(ref ReadOnlySpan<char> line, out ProtectedRegionStyle style)
    {
        if (Consume(ref line, "//"))
        {
            style = ProtectedRegionStyle.Line;
            return true;
        }

        if (Consume(ref line, "#"))
        {
            style = ProtectedRegionStyle.Hash;
            return true;
        }

        if (Consume(ref line, "<!--"))
        {
            style = ProtectedRegionStyle.Xml;
            return true;
        }

        style = ProtectedRegionStyle.Jsx;
        if (!Consume(ref line, "{"))
        {
            return false;
        }

        line = line.TrimStart(HorizontalWhitespace);
        return Consume(ref line, "/*");
    }

    /// <summary>Removes the required closing comment delimiter for a delimited style.</summary>
    private static bool TryReadSuffix(ref ReadOnlySpan<char> payload, ProtectedRegionStyle style)
    {
        if (style is ProtectedRegionStyle.Line or ProtectedRegionStyle.Hash)
        {
            return true;
        }

        var rest = payload;
        var suffix = "-->";
        if (style == ProtectedRegionStyle.Jsx)
        {
            if (!rest.EndsWith("}", StringComparison.Ordinal))
            {
                return false;
            }

            rest = rest[..^1].TrimEnd(HorizontalWhitespace);
            suffix = "*/";
        }

        if (!rest.EndsWith(suffix, StringComparison.Ordinal))
        {
            return false;
        }

        payload = rest[..^suffix.Length].TrimEnd(HorizontalWhitespace);
        return true;
    }

    /// <summary>Consumes the expected quoted attribute and returns its value range within the payload.</summary>
    private static bool TryReadAttribute(ReadOnlySpan<char> payload, ref ReadOnlySpan<char> rest, string name, out Range value)
    {
        value = default;
        var trimmed = rest.TrimStart(HorizontalWhitespace);
        if (trimmed.Length == rest.Length || !Consume(ref trimmed, name))
        {
            return false;
        }

        trimmed = trimmed.TrimStart(HorizontalWhitespace);
        if (!Consume(ref trimmed, "="))
        {
            return false;
        }

        trimmed = trimmed.TrimStart(HorizontalWhitespace);
        if (!Consume(ref trimmed, "\""))
        {
            return false;
        }

        var quote = trimmed.IndexOf('"');
        if (quote < 0)
        {
            return false;
        }

        // The cursor is a suffix of the payload, so its current length gives the value's start offset.
        var start = payload.Length - trimmed.Length;
        value = start..(start + quote);
        rest = trimmed[(quote + 1)..];
        return true;
    }

    /// <summary>Advances the parser cursor only when the next characters match the given prefix exactly.</summary>
    private static bool Consume(ref ReadOnlySpan<char> text, ReadOnlySpan<char> prefix)
    {
        if (!text.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        text = text[prefix.Length..];
        return true;
    }

    /// <summary>Translates a payload-relative range to the original line's coordinates.</summary>
    private static Range Shift(Range range, int offset) => (offset + range.Start.Value)..(offset + range.End.Value);
}
