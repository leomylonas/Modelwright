using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>A static JSON Schema for one registered root type and the repository-relative file it belongs in.</summary>
/// <param name="RootType">The CLR root type the schema describes.</param>
/// <param name="Path">The repository-relative schema destination from the registration.</param>
/// <param name="Text">The complete schema document: UTF-8 JSON with LF line endings and a trailing newline.</param>
public sealed record ModelSchema(Type RootType, string Path, string Text);

/// <summary>
/// Exports JSON Schema (draft-07) from registered root CLR types. The schema is derived from the same serialisation
/// contract the YAML loader uses and from CLR metadata alone: no model files, instances or registry symbols are read,
/// so identical metadata always yields identical text.
/// </summary>
/// <remarks>
/// <para>Matched with the loader: camelCase names, <c>required</c> members and constructor parameters, nullability of
/// members, collection items and dictionary values, camelCase string enums, no unknown members at any level, and
/// reference wrappers (including inside collections) as non-empty strings. Members appear in declaration order.</para>
/// <para>Tooling-only metadata: <see cref="DescriptionAttribute"/> becomes <c>description</c>; <see cref="RangeAttribute"/>
/// becomes <c>minimum</c>/<c>maximum</c> (with the exclusive variants); <see cref="MinLengthAttribute"/>,
/// <see cref="MaxLengthAttribute"/>, <see cref="LengthAttribute"/> and <see cref="StringLengthAttribute"/> become
/// <c>minLength</c>/<c>maxLength</c> on strings and <c>minItems</c>/<c>maxItems</c> on collections;
/// <see cref="RegularExpressionAttribute"/> becomes <c>pattern</c>; <see cref="DefaultValueAttribute"/> becomes
/// <c>default</c>. The YAML loader does not enforce these annotations, so a document can load while an editor reports
/// a schema warning. Attributes on positional record parameters must target the property (<c>[property: Range(1, 9)]</c>).</para>
/// </remarks>
public static class ModelSchemaExporter
{
    /// <summary>The JSON Schema dialect declared by every exported schema.</summary>
    public const string Dialect = "http://json-schema.org/draft-07/schema#";

    private static readonly JsonSchemaExporterOptions ExporterOptions = new() { TreatNullObliviousAsNonNullable = true, TransformSchemaNode = Transform };

    private static readonly JsonSerializerOptions WriterOptions = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Exports the schema text for a root type.</summary>
    /// <param name="rootType">A root CLR type registered with the YAML loader.</param>
    public static string Export(Type rootType)
    {
        ArgumentNullException.ThrowIfNull(rootType);
        var exported = YamlModelContract.Options.GetJsonSchemaAsNode(rootType, ExporterOptions).AsObject();
        var document = new JsonObject { ["$schema"] = Dialect };
        // Move nodes to put the dialect first; a JSON node cannot have two parents.
        foreach (var (name, value) in exported.ToArray())
        {
            exported.Remove(name);
            document[name] = value;
        }
        return document.ToJsonString(WriterOptions) + "\n";
    }

    /// <summary>Exports every registered schema, ordered by destination so output never depends on registration order.</summary>
    /// <exception cref="InvalidOperationException">Different root types share one schema destination.</exception>
    public static IReadOnlyList<ModelSchema> Export(YamlWorkspaceBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        foreach (var (_, message) in builder.SchemaDestinationConflicts())
            throw new InvalidOperationException(message);
        var destinations = builder
            .Registrations.Select(registration => (registration.SchemaPath, registration.RootType))
            .Distinct()
            .OrderBy(destination => destination.SchemaPath, StringComparer.Ordinal)
            .ThenBy(destination => destination.RootType.ToString(), StringComparer.Ordinal)
            .ToArray();
        return destinations.Select(destination => new ModelSchema(destination.RootType, destination.SchemaPath, Export(destination.RootType))).ToArray();
    }

    /// <summary>Adapts framework-generated schema nodes to the YAML contract and adds tooling annotations.</summary>
    private static JsonNode Transform(JsonSchemaExporterContext context, JsonNode node)
    {
        var type = context.TypeInfo.Type;
        if (IsReference(type))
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
                    if (!IsReference(member.PropertyType) || members[member.Name] is not JsonObject slot)
                        continue;
                    if (!slot.ContainsKey("type"))
                        members[member.Name] = slot = ReferenceSchema(slot, member is { IsGetNullable: true } or { IsSetNullable: true });
                    AddDescription(slot, member.PropertyType, member);
                }
                break;
            case JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary:
                var keyword = context.TypeInfo.Kind == JsonTypeInfoKind.Dictionary ? "additionalProperties" : "items";
                if (ElementType(type) is { } elementType && IsReference(elementType) && !schema.ContainsKey(keyword))
                    schema[keyword] = ReferenceSchema(null, false);
                break;
        }

        if (context.PropertyInfo is { } property)
            AnnotateMember(schema, property, context.TypeInfo);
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

    /// <summary>Recognises model reference wrappers, whose schema describes the identifier rather than the target.</summary>
    private static bool IsReference(Type type) => MetamodelDescriptor.GetReferenceTarget(type) is not null;

    /// <summary>Gets the array item or the last generic argument, which is the value type for a dictionary.</summary>
    private static Type? ElementType(Type collection) =>
        collection.IsArray ? collection.GetElementType()
        : collection.IsGenericType ? collection.GenericTypeArguments[^1]
        : null;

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
            foreach (var (keyword, value) in existing.ToArray())
            {
                existing.Remove(keyword);
                reference[keyword] = value;
            }
        return reference;
    }

    /// <summary>Builds a schema with its explicit type keyword before the existing keywords.</summary>
    private static JsonObject WithType(JsonObject schema, string type)
    {
        var typed = new JsonObject { ["type"] = type };
        foreach (var (keyword, value) in schema.ToArray())
        {
            schema.Remove(keyword);
            typed[keyword] = value;
        }
        return typed;
    }

    /// <summary>Applies CLR nullability and editor-only data annotations to a serialized property.</summary>
    private static void AnnotateMember(JsonObject schema, JsonPropertyInfo property, JsonTypeInfo typeInfo)
    {
        if (property.AttributeProvider is not PropertyInfo clr)
            return;
        if (typeInfo.Kind is JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary)
            AllowNullElements(schema, typeInfo.Kind, new NullabilityInfoContext().Create(clr));

        var isString = HasType(schema, "string");
        var isNumber = HasType(schema, "integer") || HasType(schema, "number");
        var isArray = HasType(schema, "array");
        foreach (var attribute in clr.GetCustomAttributes(inherit: true))
        {
            switch (attribute)
            {
                case RangeAttribute range when isNumber:
                    schema[range.MinimumIsExclusive ? "exclusiveMinimum" : "minimum"] = Number(range.Minimum);
                    schema[range.MaximumIsExclusive ? "exclusiveMaximum" : "maximum"] = Number(range.Maximum);
                    break;
                case MinLengthAttribute min:
                    Bound(schema, isString, isArray, min.Length, null);
                    break;
                case MaxLengthAttribute max:
                    Bound(schema, isString, isArray, null, max.Length);
                    break;
                case LengthAttribute length:
                    Bound(schema, isString, isArray, length.MinimumLength, length.MaximumLength);
                    break;
                case StringLengthAttribute length when isString:
                    Bound(schema, isString, isArray, length.MinimumLength, length.MaximumLength);
                    break;
                case RegularExpressionAttribute pattern when isString:
                    schema["pattern"] = pattern.Pattern;
                    break;
                case DefaultValueAttribute { Value: { } value }:
                    schema["default"] = JsonSerializer.SerializeToNode(value, typeInfo);
                    break;
            }
        }
    }

    /// <summary>Converts an annotation's numeric limit without depending on the current culture.</summary>
    private static JsonNode? Number(object? value) => value is null ? null : JsonValue.Create(Convert.ToDouble(value, CultureInfo.InvariantCulture));

    /// <summary>Adds applicable length constraints for strings or arrays, omitting an unbounded maximum.</summary>
    private static void Bound(JsonObject schema, bool isString, bool isArray, int? min, int? max)
    {
        var (minKeyword, maxKeyword) =
            isString ? ("minLength", "maxLength")
            : isArray ? ("minItems", "maxItems")
            : (null, null);
        if (minKeyword is null)
            return;
        if (min is { } minimum)
            schema[minKeyword] = minimum;
        if (max is { } maximum && maximum >= 0)
            schema[maxKeyword!] = maximum;
    }

    /// <summary>Checks for a type keyword whether it names one type or a union of types.</summary>
    private static bool HasType(JsonObject schema, string name) =>
        schema["type"] switch
        {
            JsonValue single => single.GetValue<string>() == name,
            JsonArray several => several.Any(candidate => candidate!.GetValue<string>() == name),
            _ => false,
        };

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
