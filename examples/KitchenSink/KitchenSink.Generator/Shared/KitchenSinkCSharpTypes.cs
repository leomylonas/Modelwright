using KitchenSink.Generator.Metamodel;
using Modelwright.Generation;

namespace KitchenSink.Generator.Shared;

/// <summary>Maps model property types to their C# entity and DTO spellings.</summary>
internal static class KitchenSinkCSharpTypes
{
    /// <summary>The entity element type and any initializer needed for a required scalar.</summary>
    public static (string Syntax, string? RequiredInitializer) EntityElementType(this Property property)
    {
        var type = property.Type.Value;
        var (syntax, isValueType) = type is PrimitiveType primitive ? PrimitiveElementType(primitive) : (type.Name, type is Enumeration);
        return (
            syntax,
            isValueType ? null
            : syntax == "string" ? "string.Empty"
            : "null!"
        );
    }

    /// <summary>The DTO element type, substituting the related DTO for an entity reference.</summary>
    public static string DtoElementType(this Property property) =>
        property.Type.Value switch
        {
            PrimitiveType primitive => ModelDataTypes.ToCSharp(primitive.Name).Syntax,
            Entity entity => entity.Name + "Dto",
            var other => other.Name,
        };

    private static (string Syntax, bool IsValueType) PrimitiveElementType(PrimitiveType primitive)
    {
        var (syntax, clrType) = ModelDataTypes.ToCSharp(primitive.Name);
        return (syntax, clrType.IsValueType);
    }
}
