namespace Modelwright.Core;

/// <summary>A known location in a model document.</summary>
/// <param name="Path">The source document path.</param>
/// <param name="Range">The source range.</param>
/// <param name="SemanticPath">The position in the model document, if known.</param>
public readonly record struct SourceLocation(string Path, SourceRange Range, string? SemanticPath = null);

/// <summary>Maps workspace elements to their originating source locations.</summary>
public sealed class WorkspaceSourceMap
{
    internal static WorkspaceSourceMap Empty { get; } = new(null);

    private readonly IReadOnlyDictionary<object, SourceLocation>? elements;

    // Source capture supplies its completed, reference-identity map; it is not mutated after publication.
    internal WorkspaceSourceMap(IReadOnlyDictionary<object, SourceLocation>? elements) => this.elements = elements;

    /// <summary>Gets the source location for this exact instance, if known.</summary>
    public SourceLocation? GetLocation(object element) =>
        elements is not null && elements.TryGetValue(element, out var location) ? location : null;
}
