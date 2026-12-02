using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Modelwright.Workspace.Tests;

/// <summary>
/// An independent evaluator for the draft-07 keywords that exported model schemas use.
/// It throws on any keyword it does not understand, so a new exported keyword cannot go untested.
/// </summary>
internal static class MiniSchemaValidator
{
    private static readonly HashSet<string> Annotations =
    [
        "$schema",
        "description",
        "default",
        "title",
    ];

    internal static bool IsValid(JsonNode schema, JsonNode? instance) =>
        Check(schema, schema, instance);

    private static bool Check(JsonNode root, JsonNode schema, JsonNode? instance)
    {
        if (schema is JsonValue flag)
            return flag.GetValue<bool>();

        var keywords = schema.AsObject();
        if (keywords["$ref"] is JsonValue reference)
            return Check(root, Resolve(root, reference.GetValue<string>()), instance);

        foreach (var (keyword, value) in keywords)
        {
            var satisfied = keyword switch
            {
                "type" => MatchesType(value!, instance),
                "enum" => value!
                    .AsArray()
                    .Any(candidate => JsonNode.DeepEquals(candidate, instance)),
                "properties" or "required" or "additionalProperties" => instance is not JsonObject
                    || CheckObject(root, keywords, instance.AsObject(), keyword),
                "items" => instance is not JsonArray array
                    || array.All(item => Check(root, value!, item)),
                "minItems" => instance is not JsonArray array
                    || array.Count >= value!.GetValue<int>(),
                "maxItems" => instance is not JsonArray array
                    || array.Count <= value!.GetValue<int>(),
                "anyOf" => value!.AsArray().Any(branch => Check(root, branch!, instance)),
                "allOf" => value!.AsArray().All(branch => Check(root, branch!, instance)),
                "not" => !Check(root, value!, instance),
                "pattern" => instance is not JsonValue text
                    || !text.TryGetValue<string>(out var s)
                    || Regex.IsMatch(s, value!.GetValue<string>()),
                "minLength" => !IsString(instance, out var s) || s.Length >= value!.GetValue<int>(),
                "maxLength" => !IsString(instance, out var s) || s.Length <= value!.GetValue<int>(),
                "minimum" => !IsNumber(instance, out var n) || n >= value!.GetValue<double>(),
                "maximum" => !IsNumber(instance, out var n) || n <= value!.GetValue<double>(),
                _ when Annotations.Contains(keyword) => true,
                _ => throw new NotSupportedException($"Unsupported schema keyword '{keyword}'."),
            };
            if (!satisfied)
                return false;
        }
        return true;
    }

    private static bool CheckObject(
        JsonNode root,
        JsonObject schema,
        JsonObject instance,
        string keyword
    )
    {
        switch (keyword)
        {
            case "required":
                return schema["required"]!
                    .AsArray()
                    .All(name => instance.ContainsKey(name!.GetValue<string>()));
            case "properties":
                var properties = schema["properties"]!.AsObject();
                return instance.All(member =>
                    !properties.TryGetPropertyValue(member.Key, out var child)
                    || Check(root, child!, member.Value)
                );
            default:
                var known = schema["properties"]?.AsObject();
                return instance.All(member =>
                    known?.ContainsKey(member.Key) == true
                    || Check(root, schema["additionalProperties"]!, member.Value)
                );
        }
    }

    private static bool MatchesType(JsonNode type, JsonNode? instance) =>
        type is JsonArray names
            ? names.Any(name => MatchesType(name!, instance))
            : type.GetValue<string>() switch
            {
                "null" => instance is null,
                "object" => instance is JsonObject,
                "array" => instance is JsonArray,
                "string" => IsString(instance, out _),
                "boolean" => instance is JsonValue flag && flag.TryGetValue<bool>(out _),
                "number" => IsNumber(instance, out _),
                "integer" => IsNumber(instance, out var number) && number == Math.Floor(number),
                var other => throw new NotSupportedException($"Unsupported schema type '{other}'."),
            };

    private static bool IsString(JsonNode? node, out string value)
    {
        value = "";
        return node is JsonValue json && json.TryGetValue(out value!);
    }

    private static bool IsNumber(JsonNode? node, out double value)
    {
        value = 0;
        return node is JsonValue json
            && !json.TryGetValue<string>(out _)
            && !json.TryGetValue<bool>(out _)
            && json.TryGetValue(out value);
    }

    private static JsonNode Resolve(JsonNode root, string reference)
    {
        if (reference == "#")
            return root;
        var node = root;
        foreach (var segment in Uri.UnescapeDataString(reference[2..]).Split('/'))
            node = node![segment.Replace("~1", "/").Replace("~0", "~")];
        return node!;
    }
}
