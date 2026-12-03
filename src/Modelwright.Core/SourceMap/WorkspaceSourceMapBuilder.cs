namespace Modelwright.Core;

internal readonly record struct SourceItemEntry(SourceLocation Location, SourceCollectionItems? Children);

internal sealed class SourceCollectionItems
{
    private readonly List<SourceItemEntry?>? sequence;
    private readonly Dictionary<object, SourceItemEntry>? map;

    /// <summary>Stores item locations in model traversal order, leaving items without a source range unmapped.</summary>
    internal SourceCollectionItems(List<SourceItemEntry?> sequence) => this.sequence = sequence;

    /// <summary>Stores value locations by deserialized dictionary key rather than by source spelling.</summary>
    internal SourceCollectionItems(Dictionary<object, SourceItemEntry> map) => this.map = map;

    /// <summary>Finds an in-range sequence position, or returns null for a map or an invalid index.</summary>
    internal SourceItemEntry? Get(int index) => sequence is not null && (uint)index < (uint)sequence.Count ? sequence[index] : null;

    /// <summary>Finds a dictionary value location, or returns null if the collection has no matching key.</summary>
    internal SourceItemEntry? Get(object key) => map is not null && map.TryGetValue(key, out var item) ? item : null;

    /// <summary>Dispatches a reference position by its index or key; a scalar position has no item entry.</summary>
    internal SourceItemEntry? Get(ReferenceItem item) =>
        item.Index is { } index ? Get(index)
        : item.Key is { } key ? Get(key)
        : null;
}

/// <summary>The captured locations of one property and the items of its collection value.</summary>
internal sealed record SourceMemberEntry(SourceLocation Key, SourceLocation Value, SourceCollectionItems? Items);

/// <summary>Collects source locations from document loaders before the snapshot publishes them read-only.</summary>
internal sealed class WorkspaceSourceMapBuilder
{
    private readonly Dictionary<object, SourceLocation> elements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Dictionary<string, SourceMemberEntry>> members = new(ReferenceEqualityComparer.Instance);

    /// <summary>Records the first known location of a model instance.</summary>
    internal void AddElement(object element, SourceLocation location) => elements.TryAdd(element, location);

    /// <summary>Records a CLR property's key and value source ranges and optional collection locations.</summary>
    internal void AddMember(object owner, string member, SourceLocation key, SourceLocation value, SourceCollectionItems? items)
    {
        if (!members.TryGetValue(owner, out var owned))
            members.Add(owner, owned = new(StringComparer.Ordinal));
        owned.TryAdd(member, new(key, value, items));
    }

    /// <summary>Publishes the completed indexes; this builder must not mutate them afterwards.</summary>
    internal WorkspaceSourceMap Build() => new(elements, members);
}
