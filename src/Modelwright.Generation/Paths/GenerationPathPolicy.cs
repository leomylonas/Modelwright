using System.Diagnostics.CodeAnalysis;
using Modelwright.Core;
using PathReasons = Modelwright.Generation.GenerationDiagnostics.PathReasons;

namespace Modelwright.Generation;

/// <summary>Validates planned mutations and rechecks destinations immediately before application.</summary>
public sealed partial class GenerationPathPolicy
{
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

    /// <summary>Checks an emitted output destination for creation, update or deletion, independent of ownership.</summary>
    /// <remarks>Destination names use Unicode NFC to avoid visually identical filesystem aliases.</remarks>
    public bool TryValidateOutput(
        string? path,
        [NotNullWhen(true)] out ValidatedGenerationPath? destination,
        [NotNullWhen(false)] out Diagnostic? diagnostic
    ) => TryValidate(path, GenerationDestinationKind.Output, out destination, out diagnostic);

    /// <summary>Checks that a path is a registered schema destination and is safe to write.</summary>
    internal bool TryValidateSchema(
        string? path,
        [NotNullWhen(true)] out ValidatedGenerationPath? destination,
        [NotNullWhen(false)] out Diagnostic? diagnostic
    ) => TryValidate(path, GenerationDestinationKind.Schema, out destination, out diagnostic);

    /// <summary>Checks that a path is the configured ownership manifest destination and is safe to write.</summary>
    internal bool TryValidateManifest(
        string? path,
        [NotNullWhen(true)] out ValidatedGenerationPath? destination,
        [NotNullWhen(false)] out Diagnostic? diagnostic
    ) => TryValidate(path, GenerationDestinationKind.Manifest, out destination, out diagnostic);

    /// <summary>Checks a manifest entry's destination under the role its mode and registration give it.</summary>
    internal bool TryValidateOwned(
        ManifestEntry entry,
        [NotNullWhen(true)] out ValidatedGenerationPath? destination,
        [NotNullWhen(false)] out Diagnostic? diagnostic
    ) => TryValidate(entry.Path, OwnedKind(entry), out destination, out diagnostic);

    /// <summary>Describes a destination under a role and inspects it on disk.</summary>
    private bool TryValidate(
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
}
