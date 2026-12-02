namespace KitchenSink.Generator.Templates;

/// <summary>The banner at the top of every generated file.</summary>
public partial class FileHeaderFragment(string template)
{
    private string Template { get; } = template;
}
