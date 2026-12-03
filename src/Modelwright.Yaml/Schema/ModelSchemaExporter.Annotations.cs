using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Modelwright.Core;

namespace Modelwright.Yaml;

public static partial class ModelSchemaExporter
{
    /// <summary>Applies CLR nullability and editor-only data annotations to a serialized property.</summary>
    private static void AnnotateMember(
        JsonObject schema,
        JsonPropertyInfo property,
        JsonTypeInfo typeInfo,
        NullabilityInfoContext nullability,
        CollectionNullability collections
    )
    {
        if (property.AttributeProvider is not PropertyInfo clr)
            return;
        // Read the annotations from the reflected property itself: the descriptor of its declaring type may not describe it.
        var shape = MemberShape.Of(clr, nullability);
        if (shape.IsCollection)
            collections.AnnotateItems(schema, shape);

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
}
