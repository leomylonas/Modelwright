using System.Buffers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Modelwright.Core;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Modelwright.Yaml;

internal static class YamlJsonDocument
{
    /// <summary>Loads one typed document and binds its source map, retaining a failed document entry if loading reports an error.</summary>
    internal static WorkspaceDocument Read(string identity, string text, Type rootType, List<Diagnostic> diagnostics, WorkspaceSourceMapBuilder sourceMap)
    {
        var lines = new YamlSourceLines(text);
        try
        {
            var root = Deserialize(text, rootType, lines, out var tree, out var json);
            YamlSourceBinder.Bind(identity, root, tree, sourceMap, json.Span);
            return new(identity, text, rootType, root);
        }
        catch (YamlException exception)
        {
            diagnostics.Add(YamlDiagnostics.InvalidYaml(identity, exception.Message, lines.Range(exception.Start, exception.End)));
        }
        catch (DocumentContractException exception)
        {
            diagnostics.Add(YamlDiagnostics.InvalidModelData(identity, exception.Message, exception.Range, exception.Member));
        }
        return new(identity, text, rootType, Root: null);
    }

    /// <summary>Feeds one YAML document through the JSON model contract and maps contract errors back to source ranges.</summary>
    private static object Deserialize(string text, Type rootType, YamlSourceLines lines, out YamlNode tree, out ReadOnlyMemory<byte> json)
    {
        using var input = new StringReader(text);
        var parser = new Parser(input);
        parser.Consume<StreamStart>();
        var document = parser.Consume<DocumentStart>();
        // YamlDotNet inserts the default tag objects even when the source has no directives.
        if (
            document.Version is not null
            || document.Tags?.Any(tag => !Constants.DefaultTagDirectives.Contains(tag, ReferenceEqualityComparer.Instance)) == true
        )
            throw Error(document, YamlDiagnostics.DirectivesNotSupported);
        var buffer = new ArrayBufferWriter<byte>();
        List<TokenLocation> locations = [];
        var shape = parser.Current is MappingStart ? MemberShape.Of(rootType) : null;
        using (var writer = new Utf8JsonWriter(buffer))
            tree = WriteValue(parser, writer, locations, lines, shape, 0);
        parser.Consume<DocumentEnd>();
        parser.Consume<StreamEnd>();
        if (tree is not YamlMappingNode)
            throw new DocumentContractException(YamlDiagnostics.RootMustBeMapping, tree.Range);
        json = buffer.WrittenMemory;

        try
        {
            return JsonSerializer.Deserialize(json.Span, rootType, YamlModelContract.Options) ?? throw new JsonException(YamlDiagnostics.RootCannotBeNull);
        }
        catch (JsonException exception)
        {
            // The JSON buffer is a single line, so the reported byte position indexes the entire buffer.
            var offset = exception.BytePositionInLine ?? 0;
            var index = locations.BinarySearch(
                new(offset, default, default),
                Comparer<TokenLocation>.Create(static (left, right) => left.EndOffset.CompareTo(right.EndOffset))
            );
            var location = locations[Math.Min(index >= 0 ? index : ~index, locations.Count - 1)];
            throw new DocumentContractException(exception.Message, lines.Range(location.Start, location.End), exception.Path);
        }
        catch (NotSupportedException exception)
        {
            throw new DocumentContractException(exception.Message, lines.Range(locations[0].Start, locations[^1].End));
        }
    }

    /// <summary>Translates a YAML value into JSON while capturing its source tree and the emitted token boundaries.</summary>
    private static YamlNode WriteValue(
        IParser parser,
        Utf8JsonWriter writer,
        List<TokenLocation> locations,
        YamlSourceLines lines,
        MemberShape? shape,
        int depth
    )
    {
        var current = parser.Current!;
        const int maxDepth = 64;
        if (depth == maxDepth)
            throw Error(current, YamlDiagnostics.NestingLimitExceeded(maxDepth));
        if (current is AnchorAlias)
            throw Error(current, YamlDiagnostics.AliasesNotSupported);
        if (current is NodeEvent node)
            CheckNode(node);

        switch (current)
        {
            case MappingStart mappingStart:
                parser.MoveNext();
                writer.WriteStartObject();
                Track(writer, locations, current.Start, current.End);
                var names = new HashSet<string>(StringComparer.Ordinal);
                List<YamlEntry> entries = [];
                while (!parser.Accept<MappingEnd>(out _))
                {
                    var key = parser.Consume<Scalar>();
                    CheckNode(key);
                    if (key.Style == ScalarStyle.Plain && (key.Value == "<<" || YamlScalar.Classify(key.Value) != JsonTokenType.String))
                        throw Error(key, YamlDiagnostics.InvalidMappingKey);
                    if (!names.Add(key.Value))
                        throw Error(key, YamlDiagnostics.DuplicateMappingKey(key.Value));
                    writer.WritePropertyName(key.Value);
                    Track(writer, locations, key.Start, key.End);
                    var value = shape?.Kind switch
                    {
                        // Structs are scalars to containment but objects to the JSON contract, so their members keep their shapes.
                        ShapeKind.Model or ShapeKind.Scalar => YamlModelContract
                            .GetMember(Nullable.GetUnderlyingType(shape.Type) ?? shape.Type, key.Value)
                            ?.Shape,
                        ShapeKind.Map => shape.Item,
                        _ => null,
                    };
                    entries.Add(new(key.Value, lines.Range(key.Start, key.End), WriteValue(parser, writer, locations, lines, value, depth + 1)));
                }
                var mappingEnd = parser.Consume<MappingEnd>();
                writer.WriteEndObject();
                Track(writer, locations, current.Start, mappingEnd.End);
                return new YamlMappingNode(
                    Extent(
                        lines,
                        mappingStart.Style == MappingStyle.Flow,
                        current.Start,
                        mappingEnd.Start,
                        entries.Count == 0 ? null : entries[^1].Value.Range.End
                    ),
                    entries
                );
            case SequenceStart sequenceStart:
                parser.MoveNext();
                writer.WriteStartArray();
                var jsonStart = (int)(writer.BytesCommitted + writer.BytesPending) - 1;
                Track(writer, locations, current.Start, current.End);
                var element = shape?.Kind == ShapeKind.Sequence ? shape.Item : null;
                List<YamlNode> items = [];
                while (!parser.Accept<SequenceEnd>(out _))
                    items.Add(WriteValue(parser, writer, locations, lines, element, depth + 1));
                var sequenceEnd = parser.Consume<SequenceEnd>();
                writer.WriteEndArray();
                Track(writer, locations, current.Start, sequenceEnd.End);
                return new YamlSequenceNode(
                    Extent(lines, sequenceStart.Style == SequenceStyle.Flow, current.Start, sequenceEnd.Start, items.Count == 0 ? null : items[^1].Range.End),
                    items,
                    jsonStart
                );
            case Scalar scalar:
                parser.MoveNext();
                // Only plain scalars are eligible for non-string JSON types; quoted values retain their spelling.
                var scalarKind = scalar.Style == ScalarStyle.Plain ? YamlScalar.Classify(scalar.Value) : JsonTokenType.String;
                if (scalarKind == JsonTokenType.Null && shape?.Nullability == ShapeNullability.NotNull)
                    throw new DocumentContractException(YamlDiagnostics.NonNullValueRequired, lines.Range(scalar.Start, scalar.End));
                // The JSON enum converter also accepts case-insensitive names, which this contract forbids.
                var enumType = shape is null ? null : Nullable.GetUnderlyingType(shape.Type) ?? shape.Type;
                if (
                    enumType?.IsEnum == true
                    && scalarKind != JsonTokenType.Null
                    && (scalarKind != JsonTokenType.String || !YamlModelContract.MatchesEnumSpelling(enumType, scalar.Value))
                )
                    throw new DocumentContractException(YamlDiagnostics.InvalidEnumValue, lines.Range(scalar.Start, scalar.End));
                switch (scalarKind)
                {
                    case JsonTokenType.Null:
                        writer.WriteNullValue();
                        break;
                    case JsonTokenType.True:
                        writer.WriteBooleanValue(true);
                        break;
                    case JsonTokenType.False:
                        writer.WriteBooleanValue(false);
                        break;
                    case JsonTokenType.Number:
                        writer.WriteRawValue(scalar.Value);
                        break;
                    default:
                        writer.WriteStringValue(scalar.Value);
                        break;
                }
                Track(writer, locations, scalar.Start, scalar.End);
                return new YamlScalarNode(lines.Range(scalar.Start, scalar.End));
            default:
                throw Error(current, YamlDiagnostics.InvalidNode);
        }
    }

    /// <summary>Finds the source range of a collection, ending at the closer for flow syntax or at the last child for block syntax.</summary>
    private static SourceRange Extent(YamlSourceLines lines, bool flow, Mark start, Mark closer, SourcePosition? lastChildEnd) =>
        new(lines.Position(start.Index), flow || lastChildEnd is null ? lines.Position(closer.Index + 1) : lastChildEnd.Value);

    /// <summary>Associates the current JSON byte boundary with the originating source range.</summary>
    private static void Track(Utf8JsonWriter writer, List<TokenLocation> locations, Mark start, Mark end) =>
        locations.Add(new(writer.BytesCommitted + writer.BytesPending, start, end));

    private readonly record struct TokenLocation(long EndOffset, Mark Start, Mark End);

    /// <summary>A model-contract failure already translated to a source range and optional member path.</summary>
    private sealed class DocumentContractException(string message, SourceRange range, string? member = null) : Exception(message)
    {
        internal SourceRange Range { get; } = range;
        internal string? Member { get; } = member;
    }

    /// <summary>Rejects YAML metadata that would bypass the restricted JSON-like document contract.</summary>
    private static void CheckNode(NodeEvent node)
    {
        if (!node.Anchor.IsEmpty)
            throw Error(node, YamlDiagnostics.AnchorsNotSupported);
        if (!node.Tag.IsEmpty)
            throw Error(node, YamlDiagnostics.TagsNotSupported);
    }

    /// <summary>Creates a YAML syntax error at the offending parser event.</summary>
    private static YamlException Error(ParsingEvent node, string message) => new(node.Start, node.End, message);
}
