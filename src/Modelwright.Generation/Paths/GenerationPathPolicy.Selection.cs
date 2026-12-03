using System.Diagnostics.CodeAnalysis;
using Modelwright.Core;
using PathReasons = Modelwright.Generation.GenerationDiagnostics.PathReasons;

namespace Modelwright.Generation;

/// <summary>Validates planned mutations and rechecks destinations immediately before application.</summary>
public sealed partial class GenerationPathPolicy
{
    /// <summary>Checks a temporary sibling against protected and reserved paths without requiring an output allowlist match.</summary>
    internal Diagnostic? CheckTemporaryPath(string path) =>
        CheckSelection(path, GenerationDestinationKind.Output, temporary: true) is { } violation ? GenerationDiagnostics.InvalidPath(path, violation) : null;

    /// <summary>Returns the first policy violation for a normalized path and its intended write role.</summary>
    private string? CheckSelection(string path, GenerationDestinationKind kind, bool temporary = false)
    {
        foreach (var input in _protectedPaths)
        {
            if (input.Matches(path, protectAncestors: true))
                return PathReasons.ProtectedInput;
        }

        switch (kind)
        {
            case GenerationDestinationKind.Manifest:
                return path == _manifestPath ? null : PathReasons.NotManifestPath;
            case GenerationDestinationKind.Schema:
                return _schemaPaths.Contains(path) ? null : PathReasons.NotSchemaPath;
            case GenerationDestinationKind.RetiredSchema:
                if (_schemaPaths.Contains(path))
                    return PathReasons.RegisteredSchemaPath;
                return GenerationPathPattern.Overlaps(_manifestPath, path) ? PathReasons.ReservedManifestPath : null;
            case GenerationDestinationKind.Output:
                if (GenerationPathPattern.Overlaps(_manifestPath, path))
                    return PathReasons.ReservedManifestPath;
                foreach (var schema in _schemaPaths)
                {
                    if (GenerationPathPattern.Overlaps(schema, path))
                        return PathReasons.ReservedSchemaPath;
                }

                if (temporary || _allowedOutputs.Count == 0)
                    return null;
                foreach (var allowed in _allowedOutputs)
                {
                    if (allowed.Matches(path))
                        return null;
                }

                return PathReasons.OutsideAllowedOutputs;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown generation destination kind.");
        }
    }

    /// <summary>Parses configured paths or globs, expanding the root shorthand when allowed.</summary>
    private static bool TryAddPatterns(
        List<GenerationPathPattern> target,
        IReadOnlyList<string> paths,
        bool allowWildcards,
        bool allowRoot,
        [NotNullWhen(false)] out Diagnostic? diagnostic
    )
    {
        foreach (var path in paths)
        {
            if (allowRoot && path == ".")
            {
                target.Add(new("**"));
                continue;
            }

            if (!TryNormalize(path, allowWildcards, out var pattern))
            {
                diagnostic = GenerationDiagnostics.InvalidPath(path, PathReasons.InvalidConfiguredPattern);
                return false;
            }

            target.Add(new(pattern));
        }

        diagnostic = null;
        return true;
    }
}
