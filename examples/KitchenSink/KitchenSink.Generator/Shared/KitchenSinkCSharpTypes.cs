using KitchenSink.Generator.Metamodel;
using Modelwright.Generation;

namespace KitchenSink.Generator.Shared;

/// <summary>Maps model property types to their C# names and type traits.</summary>
internal static class KitchenSinkCSharpTypes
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
    public static bool IsValueType(this Property property) =>
        property.Type.Value switch
        {
            Enumeration => true,
            PrimitiveType primitive => ModelDataTypes.ToCSharp(primitive.Name).ClrType.IsValueType,
            _ => false,
        };
}
