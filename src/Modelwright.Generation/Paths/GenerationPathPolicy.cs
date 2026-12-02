using System.Diagnostics.CodeAnalysis;
using Modelwright.Core;
using PathReasons = Modelwright.Generation.GenerationDiagnostics.PathReasons;

namespace Modelwright.Generation;

/// <summary>The engine role authorised to mutate a destination.</summary>
public enum GenerationDestinationKind
{
    /// <summary>A managed or create-only output, including moves and stale deletions.</summary>
    Output,

    /// <summary>A registered schema destination.</summary>
    Schema,

    /// <summary>The configured ownership manifest destination.</summary>
    Manifest,

    /// <summary>A previously managed schema destination that is no longer registered and is only being removed.</summary>
    RetiredSchema,
}

/// <summary>Root-relative configuration for generation paths.</summary>
/// <remarks>Globs are anchored at the root: <c>*</c> and <c>?</c> match within a segment;
/// a segment consisting of <c>**</c> matches zero or more segments.</remarks>
/// <param name="ManifestPath">The root-relative path reserved for the ownership manifest.</param>
public sealed record GenerationPathOptions(string ManifestPath)
{
    /// <summary>Registered model discovery patterns, including inputs that do not exist yet.</summary>
    public IReadOnlyList<string> ModelPatterns { get; init; } = [];

    /// <summary>Exact paths of discovered model documents.</summary>
    public IReadOnlyList<string> ModelDocuments { get; init; } = [];

    /// <summary>Generator metamodel, template or source directories to protect recursively.</summary>
    public IReadOnlyList<string> GeneratorSourceDirectories { get; init; } = [];

    /// <summary>Additional protected files, directories and globs.</summary>
    public IReadOnlyList<string> ProtectedPaths { get; init; } = [];

    /// <summary>Ordinary output locations; an empty list permits any otherwise safe destination.</summary>
    public IReadOnlyList<string> AllowedOutputs { get; init; } = [];

    /// <summary>Registered schema file destinations reserved to schema generation.</summary>
    public IReadOnlyList<string> SchemaPaths { get; init; } = [];
}

/// <summary>A destination with its portable manifest spelling and native absolute path.</summary>
public sealed class ValidatedGenerationPath
{
    /// <summary>Retains the supplied spelling for diagnostics alongside the normalized relative and absolute paths.</summary>
    internal ValidatedGenerationPath(string originalPath, string relativePath, string fullPath) =>
        (OriginalPath, RelativePath, FullPath) = (originalPath, relativePath, fullPath);

    internal string OriginalPath { get; }

    /// <summary>The root-relative path with forward slashes, for persistence.</summary>
    public string RelativePath { get; }

    /// <summary>The native absolute path, for filesystem access after revalidation.</summary>
    public string FullPath { get; }
}

/// <summary>Validates planned mutations and rechecks destinations immediately before application.</summary>
public sealed class GenerationPathPolicy
{
    private static readonly EnumerationOptions ExactName = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        MatchCasing = MatchCasing.CaseSensitive,
    };

    private readonly string _manifestPath;
    private readonly HashSet<string> _schemaPaths;
    private readonly List<GenerationPathPattern> _protectedPaths;
    private readonly List<GenerationPathPattern> _allowedOutputs;

    /// <summary>Stores the canonical root and the compiled selection rules for an invocation.</summary>
    private GenerationPathPolicy(
        string root,
        string manifestPath,
        HashSet<string> schemaPaths,
        List<GenerationPathPattern> protectedPaths,
        List<GenerationPathPattern> allowedOutputs
    ) => (Root, _manifestPath, _schemaPaths, _protectedPaths, _allowedOutputs) = (root, manifestPath, schemaPaths, protectedPaths, allowedOutputs);

    /// <summary>The canonical invocation root.</summary>
    public string Root { get; }

    /// <summary>Creates a policy using the invocation root returned by <see cref="GenerationRoot.Resolve"/>.</summary>
    public static bool TryCreate(
        string canonicalRoot,
        GenerationPathOptions options,
        [NotNullWhen(true)] out GenerationPathPolicy? policy,
        [NotNullWhen(false)] out Diagnostic? diagnostic
    )
    {
        policy = null;
        try
        {
            if (
                !Path.IsPathFullyQualified(canonicalRoot)
                || !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(canonicalRoot)), canonicalRoot, StringComparison.Ordinal)
            )
            {
                diagnostic = GenerationDiagnostics.InvalidPath(canonicalRoot, PathReasons.NonCanonicalRoot);
                return false;
            }

            if (CheckRoot(canonicalRoot) is { } rootViolation)
            {
                diagnostic = GenerationDiagnostics.InvalidPath(canonicalRoot, rootViolation);
                return false;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            diagnostic = GenerationDiagnostics.InvalidPath(canonicalRoot, PathReasons.CannotInspectRoot(exception));
            return false;
        }

        if (!TryNormalize(options.ManifestPath, allowWildcards: false, out var manifestPath))
        {
            diagnostic = GenerationDiagnostics.InvalidPath(options.ManifestPath, PathReasons.InvalidManifestPath);
            return false;
        }

        var schemas = new HashSet<string>(StringComparer.Ordinal);
        var reserved = new PathClaims();
        reserved.Add(manifestPath, options.ManifestPath);
        foreach (var schema in options.SchemaPaths)
        {
            if (!TryNormalize(schema, allowWildcards: false, out var schemaPath))
            {
                diagnostic = GenerationDiagnostics.InvalidPath(schema, PathReasons.InvalidSchemaPath);
                return false;
            }

            if (reserved.Add(schemaPath, schema) is { } collision)
            {
                diagnostic = GenerationDiagnostics.InvalidPath(schema, PathReasons.ReservedSchemaDestination(collision.Path));
                return false;
            }

            schemas.Add(schemaPath);
        }

        var protectedPaths = new List<GenerationPathPattern>();
        var allowedOutputs = new List<GenerationPathPattern>();
        if (
            !TryAddPatterns(protectedPaths, options.ModelPatterns, allowWildcards: true, allowRoot: false, out diagnostic)
            || !TryAddPatterns(protectedPaths, options.ModelDocuments, allowWildcards: false, allowRoot: false, out diagnostic)
            || !TryAddPatterns(protectedPaths, options.GeneratorSourceDirectories, allowWildcards: false, allowRoot: true, out diagnostic)
            || !TryAddPatterns(protectedPaths, options.ProtectedPaths, allowWildcards: true, allowRoot: true, out diagnostic)
            || !TryAddPatterns(allowedOutputs, options.AllowedOutputs, allowWildcards: true, allowRoot: true, out diagnostic)
        )
            return false;

        policy = new(canonicalRoot, manifestPath, schemas, protectedPaths, allowedOutputs);
        diagnostic = null;
        return true;
    }

    /// <summary>Checks a destination for creation, update or deletion, independent of ownership.</summary>
    /// <remarks>Destination names use Unicode NFC to avoid visually identical filesystem aliases.</remarks>
    public bool TryValidate(
        string? path,
        GenerationDestinationKind kind,
        [NotNullWhen(true)] out ValidatedGenerationPath? destination,
        [NotNullWhen(false)] out Diagnostic? diagnostic
    )
    {
        if (!TryDescribe(path, kind, out destination, out diagnostic))
            return false;
        if (Inspect(destination) is not { } error)
            return true;
        destination = null;
        diagnostic = error;
        return false;
    }

    /// <summary>Validates and describes a manifest entry's destination without inspecting it on disk.</summary>
    internal bool TryDescribeOwnershipPath(
        ManifestEntry entry,
        [NotNullWhen(true)] out ValidatedGenerationPath? destination,
        [NotNullWhen(false)] out Diagnostic? diagnostic
    ) => TryDescribe(entry.Path, OwnedKind(entry), out destination, out diagnostic);

    /// <summary>The role under which an owned manifest entry is mutated.</summary>
    internal GenerationDestinationKind OwnedKind(ManifestEntry entry) =>
        entry.Mode != ManifestMode.Schema ? GenerationDestinationKind.Output
        : _schemaPaths.Contains(entry.Path) ? GenerationDestinationKind.Schema
        : GenerationDestinationKind.RetiredSchema;

    /// <summary>Normalizes a destination and checks its configured role before building its absolute path.</summary>
    private bool TryDescribe(
        string? path,
        GenerationDestinationKind kind,
        [NotNullWhen(true)] out ValidatedGenerationPath? destination,
        [NotNullWhen(false)] out Diagnostic? diagnostic
    )
    {
        destination = null;
        if (!TryNormalize(path, allowWildcards: false, out var relativePath))
        {
            diagnostic = GenerationDiagnostics.InvalidPath(path, PathReasons.InvalidDestination);
            return false;
        }

        if (CheckSelection(relativePath, kind) is { } selectionViolation)
        {
            diagnostic = GenerationDiagnostics.InvalidPath(path, selectionViolation);
            return false;
        }

        var fullPath = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        destination = new(path, relativePath, fullPath);
        diagnostic = null;
        return true;
    }

    /// <summary>Checks that the root and destination still satisfy filesystem constraints.</summary>
    internal Diagnostic? Inspect(ValidatedGenerationPath destination)
    {
        try
        {
            return (CheckRoot(Root) ?? CheckDestination(destination.RelativePath)) is { } violation
                ? GenerationDiagnostics.InvalidPath(destination.OriginalPath, violation)
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return GenerationDiagnostics.InvalidPath(destination.OriginalPath, PathReasons.CannotInspectDestination(exception));
        }
    }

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
        private readonly Dictionary<string, (string Path, bool IsFile)> _claims = new(StringComparer.OrdinalIgnoreCase);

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

    /// <summary>Rejects root components that have become links or non-directories since root resolution.</summary>
    private static string? CheckRoot(string root)
    {
        var current = Path.GetPathRoot(root)!;
        var rest = root.AsSpan(current.Length);
        if (rest.IsEmpty)
            return null;

        foreach (var range in rest.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Join(current, rest[range]);
            var attributes = GenerationFileSystem.GetAttributesIfPresent(current);
            if (attributes is null)
                return null;
            if ((attributes.Value & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                return PathReasons.InvalidRootComponent(current);
        }

        return null;
    }

    /// <summary>Checks that existing destination components have the right spelling and filesystem type without following links.</summary>
    private string? CheckDestination(string relativePath)
    {
        var parent = Root;
        var remaining = relativePath.AsSpan();
        while (true)
        {
            var separator = remaining.IndexOf('/');
            var name = (separator < 0 ? remaining : remaining[..separator]).ToString();
            var current = Path.Combine(parent, name);
            var attributes = GenerationFileSystem.GetAttributesIfPresent(current);
            if (attributes is null)
                return null; // Descendants of a missing component cannot exist.
            if ((attributes.Value & FileAttributes.ReparsePoint) != 0)
                return PathReasons.LinkedDestinationComponent(name);
            // An attribute lookup may succeed for a case alias; enumeration also requires the exact name.
            if (!Directory.EnumerateFileSystemEntries(parent, name, ExactName).Any())
                return PathReasons.AliasedDestinationComponent(name);

            var isDirectory = (attributes.Value & FileAttributes.Directory) != 0;
            if (separator < 0)
                return isDirectory ? PathReasons.FileDestinationIsDirectory : null;
            if (!isDirectory)
                return PathReasons.InvalidDestinationParent(name);

            parent = current;
            remaining = remaining[(separator + 1)..];
        }
    }

    /// <summary>Validates a portable root-relative file path and converts its separators to forward slashes.</summary>
    internal static bool TryNormalizeFilePath(string path, [NotNullWhen(true)] out string? normalized) =>
        TryNormalize(path, allowWildcards: false, out normalized);

    /// <summary>Checks root-relative path syntax and portable segment names, allowing wildcard characters only for patterns.</summary>
    private static bool TryNormalize([NotNullWhen(true)] string? path, bool allowWildcards, [NotNullWhen(true)] out string? normalized)
    {
        normalized = null;
        if (path is null)
            return false;

        try
        {
            if (!path.IsNormalized())
                return false;
        }
        catch (ArgumentException)
        {
            return false;
        }

        // Apply the same segment checks on all platforms so an accepted path is portable.
        var portable = path.Replace('\\', '/');
        foreach (var segment in portable.AsSpan().Split('/'))
        {
            var name = portable.AsSpan()[segment];
            if (name.IsEmpty || name[0] == ' ' || name[^1] is '.' or ' ' || IsDeviceName(name))
                return false;

            foreach (var character in name)
            {
                if (char.IsControl(character) || character is ':' or '<' or '>' or '"' or '|' || (!allowWildcards && character is '*' or '?'))
                    return false;
            }
        }

        normalized = portable;
        return true;
    }

    /// <summary>Recognizes reserved DOS device names even when followed by an extension.</summary>
    private static bool IsDeviceName(ReadOnlySpan<char> name)
    {
        var dot = name.IndexOf('.');
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd(' ');
        if (
            stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("CONIN$", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
        )
            return true;

        // Windows also recognizes superscript digits in COM and LPT device names.
        return stem.Length == 4
            && (stem[..3].Equals("COM", StringComparison.OrdinalIgnoreCase) || stem[..3].Equals("LPT", StringComparison.OrdinalIgnoreCase))
            && (stem[3] is >= '0' and <= '9' or '¹' or '²' or '³');
    }
}
