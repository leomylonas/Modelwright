namespace KitchenSink.Generator.Shared;

/// <summary>Normalizes template output and prepares text for template fragments.</summary>
public static class TemplateText
{
    /// <summary>Returns template output with LF newlines regardless of the platform the generator runs on.</summary>
    public static string Normalize(string text) => text.ReplaceLineEndings("\n");

    /// <summary>The lines of a possibly multi-line description, trimmed of trailing blank lines.</summary>
    public static IEnumerable<string> Lines(string? text) => string.IsNullOrEmpty(text) ? [] : text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
}
