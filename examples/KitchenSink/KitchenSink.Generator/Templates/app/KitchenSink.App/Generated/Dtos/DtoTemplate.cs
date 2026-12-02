using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders the DTO record of an entity.</summary>
public partial class DtoTemplate(Entity entity, string @namespace)
{
    private Entity Entity { get; } = entity;

    private string Namespace { get; } = @namespace;
}
