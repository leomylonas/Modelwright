using KitchenSink.Generator.Metamodel;
using Modelwright.Generation;

namespace KitchenSink.Generator.Shared;

/// <summary>Maps model property types to their C# entity and DTO spellings.</summary>
internal static class KitchenSinkCSharpTypes
{
    /// <summary>The entity property type and the initializer, if it needs one.</summary>
    public static (string Syntax, string? Initializer) EntityPropertyType(this Property property)
    {
        var type = property.Type.Value;
        var (syntax, isValueType) = type is PrimitiveType primitive ? PrimitiveElementType(primitive) : (type.Name, type is Enumeration);

        if (property.Collection)
            return ($"List<{syntax}>", "[]");

        if (!property.Required)
            return (syntax + "?", null);

        return (
            syntax,
            isValueType ? null
            : syntax == "string" ? "string.Empty"
            : "null!"
        );
    }

    /// <summary>The DTO parameter type, substituting the related DTO for an entity reference.</summary>
    public static string DtoPropertyType(this Property property)
    {
        var element = property.Type.Value switch
        {
            PrimitiveType primitive => ModelDataTypes.ToCSharp(primitive.Name).Syntax,
            Entity entity => entity.Name + "Dto",
            var other => other.Name,
        };

        return property.Collection ? $"IReadOnlyList<{element}>"
            : property.Required ? element
            : element + "?";
    }

    private static (string Syntax, bool IsValueType) PrimitiveElementType(PrimitiveType primitive)
    {
        var (syntax, clrType) = ModelDataTypes.ToCSharp(primitive.Name);
        return (syntax, clrType.IsValueType);
    }
}
