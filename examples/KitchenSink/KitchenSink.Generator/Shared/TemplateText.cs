namespace KitchenSink.Generator.Shared;

/// <summary>Normalizes text for templates and their output.</summary>
public static class TemplateText
{
    /// <summary>Returns template output with LF newlines regardless of the platform the generator runs on.</summary>
    public static string Normalize(string text) => text.ReplaceLineEndings("\n");

    /// <summary>Prepares escaped comment text, omitting trailing whitespace and trailing blank lines.</summary>
    internal static IEnumerable<string> CommentLines(string text, Func<ReadOnlySpan<char>, string> escape)
    {
        text = Normalize(text);
        var end = text.AsSpan().TrimEnd().Length;
        for (var start = 0; start < end; )
        {
            var length = text.AsSpan(start, end - start).IndexOf('\n');
            if (length < 0)
                length = end - start;

            var line = text.AsSpan(start, length).TrimEnd();
            yield return line.IsEmpty ? string.Empty : escape(line);
            start += length + 1;
        }
    }
}
