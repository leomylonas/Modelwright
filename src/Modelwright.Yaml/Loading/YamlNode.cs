using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>A parsed YAML node with its model-independent source range.</summary>
internal abstract record YamlNode(SourceRange Range);

internal sealed record YamlScalarNode(SourceRange Range) : YamlNode(Range);

internal sealed record YamlSequenceNode(SourceRange Range, IReadOnlyList<YamlNode> Items, int JsonStart) : YamlNode(Range);

internal sealed record YamlMappingNode(SourceRange Range, IReadOnlyList<YamlEntry> Entries) : YamlNode(Range);

internal readonly record struct YamlEntry(string Key, SourceRange KeyRange, YamlNode Value);
