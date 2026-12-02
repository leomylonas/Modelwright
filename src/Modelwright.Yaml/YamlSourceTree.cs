using Modelwright.Core;
using YamlDotNet.Core;

namespace Modelwright.Yaml;

/// <summary>A parsed YAML node with its model-independent source range.</summary>
internal abstract record YamlNode(SourceRange Range);

internal sealed record YamlScalarNode(SourceRange Range) : YamlNode(Range);

internal sealed record YamlSequenceNode(SourceRange Range, IReadOnlyList<YamlNode> Items) : YamlNode(Range);

internal sealed record YamlMappingNode(SourceRange Range, IReadOnlyList<YamlEntry> Entries) : YamlNode(Range);

internal readonly record struct YamlEntry(string Key, SourceRange KeyRange, YamlNode Value);

/// <summary>Translates parser offsets into zero-based line and UTF-16 character positions using LF, CRLF and CR line breaks.</summary>
/// <remarks>
/// Parser offsets are used instead of its line and column marks because YAML also treats NEL, LS and PS as breaks,
/// which editors and language-server clients do not.
/// </remarks>
internal sealed class YamlSourceLines
{
    private readonly int[] lineStarts;
    private readonly int length;

    internal YamlSourceLines(string text)
    {
        length = text.Length;
        List<int> starts = [0];
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                i++;
            else if (text[i] != '\r' && text[i] != '\n')
                continue;
            starts.Add(i + 1);
        }
        lineStarts = [.. starts];
    }

    internal SourceRange Range(Mark start, Mark end) => new(Position(start.Index), Position(end.Index));

    internal SourcePosition Position(long index)
    {
        var offset = (int)Math.Clamp(index, 0, length);
        var line = Array.BinarySearch(lineStarts, offset);
        if (line < 0)
            line = ~line - 1;
        return new(line, offset - lineStarts[line]);
    }
}
