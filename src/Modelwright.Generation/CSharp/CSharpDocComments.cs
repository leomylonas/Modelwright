using System.Text;
using System.Xml;

namespace Modelwright.Generation;

/// <summary>Formats plain text as C# XML documentation comments.</summary>
public static class CSharpDocComments
{
    /// <summary>Formats a <c>/// &lt;summary&gt;</c> block, or returns an empty string for null.</summary>
    /// <remarks>
    /// The unindented block ends with an LF. Trailing whitespace on each line and trailing blank lines are omitted.
    /// Characters that XML 1.0 cannot represent are replaced with U+FFFD.
    /// </remarks>
    public static string FormatSummary(string? text) => DocCommentBlock.Format(text, "/// <summary>", "///", "/// </summary>", AppendXmlText);

    private static void AppendXmlText(StringBuilder comment, ReadOnlySpan<char> line)
    {
        var start = 0;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (char.IsHighSurrogate(c) && i + 1 < line.Length && char.IsLowSurrogate(line[i + 1]))
            {
                i++;
                continue;
            }

            var escaped = c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&apos;",
                _ => XmlConvert.IsXmlChar(c) ? null : "\uFFFD",
            };
            if (escaped is null)
                continue;

            comment.Append(line[start..i]).Append(escaped);
            start = i + 1;
        }

        comment.Append(line[start..]);
    }
}
