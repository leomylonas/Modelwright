using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders a partial C# class for an entity, composed from fragments.</summary>
public partial class EntityTemplate(Entity entity, string @namespace)
{
    private Entity Entity { get; } = entity;

    private string Namespace { get; } = @namespace;
}
