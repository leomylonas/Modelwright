namespace KitchenSink.Generator.Templates;

/// <summary>The banner at the top of every generated TypeScript file.</summary>
public partial class TsHeaderFragment(string template, string note)
{
    private string Template { get; } = template;

    private string Note { get; } = note;
}
