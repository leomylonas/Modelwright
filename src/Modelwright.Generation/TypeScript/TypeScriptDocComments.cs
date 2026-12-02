using System.Text;

namespace Modelwright.Generation;

/// <summary>Formats text as TypeScript documentation comments.</summary>
public static class TypeScriptDocComments
{
    /// <summary>Formats a JSDoc block, or returns an empty string for null.</summary>
    /// <remarks>
    /// The unindented block ends with an LF. Trailing whitespace on each line and trailing blank lines are omitted.
    /// Embedded <c>*/</c> becomes <c>* /</c> so that the text cannot close the comment.
    /// </remarks>
    public static string Format(string? text) => DocCommentBlock.Format(text, "/**", " *", " */", AppendCommentText);

    private static void AppendCommentText(StringBuilder comment, ReadOnlySpan<char> line)
    {
        while (line.IndexOf("*/", StringComparison.Ordinal) is var terminator && terminator >= 0)
        {
            comment.Append(line[..terminator]).Append("* /");
            line = line[(terminator + 2)..];
        }

        comment.Append(line);
    }
}
