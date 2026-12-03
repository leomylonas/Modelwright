using KitchenSink.Generator.Metamodel;
using Modelwright.Core;
using Modelwright.Generation;

namespace KitchenSink.Generator.Shared;

internal enum FormInputKind
{
    Text,
    Number,
    Checkbox,
    Select,
}

/// <summary>Maps the metamodel to TypeScript type syntax. Shared by the type and component templates.</summary>
public static class KitchenSinkTypeScriptTypes
{
    /// <summary>The single-value TypeScript type of a property: its built-in type, or the enum or entity it references.</summary>
    public static string TsElementType(this Property property) =>
        property.Type.Value switch
        {
            PrimitiveType primitive => PrimitiveSyntax(primitive),
            var other => other.Name,
        };

    internal static string TsOptionalMarker(this Property property) => property.Required && !property.Collection ? "" : "?";

    internal static string TsMemberType(this Property property) => WithCardinality(property.TsElementType(), property.Collection);

    internal static string TsMemberType(this Relationship relationship) => WithCardinality(relationship.Target.Value.Name, relationship.Many);

    private static string WithCardinality(string elementType, bool many) => many ? elementType + "[]" : elementType;

    private static string PrimitiveSyntax(PrimitiveType primitive) =>
        // The web client uses JSON date and date/time strings, not JavaScript Date objects.
        primitive.Name
            is ModelDataTypes.Date
                or ModelDataTypes.DateTime
            ? "string"
            : ModelDataTypes.ToTypeScript(primitive.Name);

    /// <summary>The types a file must import to declare the entity's members, excluding the entity itself, in name order.</summary>
    public static IReadOnlyList<string> ImportedTypes(this Entity entity) =>
        entity
            .Properties.Select(property => property.Type.Value)
            .OfType<DataType>()
            .Where(type => type is not PrimitiveType)
            .Concat(entity.Relationships.Select(relationship => (DataType)relationship.Target.Value))
            .Select(type => type.Name)
            .Where(name => name != entity.Name)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Whether the property is edited by a generated form field: one scalar or enumeration value.</summary>
    public static bool IsField(this Property property) => !property.Collection && property.Type.Value is not Entity;

    /// <summary>The HTML input kind for a scalar or enumeration property.</summary>
    internal static FormInputKind InputKind(this Property property) =>
        property.Type.Value switch
        {
            Enumeration => FormInputKind.Select,
            PrimitiveType primitive => PrimitiveSyntax(primitive) switch
            {
                "number" => FormInputKind.Number,
                "boolean" => FormInputKind.Checkbox,
                _ => FormInputKind.Text,
            },
            _ => FormInputKind.Text,
        };

    /// <summary>The sentence-case label of a form field.</summary>
    public static string Label(this Property property) => CaseConversion.ToSentenceCase(property.Name);

    /// <summary>The TypeScript initial value of a required field in an empty record.</summary>
    public static string EmptyValue(this Property property) =>
        property.InputKind() switch
        {
            FormInputKind.Number => "0",
            FormInputKind.Checkbox => "false",
            FormInputKind.Select => $"{property.TsElementType()}Values[0]",
            _ => "\"\"",
        };
}
