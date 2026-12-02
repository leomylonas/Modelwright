using System.Text.Json;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Modelwright.Yaml;

/// <summary>Explicitly writes model objects as YAML using the same contract as loading.</summary>
/// <remarks>
/// Output is semantic: property names, string enums and nullability follow the loading contract, and
/// references are written as scalar identifiers without their resolved targets. Comments, anchors and
/// formatting of any previously loaded text are not preserved. This is independent of generation.
/// </remarks>
public static partial class YamlModelSerializer
{
    /// <summary>Serialises a model root to a YAML document that loads back to the same semantic values.</summary>
    public static string Serialize(object model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var element = JsonSerializer.SerializeToElement(
            model,
            model.GetType(),
            YamlModelContract.Options
        );
        var text = new StringWriter { NewLine = "\n" };
        var emitter = new Emitter(text);
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart(null, null, true));
        Write(emitter, element);
        emitter.Emit(new DocumentEnd(true));
        emitter.Emit(new StreamEnd());
        return text.ToString();
    }

    private static void Write(Emitter emitter, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var properties = element.EnumerateObject().ToArray();
                emitter.Emit(
                    new MappingStart(
                        null,
                        null,
                        true,
                        properties.Length == 0 ? MappingStyle.Flow : MappingStyle.Block
                    )
                );
                foreach (var property in properties)
                {
                    WriteString(emitter, property.Name);
                    Write(emitter, property.Value);
                }
                emitter.Emit(new MappingEnd());
                break;
            case JsonValueKind.Array:
                var items = element.EnumerateArray().ToArray();
                emitter.Emit(
                    new SequenceStart(
                        null,
                        null,
                        true,
                        items.Length == 0 ? SequenceStyle.Flow : SequenceStyle.Block
                    )
                );
                foreach (var item in items)
                    Write(emitter, item);
                emitter.Emit(new SequenceEnd());
                break;
            case JsonValueKind.String:
                WriteString(emitter, element.GetString()!);
                break;
            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
            case JsonValueKind.Null:
                emitter.Emit(
                    new Scalar(null, null, element.GetRawText(), ScalarStyle.Plain, true, false)
                );
                break;
            default:
                throw new InvalidOperationException(
                    $"Unsupported JSON value kind '{element.ValueKind}'."
                );
        }
    }

    private static void WriteString(Emitter emitter, string value) =>
        emitter.Emit(
            new Scalar(
                null,
                null,
                value,
                SafePlain().IsMatch(value)
                && YamlJsonDocument.Classify(value) == JsonTokenType.String
                    ? ScalarStyle.Plain
                    : ScalarStyle.DoubleQuoted,
                true,
                true
            )
        );

    [GeneratedRegex(
        @"\A[A-Za-z_][A-Za-z0-9_.-]*(?: [A-Za-z0-9_.-]+)*\z",
        RegexOptions.NonBacktracking
    )]
    private static partial Regex SafePlain();
}
