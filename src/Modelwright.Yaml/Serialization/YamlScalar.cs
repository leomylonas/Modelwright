using System.Text.Json;
using System.Text.RegularExpressions;

namespace Modelwright.Yaml;

internal static partial class YamlScalar
{
    // Classify plain scalars as JSON numbers, YAML nulls/booleans, or strings.
    internal static JsonTokenType Classify(string value) =>
        value switch
        {
            "" or "~" or "null" or "Null" or "NULL" => JsonTokenType.Null,
            "true" or "True" or "TRUE" => JsonTokenType.True,
            "false" or "False" or "FALSE" => JsonTokenType.False,
            _ => JsonNumber().IsMatch(value) ? JsonTokenType.Number : JsonTokenType.String,
        };

    [GeneratedRegex(@"\A-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z", RegexOptions.NonBacktracking)]
    private static partial Regex JsonNumber();
}
