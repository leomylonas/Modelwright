using KitchenSink.Generator.Metamodel;
using Modelwright.Generation;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders the TypeScript constant and union type of an enumeration.</summary>
public partial class TsEnumTemplate(Enumeration enumeration)
{
    private Enumeration Enumeration { get; } = enumeration;

    private string ValueLiterals => string.Join(", ", Enumeration.Values.Select(value => StringLiteral.TypeScript(value.Name)));
}
