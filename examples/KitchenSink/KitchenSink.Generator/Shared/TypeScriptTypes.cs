using KitchenSink.Generator.Metamodel;

namespace KitchenSink.Generator.Shared;

/// <summary>Maps the metamodel to TypeScript type syntax. Shared by the type and component templates.</summary>
public static class TypeScriptTypes
{
    /// <summary>The single-value TypeScript type of a property: its built-in type, or the enum or entity it references.</summary>
    public static string TsElementType(this Property property) =>
        property.Type.Value switch
        {
            PrimitiveType primitive => primitive.TypeScriptType,
            var other => other.Name,
        };

    /// <summary>The interface member declaration of a property, optional unless required.</summary>
    public static string Member(this Property property) =>
        $"{property.Name}{(property.Required && !property.Collection ? "" : "?")}: {property.TsElementType()}{(property.Collection ? "[]" : "")};";

    /// <summary>The types a file must import to declare the entity's members, excluding the entity itself, in name order.</summary>
    public static IReadOnlyList<string> ImportedTypes(this Entity entity) =>
        entity
            .Properties.Select(property => property.Type.Value)
            .OfType<DataType>()
            .Where(type => type is not PrimitiveType)
            .Concat(
                entity.Relationships.Select(relationship => (DataType)relationship.Target.Value)
            )
            .Select(type => type.Name)
            .Where(name => name != entity.Name)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Whether the property is edited by a generated form field: one scalar or enumeration value.</summary>
    public static bool IsField(this Property property) =>
        !property.Collection && property.Type.Value is not Entity;

    /// <summary>Whether the property is edited as text (strings, dates and identifiers) rather than a number, flag or choice.</summary>
    public static string InputKind(this Property property) =>
        property.Type.Value switch
        {
            Enumeration => "select",
            PrimitiveType { TypeScriptType: "number" } => "number",
            PrimitiveType { TypeScriptType: "boolean" } => "checkbox",
            _ => "text",
        };

    /// <summary>The label of a form field: the camelCase name as lower-case words, first word capitalised.</summary>
    public static string Label(this Property property)
    {
        var words = System
            .Text.RegularExpressions.Regex.Replace(property.Name, "(?<=[a-z0-9])(?=[A-Z])", " ")
            .ToLowerInvariant();
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>The TypeScript initial value of a required field in an empty record.</summary>
    public static string EmptyValue(this Property property) =>
        property.InputKind() switch
        {
            "number" => "0",
            "checkbox" => "false",
            "select" => $"{property.TsElementType()}Values[0]",
            _ => "\"\"",
        };

    /// <summary>The JavaScript expression that is true when a required field has no usable value, or null when it cannot be missing.</summary>
    public static string? MissingCheck(this Property property) =>
        property.InputKind() switch
        {
            "checkbox" => null,
            "number" => $"Number.isNaN(value.{property.Name})",
            _ => $"!value.{property.Name}",
        };
}
