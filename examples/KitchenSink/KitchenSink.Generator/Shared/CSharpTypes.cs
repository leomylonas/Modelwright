using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Shared;

/// <summary>Maps the metamodel to C# type syntax. Shared by every template.</summary>
public static class CSharpTypes
{
    /// <summary>The single-value C# type of a property: its built-in type, or the enum or entity it references.</summary>
    public static string ElementType(this Property property) =>
        property.Type.Value switch
        {
            PrimitiveType primitive => primitive.CSharpType,
            var other => other.Name,
        };

    /// <summary>Whether the property references an entity, so its DTO form is the entity's DTO.</summary>
    public static bool IsEntity(this Property property) => property.Type.Value is Entity;

    /// <summary>Whether the property's value type needs a <c>?</c> to be optional (reference types use annotations).</summary>
    private static bool IsValueType(this Property property) =>
        property.Type.Value is Enumeration
        || property.Type.Value is PrimitiveType { IsValueType: true };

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
        var member = $"{entity}.{CSharpNaming.ToPascal(property.Name)}";
        if (!property.IsEntity())
            return property.Collection ? $"{member}.ToList()" : member;
        var dto = property.ElementType() + "Dto";
        if (property.Collection)
            return $"{member}.Select({dto}.From).ToList()";
        return property.Required
            ? $"{dto}.From({member})"
            : $"{member} is null ? null : {dto}.From({member})";
    }

    /// <summary>The default initialiser a non-optional property needs to satisfy nullable analysis.</summary>
    public static string Initializer(this Property property) =>
        property.Collection ? " = [];"
        : !property.Required || property.IsValueType() ? string.Empty
        : property.ElementType() == "string" ? " = string.Empty;"
        : " = null!;";
}
