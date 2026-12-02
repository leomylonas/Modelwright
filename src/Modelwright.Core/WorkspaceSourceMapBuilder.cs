namespace Modelwright.Core;

/// <summary>The captured locations of one property and the items of its collection value.</summary>
internal sealed class SourceMemberEntry(SourceLocation key, SourceLocation value)
{
    internal SourceLocation Key { get; } = key;
    internal SourceLocation Value { get; } = value;
    internal List<SourceLocation>? Sequence { get; set; }
    internal Dictionary<object, SourceLocation>? Map { get; set; }
}

/// <summary>Collects source locations from document loaders before the snapshot publishes them read-only.</summary>
internal sealed class WorkspaceSourceMapBuilder
{
    private readonly Dictionary<object, SourceLocation> elements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Dictionary<string, SourceMemberEntry>> members = new(ReferenceEqualityComparer.Instance);

    internal void AddElement(object element, SourceLocation location) => elements.TryAdd(element, location);

    internal void AddMember(object owner, string member, SourceLocation key, SourceLocation value)
    {
        if (!members.TryGetValue(owner, out var owned))
            members.Add(owner, owned = new(StringComparer.Ordinal));
        owned.TryAdd(member, new(key, value));
    }

    /// <summary>Appends the next sequence item of a member added with <see cref="AddMember"/>.</summary>
    internal void AddSequenceItem(object owner, string member, SourceLocation location) =>
        (members[owner][member].Sequence ??= []).Add(location);

    internal void AddMapItem(object owner, string member, object key, SourceLocation location) =>
        (members[owner][member].Map ??= [])[key] = location;

    internal WorkspaceSourceMap Build() => new(elements, members);
}
