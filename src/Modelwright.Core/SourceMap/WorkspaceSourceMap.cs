using System.Collections.Immutable;
using System.Reflection;

namespace Modelwright.Core;

/// <summary>A known location in a model document.</summary>
/// <param name="Path">The source document path.</param>
/// <param name="Range">The source range.</param>
/// <param name="SemanticPath">The position in the model document, if known.</param>
public readonly record struct SourceLocation(string Path, SourceRange Range, string? SemanticPath = null);

/// <summary>The locations of a property name and its value.</summary>
/// <param name="Key">The location of the property name.</param>
/// <param name="Value">The location of the property value, including a whole collection.</param>
public readonly record struct SourceMemberLocation(SourceLocation Key, SourceLocation Value);

/// <summary>Maps workspace elements to their originating source locations.</summary>
/// <remarks>
/// Ranges are zero-based, end-exclusive and measured in UTF-16 code units. An element without a location
/// (for example a programmatic model) has none: lookups return null, which is distinct from a range at zero.
/// </remarks>
public sealed class WorkspaceSourceMap
{
    internal static WorkspaceSourceMap Empty { get; } = new(null);

    private readonly IReadOnlyDictionary<object, SourceLocation>? elements;
    private readonly IReadOnlyDictionary<object, Dictionary<string, SourceMemberEntry>>? members;

    /// <summary>Adopts completed element locations keyed by reference identity, or null for an empty map.</summary>
    internal WorkspaceSourceMap(IReadOnlyDictionary<object, SourceLocation>? elements) => this.elements = elements;

    /// <summary>Adopts completed element, member and collection locations without copying their indexes.</summary>
    internal WorkspaceSourceMap(
        IReadOnlyDictionary<object, SourceLocation> elements,
        IReadOnlyDictionary<object, Dictionary<string, SourceMemberEntry>> members
    )
        : this(elements) => this.members = members;

    /// <summary>Gets the source location for this exact instance, if known.</summary>
    public SourceLocation? GetLocation(object element) => elements is not null && elements.TryGetValue(element, out var location) ? location : null;

    /// <summary>Gets the property name and value locations of a CLR property on this exact owner instance, if known.</summary>
    /// <param name="owner">The model object that declares the property.</param>
    /// <param name="member">The CLR property name.</param>
    public SourceMemberLocation? GetMemberLocation(object owner, string member) => Find(owner, member) is { } entry ? new(entry.Key, entry.Value) : null;

    /// <summary>Gets the location of a zero-based sequence item of a property, if known.</summary>
    public SourceLocation? GetItemLocation(object owner, string member, int index) => Find(owner, member)?.Items?.Get(index)?.Location;

    /// <summary>Gets the location of a dictionary value of a property by its key, if known.</summary>
    public SourceLocation? GetItemLocation(object owner, string member, object key) => Find(owner, member)?.Items?.Get(key)?.Location;

    /// <summary>Gets the location of the scalar that holds a reference occurrence's identifier, if known.</summary>
    public SourceLocation? GetOccurrenceLocation(ReferenceOccurrence occurrence)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        return GetReferenceLocation(occurrence.Owner, occurrence.Member, new(occurrence.ItemIndex, occurrence.ItemKey), occurrence.NestedItemPath);
    }

    /// <summary>Finds a scalar reference's source span directly or by following its collection positions.</summary>
    internal SourceLocation? GetReferenceLocation(object owner, PropertyInfo member, ReferenceItem item, ImmutableArray<ReferenceItem> nestedItemPath)
    {
        if (Find(owner, member.Name) is not { } entry)
            return null;
        if (nestedItemPath.IsDefaultOrEmpty)
            return item.Index is null && item.Key is null ? entry.Value : entry.Items?.Get(item)?.Location;

        // Nested paths include the outer item, so start at the member rather than consuming the first item separately.
        var current = new SourceItemEntry(entry.Value, entry.Items);
        foreach (var position in nestedItemPath)
        {
            if (current.Children?.Get(position) is not { } child)
                return null;
            current = child;
        }
        return current.Location;
    }

    /// <summary>Finds a member by CLR name on this exact owner instance.</summary>
    private SourceMemberEntry? Find(object owner, string member) =>
        members is not null && members.TryGetValue(owner, out var owned) && owned.TryGetValue(member, out var entry) ? entry : null;
}
