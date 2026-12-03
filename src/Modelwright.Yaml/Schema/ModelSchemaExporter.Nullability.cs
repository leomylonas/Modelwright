using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Modelwright.Yaml;

public static partial class ModelSchemaExporter
{
    /// <summary>Aligns item and dictionary value nullability, including nested collections, with the loader's contract.</summary>
    private static void AllowNullElements(JsonObject schema, JsonTypeInfoKind collection, NullabilityInfo nullability)
    {
        var keyword = collection == JsonTypeInfoKind.Dictionary ? "additionalProperties" : "items";
        var element = YamlModelContract.GetItemNullability(nullability);
        if (element is null || schema[keyword] is not JsonObject child)
            return;
        if (child["$ref"] is { } reference)
        {
            if (element.WriteState == NullabilityState.NotNull)
            {
                // The shared target may have been made nullable at its first use.
                child.Remove("$ref");
                child["allOf"] = new JsonArray(new JsonObject { ["$ref"] = reference });
                child["not"] = new JsonObject { ["type"] = "null" };
            }
            else
            {
                AllowNull(child);
            }
            return;
        }

        var elementKind = YamlModelContract.Options.GetTypeInfo(element.Type).Kind;
        if (elementKind is JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary)
            AllowNullElements(child, elementKind, element);
        if (element.WriteState != NullabilityState.NotNull)
            AllowNull(child);
    }

    /// <summary>Admits null by extending the type and enum keywords or by adding a separate schema alternative.</summary>
    private static void AllowNull(JsonObject schema)
    {
        switch (schema["type"])
        {
            case JsonArray types when types.Any(type => type!.GetValue<string>() == "null"):
                return;
            case JsonArray types:
                types.Add("null");
                break;
            case JsonValue type:
                schema["type"] = new JsonArray(type.GetValue<string>(), "null");
                break;
            default:
                // Wrapping an untyped schema also preserves references, whose siblings draft-07 ignores.
                var alternatives = new JsonArray();
                schema.ReplaceWith(new JsonObject { ["anyOf"] = alternatives });
                alternatives.Add(schema);
                alternatives.Add(new JsonObject { ["type"] = "null" });
                return;
        }
        if (schema["enum"] is JsonArray values)
            values.Add(null);
    }
}
