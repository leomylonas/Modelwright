using KitchenSink.Generator.Shared;
using Modelwright.Generation;

namespace KitchenSink.Generator.Templates;

/// <summary>An XML doc comment with one <c>///</c> line per line of a possibly multi-line description.</summary>
public partial class DocCommentFragment(string? text, string indent = "")
{
    private string? Text { get; } = text;

    private string Indent { get; } = indent;

    private static IEnumerable<string> SummaryLines(string text) => TemplateText.CommentLines(text, CSharpDocComments.EscapeXmlText);
}
