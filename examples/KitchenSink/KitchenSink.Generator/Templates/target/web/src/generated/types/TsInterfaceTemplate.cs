using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders the TypeScript interface of an entity.</summary>
public partial class TsInterfaceTemplate(Entity entity)
{
    private Entity Entity { get; } = entity;
}
