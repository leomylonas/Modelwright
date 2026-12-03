using KitchenSink.Generator.Shared;

namespace KitchenSink.Generator.Templates;

/// <summary>A JSDoc comment for a possibly multi-line description.</summary>
public partial class TsDocCommentFragment(string? text, string indent = "")
{
    private string? Text { get; } = text;

    private string Indent { get; } = indent;

    private static IEnumerable<string> CommentLines(string text) =>
        TemplateText.CommentLines(text, static line => line.ToString().Replace("*/", "* /", StringComparison.Ordinal));
}
