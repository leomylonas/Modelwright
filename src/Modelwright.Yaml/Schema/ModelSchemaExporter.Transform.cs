using System.ComponentModel;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using Modelwright.Core;

namespace Modelwright.Yaml;

public static partial class ModelSchemaExporter
{
    /// <summary>Adapts framework-generated schema nodes to the YAML contract and adds tooling annotations.</summary>
    private static JsonNode Transform(JsonSchemaExporterContext context, JsonNode node, NullabilityInfoContext nullability, CollectionNullability collections)
    {
        var type = context.TypeInfo.Type;
        if (MemberShape.GetReferenceTarget(type) is not null)
            return ReferenceSchema(null, context.PropertyInfo is { IsGetNullable: true } or { IsSetNullable: true });
        if (node is not JsonObject schema)
            return node;
        if (schema["$ref"] is JsonValue reference)
        {
            // The framework escapes the JSON Pointer tokens, but not their URI representation.
            var pointer = reference.GetValue<string>();
            if (pointer.Length > 1)
                schema["$ref"] = "#" + string.Join('/', pointer[1..].Split('/').Select(Uri.EscapeDataString));
            return schema;
        }

        if (schema.ContainsKey("enum") && !schema.ContainsKey("type"))
            schema = WithType(schema, "string");

        // The exporter leaves reference wrappers (custom converters) unspecified in some positions, so fill them from the contract.
        switch (context.TypeInfo.Kind)
        {
            case JsonTypeInfoKind.Object when schema["properties"] is JsonObject members:
                foreach (var member in context.TypeInfo.Properties)
                {
                    if (MemberShape.GetReferenceTarget(member.PropertyType) is null || members[member.Name] is not JsonObject slot)
                        continue;
                    if (!slot.ContainsKey("type"))
                        members[member.Name] = slot = ReferenceSchema(slot, member is { IsGetNullable: true } or { IsSetNullable: true });
                    AddDescription(slot, member.PropertyType, member);
                }
                break;
            case JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary:
                var keyword = context.TypeInfo.Kind == JsonTypeInfoKind.Dictionary ? "additionalProperties" : "items";
                if (!schema.ContainsKey(keyword) && context.TypeInfo.ElementType is { } element && MemberShape.GetReferenceTarget(element) is not null)
                    schema[keyword] = ReferenceSchema(null, false);
                break;
        }

        if (context.PropertyInfo is { } property)
            AnnotateMember(schema, property, context.TypeInfo, nullability, collections);
        AddDescription(schema, type, context.PropertyInfo);
        return schema;
    }

    /// <summary>Uses the property's description before the type's, without replacing an existing description.</summary>
    private static void AddDescription(JsonObject schema, Type type, JsonPropertyInfo? property)
    {
        if (
            !schema.ContainsKey("description")
            && (
                property?.AttributeProvider?.GetCustomAttributes(typeof(DescriptionAttribute), true).OfType<DescriptionAttribute>().FirstOrDefault()
                ?? type.GetCustomAttribute<DescriptionAttribute>()
            )
                is { Description.Length: > 0 } description
        )
            schema["description"] = description.Description;
    }

    /// <summary>Describes a nonblank identifier while retaining keywords such as a constructor default.</summary>
    private static JsonObject ReferenceSchema(JsonObject? existing, bool nullable)
    {
        var reference = new JsonObject
        {
            ["type"] = nullable ? new JsonArray("string", "null") : "string",
            ["minLength"] = 1,
            ["pattern"] = "\\S",
        };
        if (existing is not null)
            MoveKeywords(existing, reference);
        return reference;
    }

    /// <summary>Builds a schema with its explicit type keyword before the existing keywords.</summary>
    private static JsonObject WithType(JsonObject schema, string type)
    {
        var typed = new JsonObject { ["type"] = type };
        MoveKeywords(schema, typed);
        return typed;
    }

    /// <summary>Moves keywords in order, detaching each node before assigning it a new parent.</summary>
    private static void MoveKeywords(JsonObject source, JsonObject destination)
    {
        foreach (var (keyword, value) in source.ToArray())
        {
            source.Remove(keyword);
            destination[keyword] = value;
        }
    }
}
