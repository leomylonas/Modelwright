using KitchenSink.Generator.Metamodel;
using Modelwright.Core;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders the DTO record of an entity.</summary>
public partial class DtoTemplate(Entity entity, string @namespace)
{
    private Entity Entity { get; } = entity;

    private string Namespace { get; } = @namespace;

    // Copy mutable collections so later entity edits do not change the DTO.
    private static string DtoCopyExpression(Property property)
    {
        var source = $"entity.{CaseConversion.ToPascalCase(property.Name)}";
        return (property.Type.Value, property.Collection) switch
        {
            (Entity type, true) => $"{source}.Select({type.Name}Dto.From).ToList()",
            (Entity type, false) => property.Required
                ? $"{type.Name}Dto.From({source})"
                : $"{source} is null ? null : {type.Name}Dto.From({source})",
            (_, true) => $"{source}.ToList()",
            _ => source,
        };
    }
}
