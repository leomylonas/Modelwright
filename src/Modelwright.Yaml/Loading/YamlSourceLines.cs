using Modelwright.Core;
using YamlDotNet.Core;

namespace Modelwright.Yaml;

/// <summary>Translates parser offsets into zero-based line and UTF-16 character positions using LF, CRLF and CR line breaks.</summary>
/// <remarks>
/// Parser offsets are used instead of its line and column marks because YAML also treats NEL, LS and PS as breaks,
/// which editors and language-server clients do not.
/// </remarks>
internal sealed class YamlSourceLines
{
    private readonly int[] lineStarts;
    private readonly int length;

    /// <summary>Indexes UTF-16 offsets at the start of each editor line, counting CRLF as one break.</summary>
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

    /// <summary>Converts both parser marks to an end-exclusive source range.</summary>
    internal SourceRange Range(Mark start, Mark end) => new(Position(start.Index), Position(end.Index));

    /// <summary>Finds the editor position of a parser offset, clamping marks to the source bounds.</summary>
    internal SourcePosition Position(long index)
    {
        var offset = (int)Math.Clamp(index, 0, length);
        var line = Array.BinarySearch(lineStarts, offset);
        // Between line starts, use the entry immediately before the binary search insertion point.
        if (line < 0)
            line = ~line - 1;
        return new(line, offset - lineStarts[line]);
    }
}
