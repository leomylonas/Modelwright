using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders a service interface and its in-memory implementation.</summary>
public partial class ServiceTemplate(Service service, string @namespace)
{
    private Service Service { get; } = service;

    private string Namespace { get; } = @namespace;
}
