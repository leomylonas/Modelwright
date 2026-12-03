namespace KitchenSink.Generator.Templates;

/// <summary>An XML doc comment with one <c>///</c> line per line of a possibly multi-line description.</summary>
public partial class DocCommentFragment(string? text)
{
    private string? Text { get; } = text;
}
