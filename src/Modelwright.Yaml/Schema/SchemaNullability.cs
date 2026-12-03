using System.Reflection;
using System.Text.Json.Nodes;
using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>
/// Applies CLR nullability to a schema in two steps that <see cref="ModelSchemaExporter.Export(Type)"/> runs around the framework exporter.
/// <see cref="Annotate"/> runs while the framework visits each property and handles inline schemas at once. A shared collection schema
/// may not be emitted yet at its use site, so <see cref="Resolve"/> runs on the finished document to wrap, specialise or relax those references.
/// </summary>
internal sealed class SchemaNullability
{
    private readonly NullabilityInfoContext _context = new();
    private readonly Dictionary<JsonObject, MemberShape> _inlineShapes = new();
    private readonly List<(JsonObject Schema, MemberShape Shape, JsonObject? Variant)> _references = [];

    /// <summary>Reads the shape of a reflected property, including the nullability of its collection items.</summary>
    public MemberShape ShapeOf(PropertyInfo property) => MemberShape.Of(property, _context);

    /// <summary>The JSON Schema keyword holding the item schema of a collection: dictionary values or sequence items.</summary>
    private static string ItemKeyword(MemberShape collection) => collection.Kind == ShapeKind.Map ? "additionalProperties" : "items";

    /// <summary>Aligns items of inline collections and records uses of shared collection schemas.</summary>
    public void Annotate(JsonObject schema, MemberShape collection)
    {
        if (collection.Item is not { Nullability: not ShapeNullability.Unknown } item || schema[ItemKeyword(collection)] is not JsonObject child)
            return;

        if (item.IsCollection)
        {
            if (child.ContainsKey("$ref"))
            {
                _references.Add((child, item, null));
                return;
            }
            _inlineShapes.Add(child, item);
            Annotate(child, item);
        }
        SetNullability(child, item.Nullability);
    }

    public void Resolve(JsonObject document)
    {
        // Plan variants before wrapping or replacing references: a recursive model can point to a collection
        // whose schema had not yet been emitted when the framework visited the use site.
        for (var i = 0; i < _references.Count; i++)
        {
            var (schema, shape, _) = _references[i];
            var pointer = schema["$ref"]!.GetValue<string>();
            _references[i] = (schema, shape, Specialize(document, ref pointer, shape));
        }
        foreach (var (schema, shape, variant) in _references)
        {
            if (variant is not null)
                schema.ReplaceWith(variant);
            SetNullability(variant ?? schema, shape.Nullability);
        }
    }

    private JsonObject? Specialize(JsonObject document, ref string pointer, MemberShape shape)
    {
        if (shape.Item is not { Nullability: not ShapeNullability.Unknown } item)
            return null;

        var target = ResolvePointer(document, pointer);
        while (target["$ref"] is JsonValue reference)
        {
            pointer = reference.GetValue<string>();
            target = ResolvePointer(document, pointer);
        }

        var keyword = ItemKeyword(shape);
        if (target[keyword] is not JsonObject || (_inlineShapes.TryGetValue(target, out var first) && SameItems(first, shape)))
            return null;

        // Copy only the conflicting collection levels, not the model schemas they contain. Leaf references
        // stay anchored at the original location, including when the model itself is recursive.
        var itemPointer = pointer + "/" + keyword;
        var child = Specialize(document, ref itemPointer, item) ?? new JsonObject { ["$ref"] = itemPointer };
        var variant = new JsonObject();
        foreach (var (name, value) in target)
            variant.Add(name, name == keyword ? child : value?.DeepClone());
        SetNullability(child, item.Nullability);
        return variant;
    }

    private static bool SameItems(MemberShape first, MemberShape second)
    {
        while (second.Item is { Nullability: not ShapeNullability.Unknown } requested)
        {
            if (first.Item is not { } existing || existing.Nullability != requested.Nullability)
                return false;
            first = existing;
            second = requested;
        }
        return true;
    }

    private static JsonObject ResolvePointer(JsonObject document, string pointer)
    {
        JsonNode? node = document;
        if (pointer != "#")
            foreach (var token in pointer[2..].Split('/'))
            {
                var key = Uri.UnescapeDataString(token).Replace("~1", "/").Replace("~0", "~");
                node = node is JsonArray array ? array[int.Parse(key, System.Globalization.CultureInfo.InvariantCulture)] : node![key];
            }
        return node!.AsObject();
    }

    private static void SetNullability(JsonObject schema, ShapeNullability nullability)
    {
        if (nullability == ShapeNullability.Nullable)
        {
            AllowNull(schema);
        }
        else if (schema["$ref"] is { } reference)
        {
            // The shared target may have been made nullable at its first use.
            schema.Remove("$ref");
            schema["allOf"] = new JsonArray(new JsonObject { ["$ref"] = reference });
            schema["not"] = new JsonObject { ["type"] = "null" };
        }
        else if (schema["type"] is JsonArray types)
        {
            for (var i = 0; i < types.Count; i++)
                if (types[i]!.GetValue<string>() == "null")
                {
                    types.RemoveAt(i);
                    break;
                }
        }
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
