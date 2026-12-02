using System.Buffers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

using Modelwright.Core;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Modelwright.Yaml;

internal static partial class YamlJsonDocument
{
    internal static object Read(string text, Type rootType)
    {
        using var input = new StringReader(text);
        var parser = new Parser(input);
        parser.Consume<StreamStart>();
        var document = parser.Consume<DocumentStart>();
        // YamlDotNet inserts the default tag objects even when the source has no directives.
        if (document.Version is not null || document.Tags?.Any(tag =>
            !Constants.DefaultTagDirectives.Contains(tag, ReferenceEqualityComparer.Instance)) == true)
            throw Error(document, "YAML directives are not supported.");
        var buffer = new ArrayBufferWriter<byte>();
        List<TokenLocation> locations = [];
        using (var writer = new Utf8JsonWriter(buffer))
            WriteValue(parser, writer, locations, rootType, null, 0);
        parser.Consume<DocumentEnd>();
        parser.Consume<StreamEnd>();

        try
        {
            return JsonSerializer.Deserialize(buffer.WrittenSpan, rootType, YamlModelContract.Options)
                ?? throw new JsonException("The document root cannot be null.");
        }
        catch (JsonException exception)
        {
            var offset = exception.BytePositionInLine ?? 0;
            var index = locations.BinarySearch(new(offset, default, default),
                Comparer<TokenLocation>.Create(static (left, right) => left.EndOffset.CompareTo(right.EndOffset)));
            var location = locations[Math.Min(index >= 0 ? index : ~index, locations.Count - 1)];
            throw new DocumentContractException(exception.Message, ToRange(location.Start, location.End), exception.Path);
        }
        catch (NotSupportedException exception)
        {
            throw new DocumentContractException(exception.Message, ToRange(locations[0].Start, locations[^1].End));
        }
    }

    private static void WriteValue(IParser parser, Utf8JsonWriter writer, List<TokenLocation> locations,
        Type? type, NullabilityInfo? nullability, int depth)
    {
        var current = parser.Current!;
        var contract = type is null ? null : YamlModelContract.Options.GetTypeInfo(type);
        if (depth == 64)
            throw Error(current, "YAML nesting exceeds the limit of 64 levels.");
        if (current is AnchorAlias)
            throw Error(current, "YAML aliases are not supported.");
        if (current is NodeEvent node)
            CheckNode(node);

        switch (current)
        {
            case MappingStart:
                parser.MoveNext();
                writer.WriteStartObject();
                Track(writer, locations, current.Start, current.End);
                var names = new HashSet<string>(StringComparer.Ordinal);
                while (!parser.Accept<MappingEnd>(out _))
                {
                    var key = parser.Consume<Scalar>();
                    CheckNode(key);
                    if (key.Style == ScalarStyle.Plain && (key.Value == "<<" || Classify(key.Value) != JsonTokenType.String))
                        throw Error(key, "Mapping keys must be strings; YAML merge keys are not supported.");
                    if (!names.Add(key.Value))
                        throw Error(key, $"Duplicate mapping key '{key.Value}'.");
                    writer.WritePropertyName(key.Value);
                    Track(writer, locations, key.Start, key.End);
                    var member = contract?.Kind switch
                    {
                        JsonTypeInfoKind.Object => YamlModelContract.GetMember(contract, key.Value),
                        JsonTypeInfoKind.Dictionary => new(contract.ElementType, CollectionItem(nullability)),
                        _ => default
                    };
                    WriteValue(parser, writer, locations, member.Type, member.Nullability, depth + 1);
                }
                var mappingEnd = parser.Consume<MappingEnd>();
                writer.WriteEndObject();
                Track(writer, locations, current.Start, mappingEnd.End);
                break;
            case SequenceStart:
                parser.MoveNext();
                writer.WriteStartArray();
                Track(writer, locations, current.Start, current.End);
                var elementType = contract?.Kind == JsonTypeInfoKind.Enumerable ? contract.ElementType : null;
                var elementNullability = CollectionItem(nullability);
                while (!parser.Accept<SequenceEnd>(out _))
                    WriteValue(parser, writer, locations, elementType, elementNullability, depth + 1);
                var sequenceEnd = parser.Consume<SequenceEnd>();
                writer.WriteEndArray();
                Track(writer, locations, current.Start, sequenceEnd.End);
                break;
            case Scalar scalar:
                parser.MoveNext();
                var scalarKind = scalar.Style == ScalarStyle.Plain ? Classify(scalar.Value) : JsonTokenType.String;
                if (scalarKind == JsonTokenType.Null && (depth == 0 || nullability?.WriteState == NullabilityState.NotNull))
                    throw new DocumentContractException("A non-null value is required.", ToRange(scalar.Start, scalar.End));
                var enumType = type is null ? null : Nullable.GetUnderlyingType(type) ?? type;
                if (enumType?.IsEnum == true && scalarKind != JsonTokenType.Null
                    && (scalarKind != JsonTokenType.String || (!enumType.IsDefined(typeof(FlagsAttribute)) && scalar.Value.Contains(','))))
                    throw new DocumentContractException("An enum value must be a string name.", ToRange(scalar.Start, scalar.End));
                switch (scalarKind)
                {
                    case JsonTokenType.Null: writer.WriteNullValue(); break;
                    case JsonTokenType.True: writer.WriteBooleanValue(true); break;
                    case JsonTokenType.False: writer.WriteBooleanValue(false); break;
                    case JsonTokenType.Number: writer.WriteRawValue(scalar.Value); break;
                    default: writer.WriteStringValue(scalar.Value); break;
                }
                Track(writer, locations, scalar.Start, scalar.End);
                break;
            default:
                throw Error(current, "Expected a YAML mapping, sequence or scalar.");
        }
    }

    private static NullabilityInfo? CollectionItem(NullabilityInfo? nullability) =>
        nullability?.ElementType ?? (nullability?.GenericTypeArguments.Length > 0 ? nullability.GenericTypeArguments[^1] : null);

    private static void Track(Utf8JsonWriter writer, List<TokenLocation> locations, Mark start, Mark end) =>
        locations.Add(new(writer.BytesCommitted + writer.BytesPending, start, end));

    internal static SourceRange ToRange(Mark start, Mark end) =>
        new(new((int)start.Line - 1, (int)start.Column - 1), new((int)end.Line - 1, (int)end.Column - 1));

    private readonly record struct TokenLocation(long EndOffset, Mark Start, Mark End);

    internal sealed class DocumentContractException(string message, SourceRange range, string? member = null) : Exception(message)
    {
        internal SourceRange Range { get; } = range;
        internal string? Member { get; } = member;
    }

    private static JsonTokenType Classify(string value) => value switch
    {
        "" or "~" or "null" or "Null" or "NULL" => JsonTokenType.Null,
        "true" or "True" or "TRUE" => JsonTokenType.True,
        "false" or "False" or "FALSE" => JsonTokenType.False,
        _ => JsonNumber().IsMatch(value) ? JsonTokenType.Number : JsonTokenType.String
    };

    private static void CheckNode(NodeEvent node)
    {
        if (!node.Anchor.IsEmpty)
            throw Error(node, "YAML anchors are not supported.");
        if (!node.Tag.IsEmpty)
            throw Error(node, "Explicit YAML tags are not supported.");
    }

    private static YamlException Error(ParsingEvent node, string message) => new(node.Start, node.End, message);

    [GeneratedRegex(@"\A-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z", RegexOptions.NonBacktracking)]
    private static partial Regex JsonNumber();
}
