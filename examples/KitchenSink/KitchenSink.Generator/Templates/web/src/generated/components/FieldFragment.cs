using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Templates;

/// <summary>One labelled form input for a scalar or enumeration property.</summary>
public partial class FieldFragment(Property property)
{
    private Property Property { get; } = property;
}
