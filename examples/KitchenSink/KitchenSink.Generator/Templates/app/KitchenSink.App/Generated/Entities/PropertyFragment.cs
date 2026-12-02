using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Templates;

/// <summary>One entity property declaration with its doc comment.</summary>
public partial class PropertyFragment(Property property)
{
    private Property Property { get; } = property;
}
