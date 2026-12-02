using System.Text;

namespace Modelwright.Generation;

internal static class DocCommentBlock
{
    internal static string Format(string? text, string open, string prefix, string close, Action<StringBuilder, ReadOnlySpan<char>> appendLine)
    {
        if (text is null)
            return string.Empty;

        var comment = new StringBuilder().Append(open).Append('\n');
        var lines = text.ReplaceLineEndings("\n").AsSpan().TrimEnd();
        if (!lines.IsEmpty)
        {
            foreach (var range in lines.Split('\n'))
            {
                var line = lines[range].TrimEnd();
                comment.Append(prefix);
                if (!line.IsEmpty)
                {
                    comment.Append(' ');
                    appendLine(comment, line);
                }

                comment.Append('\n');
            }
        }

        return comment.Append(close).Append('\n').ToString();
    }
}
