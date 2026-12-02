using System.IO.Enumeration;

namespace Modelwright.Generation;

internal readonly struct GenerationPathPattern
{
    private readonly string _literalPrefix;
    private readonly string[]? _segments;

    internal GenerationPathPattern(string pattern)
    {
        var wildcard = pattern.AsSpan().IndexOfAny('*', '?');
        if (wildcard < 0)
        {
            _literalPrefix = pattern;
            return;
        }

        _segments = pattern.Split('/');
        var separator = pattern.AsSpan(0, wildcard).LastIndexOf('/');
        _literalPrefix = separator < 0 ? "" : pattern[..separator];
    }

    internal bool Matches(string path, bool protectAncestors = false)
    {
        if (protectAncestors && ContainsPath(path, _literalPrefix))
            return true;
        if (_literalPrefix.Length != 0 && !ContainsPath(_literalPrefix, path))
            return false;
        if (_segments is null || MatchesGlob(_segments, path))
            return true;
        if (!protectAncestors)
            return false;

        // A write below a missing protected file would create a directory in its place.
        var parent = path.AsSpan();
        for (
            var separator = parent.LastIndexOf('/');
            separator > _literalPrefix.Length;
            separator = parent.LastIndexOf('/')
        )
        {
            parent = parent[..separator];
            if (MatchesGlob(_segments, parent))
                return true;
        }

        return false;
    }

    internal static bool Overlaps(string first, string second) =>
        ContainsPath(first, second) || ContainsPath(second, first);

    private static bool ContainsPath(string parent, string path) =>
        path.StartsWith(parent, StringComparison.OrdinalIgnoreCase)
        && (path.Length == parent.Length || path[parent.Length] == '/');

    private static bool MatchesGlob(string[] segments, ReadOnlySpan<char> path)
    {
        var index = 0;
        var retryIndex = -1;
        ReadOnlySpan<char> retryPath = default;
        while (!path.IsEmpty)
        {
            if (index < segments.Length && segments[index] == "**")
            {
                // Try zero segments first, consuming one more on each failed match.
                retryIndex = ++index;
                retryPath = path;
                continue;
            }

            var slash = path.IndexOf('/');
            var segment = slash < 0 ? path : path[..slash];
            if (
                index < segments.Length
                && FileSystemName.MatchesSimpleExpression(
                    segments[index],
                    segment,
                    ignoreCase: true
                )
            )
            {
                ++index;
                path = slash < 0 ? default : path[(slash + 1)..];
                continue;
            }

            if (retryIndex < 0 || retryPath.IsEmpty)
                return false;
            var retrySlash = retryPath.IndexOf('/');
            retryPath = retrySlash < 0 ? default : retryPath[(retrySlash + 1)..];
            path = retryPath;
            index = retryIndex;
        }

        while (index < segments.Length && segments[index] == "**")
            ++index;
        return index == segments.Length;
    }
}
