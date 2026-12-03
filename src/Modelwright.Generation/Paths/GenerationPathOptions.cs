namespace Modelwright.Generation;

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
