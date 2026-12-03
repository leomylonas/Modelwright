using Modelwright.Core;
using PathReasons = Modelwright.Generation.GenerationDiagnostics.PathReasons;

namespace Modelwright.Generation;

/// <summary>Validates planned mutations and rechecks destinations immediately before application.</summary>
public sealed partial class GenerationPathPolicy
{
    /// <summary>Matches path spellings that cannot safely represent distinct destinations on every supported filesystem.</summary>
    internal static StringComparer PathAliasComparer { get; } = StringComparer.OrdinalIgnoreCase;

    /// <summary>Checks destinations from one invocation for duplicates, aliases and file/directory conflicts.</summary>
    /// <remarks>Case-only conflicts are rejected even on case-sensitive filesystems so the plan remains portable.</remarks>
    public static Diagnostic? ValidateDistinct(IEnumerable<ValidatedGenerationPath> destinations)
    {
        var claims = new PathClaims();
        foreach (var destination in destinations)
        {
            if (claims.Add(destination.RelativePath, destination.OriginalPath) is not { } collision)
                continue;

            return collision.ExactDuplicate
                ? GenerationDiagnostics.DuplicateDestination(destination.RelativePath)
                : GenerationDiagnostics.InvalidPath(destination.OriginalPath, PathReasons.AliasedDestination(collision.Path));
        }

        return null;
    }

    private sealed class PathClaims
    {
        private readonly Dictionary<string, (string Path, bool IsFile)> _claims = new(PathAliasComparer);

        /// <summary>Claims a file and its parent directories, returning the prior claim when their spellings or roles conflict.</summary>
        internal (string Path, bool ExactDuplicate)? Add(string normalized, string original)
        {
            var lookup = _claims.GetAlternateLookup<ReadOnlySpan<char>>();
            var prefix = normalized.AsSpan();
            var isFile = true;
            while (true)
            {
                if (lookup.TryGetValue(prefix, out var spelling, out var existing))
                {
                    if (!prefix.SequenceEqual(spelling) || isFile != existing.IsFile)
                        return (existing.Path, false);
                    // An identical directory can be shared; its ancestors were already checked by the prior claim.
                    return isFile ? (existing.Path, true) : null;
                }

                if (isFile)
                    _claims.Add(normalized, (original, true));
                else
                    lookup.TryAdd(prefix, (original, false));
                var parent = prefix.LastIndexOf('/');
                if (parent < 0)
                    return null;

                prefix = prefix[..parent];
                isFile = false;
            }
        }
    }
}
