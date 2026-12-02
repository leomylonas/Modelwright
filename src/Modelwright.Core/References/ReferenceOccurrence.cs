using System.Collections.Immutable;
using System.Reflection;

namespace Modelwright.Core;

/// <summary>A sequence index or dictionary key along a reference's collection path.</summary>
/// <param name="Index">The zero-based index for a sequence item, otherwise null.</param>
/// <param name="Key">The key for a dictionary value, otherwise null.</param>
public readonly record struct ReferenceItem(int? Index, object? Key);

/// <summary>A reference position in a workspace, including positions that could not be resolved.</summary>
/// <param name="Query">The identifier, expected type, effective policy and scope.</param>
/// <param name="Owner">The element declaring the reference member.</param>
/// <param name="Member">The CLR property containing the wrapper or collection.</param>
/// <param name="ItemIndex">The zero-based position in the outer sequence, otherwise null.</param>
/// <param name="Target">The resolved object, or null if unresolved.</param>
/// <param name="Range">The source range of the reference value, when known.</param>
/// <param name="ItemKey">The key in the outer dictionary, otherwise null.</param>
public sealed record ReferenceOccurrence(
    ReferenceQuery Query,
    object Owner,
    PropertyInfo Member,
    int? ItemIndex,
    object? Target,
    SourceRange? Range = null,
    object? ItemKey = null
)
{
    /// <summary>For a nested collection, all item positions from the outer collection to the wrapper; otherwise empty.</summary>
    public ImmutableArray<ReferenceItem> NestedItemPath { get; init; } = [];
}
