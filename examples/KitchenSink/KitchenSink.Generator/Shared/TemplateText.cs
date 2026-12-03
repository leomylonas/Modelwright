namespace KitchenSink.Generator.Shared;

/// <summary>Normalizes template output.</summary>
public static class TemplateText
{
    /// <summary>Returns template output with LF newlines regardless of the platform the generator runs on.</summary>
    public static string Normalize(string text) => text.ReplaceLineEndings("\n");
}
