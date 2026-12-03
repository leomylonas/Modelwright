using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders the DTO record of an entity.</summary>
public partial class DtoTemplate(Entity entity, string @namespace)
{
    private Entity Entity { get; } = entity;

    private string Namespace { get; } = @namespace;

    // Copy mutable collections so later entity edits do not change the DTO.
    private static (DtoCopyKind Kind, string Type) DtoCopy(Property property)
    {
        var type = property.Type.Value;
        var kind = (type, property.Collection) switch
        {
            (Entity _, true) => DtoCopyKind.EntityList,
            (Entity _, false) => DtoCopyKind.Entity,
            (_, true) => DtoCopyKind.List,
            _ => DtoCopyKind.Value,
        };
        return (kind, type.Name);
    }

    private enum DtoCopyKind
    {
        Value,
        List,
        Entity,
        EntityList,
    }
}
