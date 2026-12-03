namespace Modelwright.Core;

/// <summary>A read-only view of the workspace's containment structure and diagnostics.</summary>
public sealed class WorkspaceSnapshot
{
    private readonly Dictionary<object, ElementPlacement> placements = new(ReferenceEqualityComparer.Instance);

    /// <summary>Indexes containment in depth-first order, then resolves references against the completed model tree.</summary>
    internal WorkspaceSnapshot(IEnumerable<object> candidates, ReferenceConfiguration configuration, LoadedDocuments? loaded = null)
    {
        var roots = new List<object>();
        var elements = new List<object>();
        var diagnostics = new List<Diagnostic>();
        var pending = new Stack<(object Element, IEnumerator<object> Children)>();

        // Document loaders can supply locations keyed by the same instances used for containment.
        SourceMap = loaded?.SourceMap ?? WorkspaceSourceMap.Empty;
        Action<object, string> reportCollectionCycle = ReportCollectionCycle;

        // Reserve every root first so an earlier root cannot claim a later root as a child.
        foreach (var candidate in candidates)
            if (placements.TryAdd(candidate, new(null, candidate, Index: -1, End: 0)))
                roots.Add(candidate);

        foreach (var root in roots)
        {
            Enter(root, parent: null, root);
            try
            {
                while (pending.TryPeek(out var frame))
                {
                    if (frame.Children.MoveNext())
                    {
                        VisitChild(frame.Children.Current, frame.Element, root);
                        continue;
                    }

                    // Closing a frame fixes the exclusive end of its contiguous subtree in Elements.
                    var placement = placements[frame.Element];
                    placements[frame.Element] = placement with { End = elements.Count };
                    pending.Pop().Children.Dispose();
                }
            }
            finally
            {
                while (pending.TryPop(out var frame))
                    frame.Children.Dispose();
            }
        }

        Roots = roots.AsReadOnly();
        Elements = elements.AsReadOnly();
        Documents = loaded?.Documents.AsReadOnly() ?? (IReadOnlyList<WorkspaceDocument>)[];
        Registry = new ModelRegistry(this, configuration, diagnostics);
        if (loaded?.DocumentsIncomplete == true)
            diagnostics.RemoveAll(static diagnostic => diagnostic.Code is ModelDiagnostics.UnresolvedReferenceCode or ModelDiagnostics.WrongReferenceTypeCode);
        if (loaded is not null)
            diagnostics.AddRange(loaded.Diagnostics);
        Diagnostics = Diagnostic.Sorted(diagnostics);
        IsValid = !Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        void VisitChild(object element, object parent, object root)
        {
            if (!placements.TryGetValue(element, out var existing))
            {
                Enter(element, parent, root);
                return;
            }

            if (existing is { Index: >= 0, End: 0 })
            {
                diagnostics.Add(ModelDiagnostics.ContainmentCycle(parent.GetType(), element.GetType(), GetLocation()));
            }
            else if (!ReferenceEquals(parent, existing.Parent))
            {
                diagnostics.Add(ModelDiagnostics.MultipleContainers(element.GetType(), parent.GetType(), existing.Parent?.GetType(), GetLocation()));
            }

            // The offending element's location, otherwise its container's.
            SourceLocation? GetLocation() => SourceMap.GetLocation(element) ?? SourceMap.GetLocation(parent);
        }

        void Enter(object element, object? parent, object root)
        {
            placements[element] = new(parent, root, elements.Count, End: 0);
            elements.Add(element);
            pending.Push((element, MetamodelDescriptor.For(element.GetType()).GetChildren(element, configuration, reportCollectionCycle).GetEnumerator()));
        }

        void ReportCollectionCycle(object owner, string member) =>
            diagnostics.Add(
                ModelDiagnostics.ContainmentCollectionCycle(
                    owner.GetType(),
                    member,
                    SourceMap.GetMemberLocation(owner, member)?.Value ?? SourceMap.GetLocation(owner)
                )
            );
    }

    /// <summary>Root elements in registration order.</summary>
    public IReadOnlyList<object> Roots { get; }

    /// <summary>All elements, including roots, in depth-first preorder.</summary>
    public IReadOnlyList<object> Elements { get; }

    /// <summary>Discovered model documents, in ordinal identity order, including documents that failed to load.</summary>
    public IReadOnlyList<WorkspaceDocument> Documents { get; }

    /// <summary>The scopes, indexed symbols and reference occurrences in this snapshot.</summary>
    public ModelRegistry Registry { get; }

    /// <summary>Known source locations in this snapshot.</summary>
    public WorkspaceSourceMap SourceMap { get; }

    /// <summary>Workspace diagnostics in deterministic order.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; private set; }

    /// <summary>Whether the workspace has no error diagnostics.</summary>
    public bool IsValid { get; private set; }

    /// <summary>Merges semantic validation diagnostics with construction diagnostics without clearing existing errors.</summary>
    internal void IncludeValidationDiagnostics(List<Diagnostic> diagnostics)
    {
        Diagnostics = Diagnostic.Sorted(Diagnostics.Concat(diagnostics));
        IsValid = IsValid && !diagnostics.Exists(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>Returns the preorder offset of an element known to belong to the snapshot.</summary>
    internal int GetElementIndex(object element) => placements[element].Index;

    /// <summary>Gets root elements assignable to <typeparamref name="T"/>.</summary>
    public IEnumerable<T> GetRoots<T>() => Roots.OfType<T>();

    /// <summary>Gets all elements assignable to <typeparamref name="T"/>.</summary>
    public IEnumerable<T> GetAll<T>() => Elements.OfType<T>();

    /// <summary>Gets the immediate parent, or null for a root or unknown element.</summary>
    public object? GetParent(object element) => placements.TryGetValue(element, out var placement) ? placement.Parent : null;

    /// <summary>Gets the root of the element's containment tree, or null for an unknown element.</summary>
    public object? GetRoot(object element) => placements.TryGetValue(element, out var placement) ? placement.Root : null;

    /// <summary>Gets the immediate contained children, in containment order.</summary>
    public IEnumerable<object> GetChildren(object element)
    {
        if (!placements.TryGetValue(element, out var placement))
            yield break;

        // Jump past each child's descendants instead of visiting them to find the next sibling.
        for (var i = placement.Index + 1; i < placement.End; i = placements[Elements[i]].End)
            yield return Elements[i];
    }

    /// <summary>Gets the ancestors from immediate parent to root, excluding the element itself.</summary>
    public IEnumerable<object> GetAncestors(object element)
    {
        for (var ancestor = GetParent(element); ancestor is not null; ancestor = GetParent(ancestor))
            yield return ancestor;
    }

    /// <summary>Gets all contained descendants in depth-first preorder, excluding the element itself.</summary>
    public IEnumerable<object> GetDescendants(object element)
    {
        if (!placements.TryGetValue(element, out var placement))
            yield break;

        for (var i = placement.Index + 1; i < placement.End; i++)
            yield return Elements[i];
    }

    /// <summary>Gets the contained descendants assignable to <typeparamref name="T"/>.</summary>
    public IEnumerable<T> GetDescendants<T>(object element) => GetDescendants(element).OfType<T>();

    // A subtree is a contiguous interval in Elements. End stays zero while its placement is on the DFS stack.
    private readonly record struct ElementPlacement(object? Parent, object Root, int Index, int End);
}
