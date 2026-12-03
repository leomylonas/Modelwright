using System.IO.Enumeration;

namespace Modelwright.Core;

/// <summary>A root-anchored, slash-separated glob where the caller states whether matching ignores case.</summary>
/// <remarks>
/// '*' and '?' match within one segment. A whole-segment '**' spans any number of directories, and a trailing '**' needs at least one
/// more segment. Discovery matches case-sensitively because it is a documented contract; path protection matches case-insensitively so
/// a rule holds on case-insensitive filesystems.
/// </remarks>
internal sealed class PathGlob
{
    private readonly string[] segments;
    private readonly bool ignoreCase;

    /// <summary>Splits a glob into segments, rejecting '**' inside a longer segment.</summary>
    internal PathGlob(string pattern, bool ignoreCase)
    {
        segments = pattern.Split('/');
        this.ignoreCase = ignoreCase;
        foreach (var segment in segments)
            if (segment != "**" && segment.Contains("**", StringComparison.Ordinal))
                throw new ArgumentException("The recursive '**' wildcard must occupy a whole path segment.", nameof(pattern));
    }

    /// <summary>Tests a slash-separated path against the whole glob.</summary>
    internal bool IsMatch(ReadOnlySpan<char> path)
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
            if (index < segments.Length && FileSystemName.MatchesSimpleExpression(segments[index], segment, ignoreCase))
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

        return index == segments.Length;
    }
}
