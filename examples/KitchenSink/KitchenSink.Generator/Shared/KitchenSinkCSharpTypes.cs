using KitchenSink.Generator.Metamodel;
using Modelwright.Core;
using Modelwright.Generation;

namespace KitchenSink.Generator.Shared;

/// <summary>Maps the metamodel to C# type syntax. Shared by every template.</summary>
public static class KitchenSinkCSharpTypes
{
    /// <summary>The single-value C# type of a property: its built-in type, or the enum or entity it references.</summary>
    public static string ElementType(this Property property) =>
        property.Type.Value switch
        {
            PrimitiveType primitive => ModelDataTypes.ToCSharp(primitive.Name).Syntax,
            var other => other.Name,
        };

    /// <summary>Whether the property references an entity, so its DTO form is the entity's DTO.</summary>
    public static bool IsEntity(this Property property) => property.Type.Value is Entity;

    /// <summary>Whether the property has a value type in C#, including enumerations.</summary>
    private static bool IsValueType(this Property property) =>
        property.Type.Value switch
        {
            Enumeration => true,
            PrimitiveType primitive => ModelDataTypes.ToCSharp(primitive.Name).ClrType.IsValueType,
            _ => false,
        };

    /// <summary>The declared C# type of the property on the entity class.</summary>
    public static string EntityType(this Property property) =>
        property.Collection ? $"List<{property.ElementType()}>"
        : property.Required ? property.ElementType()
        : property.ElementType() + "?";

    /// <summary>The declared C# type of the property on the DTO.</summary>
    public static string DtoType(this Property property)
    {
        var element = property.IsEntity() ? property.ElementType() + "Dto" : property.ElementType();
        return property.Collection ? $"IReadOnlyList<{element}>"
            : property.Required ? element
            : element + "?";
    }

    /// <summary>The C# expression that copies the property from an entity variable into its DTO form.</summary>
    public static string ToDtoExpression(this Property property, string entity)
    {
        var member = $"{entity}.{CaseConversion.ToPascalCase(property.Name)}";
        // Copy mutable lists so later changes to the entity do not change the DTO.
        if (!property.IsEntity())
            return property.Collection ? $"{member}.ToList()" : member;
        var dto = property.ElementType() + "Dto";
        if (property.Collection)
            return $"{member}.Select({dto}.From).ToList()";
        return property.Required ? $"{dto}.From({member})" : $"{member} is null ? null : {dto}.From({member})";
    }

    /// <summary>The default initialiser a non-optional property needs to satisfy nullable analysis.</summary>
    public static string Initializer(this Property property) =>
        property.Collection ? " = [];"
        : !property.Required || property.IsValueType() ? string.Empty
        : property.ElementType() == "string" ? " = string.Empty;"
        : " = null!;";
}
