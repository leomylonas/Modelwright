using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders a C# enum. The typed constructor is the template's parameter list.</summary>
public partial class EnumTemplate(Enumeration enumeration, string @namespace)
{
    private Enumeration Enumeration { get; } = enumeration;

    private string Namespace { get; } = @namespace;
}
