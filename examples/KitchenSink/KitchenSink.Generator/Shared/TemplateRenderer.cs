namespace KitchenSink.Generator.Shared;

/// <summary>Normalises preprocessed template output to the generator's newline convention.</summary>
public static class TemplateRenderer
{
    /// <summary>Returns template output with LF newlines regardless of the platform the generator runs on.</summary>
    public static string Normalize(string text) => text.ReplaceLineEndings("\n");

    /// <summary>The lines of a possibly multi-line description, trimmed of trailing blank lines.</summary>
    public static IEnumerable<string> Lines(string? text) =>
        string.IsNullOrEmpty(text) ? [] : text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');

    /// <summary>Escapes text for use inside an XML doc comment.</summary>
    public static string XmlEscape(string text) =>
        System.Security.SecurityElement.Escape(text) ?? string.Empty;
}
