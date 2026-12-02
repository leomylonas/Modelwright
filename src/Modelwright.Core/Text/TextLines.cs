namespace Modelwright.Core;

/// <summary>Text operations that use CR, LF, and CRLF as line endings.</summary>
public static class TextLines
{
    /// <summary>Converts CRLF and lone CR to LF, leaving existing LF and all other characters unchanged.</summary>
    /// <returns>The original string if no conversion is needed; otherwise, the normalized text.</returns>
    public static string NormalizeLf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var firstCr = text.IndexOf('\r');
        if (firstCr < 0)
            return text;

        var paired = text.AsSpan(firstCr).Count("\r\n".AsSpan());
        return string.Create(text.Length - paired, (Text: text, FirstCr: firstCr), static (destination, state) =>
        {
            var (source, start) = state;
            source.AsSpan(0, start).CopyTo(destination);
            var write = start;
            for (var read = start; read < source.Length; read++)
            {
                var character = source[read];
                if (character == '\r')
                {
                    character = '\n';
                    if (read + 1 < source.Length && source[read + 1] == '\n')
                        read++;
                }
                destination[write++] = character;
            }
        });
    }
}
