namespace Modelwright.Core;

internal readonly record struct SourceItemEntry(
    SourceLocation Location,
    SourceCollectionItems? Children
);

internal sealed class SourceCollectionItems
{
    private readonly List<SourceItemEntry>? sequence;
    private readonly Dictionary<object, SourceItemEntry>? map;

    internal SourceCollectionItems(List<SourceItemEntry> sequence) => this.sequence = sequence;

    internal SourceCollectionItems(Dictionary<object, SourceItemEntry> map) => this.map = map;

    internal SourceItemEntry? Get(int index) =>
        sequence is not null && (uint)index < (uint)sequence.Count ? sequence[index] : null;

    internal SourceItemEntry? Get(object key) =>
        map is not null && map.TryGetValue(key, out var item) ? item : null;

    internal SourceItemEntry? Get(ReferenceItem item) =>
        item.Index is { } index ? Get(index)
        : item.Key is { } key ? Get(key)
        : null;
}

/// <summary>The captured locations of one property and the items of its collection value.</summary>
internal sealed record SourceMemberEntry(
    SourceLocation Key,
    SourceLocation Value,
    SourceCollectionItems? Items
);

/// <summary>Collects source locations from document loaders before the snapshot publishes them read-only.</summary>
internal sealed class WorkspaceSourceMapBuilder
{
    private readonly Dictionary<object, SourceLocation> elements = new(
        ReferenceEqualityComparer.Instance
    );
    private readonly Dictionary<object, Dictionary<string, SourceMemberEntry>> members = new(
        ReferenceEqualityComparer.Instance
    );

    internal void AddElement(object element, SourceLocation location) =>
        elements.TryAdd(element, location);

    internal void AddMember(
        object owner,
        string member,
        SourceLocation key,
        SourceLocation value,
        SourceCollectionItems? items
    )
    {
        if (!members.TryGetValue(owner, out var owned))
            members.Add(owner, owned = new(StringComparer.Ordinal));
        owned.TryAdd(member, new(key, value, items));
    }

    internal WorkspaceSourceMap Build() => new(elements, members);
}
