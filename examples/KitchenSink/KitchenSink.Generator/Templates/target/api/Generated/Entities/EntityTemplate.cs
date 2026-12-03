using KitchenSink.Generator.Metamodel;
using Modelwright.Core;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders a partial C# class for an entity, composed from fragments.</summary>
public partial class EntityTemplate(Entity entity, string @namespace)
{
    private Entity Entity { get; } = entity;

    private string Namespace { get; } = @namespace;

    private static string IndexMemberNames(EntityIndex index) =>
        string.Join(", ", index.Properties.Select(property => CaseConversion.ToPascalCase(property.Value.Name)));
}
