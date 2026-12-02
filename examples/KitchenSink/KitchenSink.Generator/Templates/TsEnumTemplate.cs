using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders the TypeScript constant and union type of an enumeration.</summary>
public partial class TsEnumTemplate(Enumeration enumeration)
{
    private Enumeration Enumeration { get; } = enumeration;
}
