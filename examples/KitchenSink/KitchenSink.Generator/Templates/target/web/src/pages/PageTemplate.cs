using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders the page scaffold of an entity, written once and owned by hand afterwards.</summary>
public partial class PageTemplate(Entity entity)
{
    private Entity Entity { get; } = entity;
}
