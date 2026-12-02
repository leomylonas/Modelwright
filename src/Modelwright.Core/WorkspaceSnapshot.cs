namespace Modelwright.Core;

/// <summary>A read-only view of the workspace's containment structure and diagnostics.</summary>
public sealed class WorkspaceSnapshot
{
    private readonly Dictionary<object, Node> nodes = new(ReferenceEqualityComparer.Instance);

    internal WorkspaceSnapshot(
        IEnumerable<object> candidates,
        ReferenceConfiguration configuration,
        WorkspaceSourceMap? sourceMap = null,
        List<WorkspaceDocument>? documents = null,
        List<Diagnostic>? documentDiagnostics = null
    )
    {
        var roots = new List<object>();
        var elements = new List<object>();
        var diagnostics = new List<Diagnostic>();
        var pending = new Stack<(object Element, IEnumerator<object> Children)>();

        // Document loaders can supply locations keyed by the same instances used for containment.
        SourceMap = sourceMap ?? WorkspaceSourceMap.Empty;

        foreach (var candidate in candidates)
            if (nodes.TryAdd(candidate, new(null, candidate, Index: -1, End: 0)))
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

                    var node = nodes[frame.Element];
                    nodes[frame.Element] = node with { End = elements.Count };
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
        Documents = documents?.AsReadOnly() ?? (IReadOnlyList<WorkspaceDocument>)[];
        Registry = new ModelRegistry(this, configuration, diagnostics);
        // Index and resolve what loaded, but missing/wrong-type targets may be in a failed document.
        if (documents?.Exists(static document => document.Root is null) == true)
            diagnostics.RemoveAll(diagnostic => diagnostic.Code is "MOD001" or "MOD003");
        if (documentDiagnostics is not null)
            diagnostics.AddRange(documentDiagnostics);
        Diagnostics = Diagnostic.Sorted(diagnostics);
        IsValid = !Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        void VisitChild(object element, object parent, object root)
        {
            if (!nodes.TryGetValue(element, out var existing))
            {
                Enter(element, parent, root);
                return;
            }

            if (existing is { Index: >= 0, End: 0 })
            {
                Report(
                    $"Containment cycle detected: '{parent.GetType()}' contains its ancestor '{element.GetType()}'."
                );
            }
            else if (!ReferenceEquals(parent, existing.Parent))
            {
                var firstOwner = existing.Parent is null
                    ? "a workspace root"
                    : $"already contained by '{existing.Parent.GetType()}'";
                Report(
                    $"Element '{element.GetType()}' cannot be contained by '{parent.GetType()}': it is {firstOwner}."
                );
            }

            // The offending element's location, otherwise its container's.
            void Report(string message)
            {
                var location = SourceMap.GetLocation(element) ?? SourceMap.GetLocation(parent);
                diagnostics.Add(
                    new(
                        "MOD004",
                        DiagnosticSeverity.Error,
                        message,
                        location?.Range,
                        location?.Path,
                        location?.SemanticPath
                    )
                );
            }
        }

        void Enter(object element, object? parent, object root)
        {
            nodes[element] = new(parent, root, elements.Count, End: 0);
            elements.Add(element);
            pending.Push(
                (
                    element,
                    MetamodelDescriptor
                        .For(element.GetType())
                        .GetChildren(element, configuration)
                        .GetEnumerator()
                )
            );
        }
    }

    /// <summary>Root models in registration order.</summary>
    public IReadOnlyList<object> Roots { get; }

    /// <summary>All models, including roots, in depth-first preorder.</summary>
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

    internal void IncludeValidationDiagnostics(List<Diagnostic> diagnostics)
    {
        Diagnostics = Diagnostic.Sorted(Diagnostics.Concat(diagnostics));
        IsValid =
            IsValid
            && !diagnostics.Exists(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    internal int GetElementIndex(object element) => nodes[element].Index;

    /// <summary>Gets root models assignable to <typeparamref name="T"/>.</summary>
    public IEnumerable<T> GetRoots<T>() => Roots.OfType<T>();

    /// <summary>Gets all models assignable to <typeparamref name="T"/>.</summary>
    public IEnumerable<T> GetAll<T>() => Elements.OfType<T>();

    /// <summary>Gets the immediate parent, or null for a root or unknown element.</summary>
    public object? GetParent(object element) =>
        nodes.TryGetValue(element, out var node) ? node.Parent : null;

    /// <summary>Gets the root of the element's containment tree, or null for an unknown element.</summary>
    public object? GetRoot(object element) =>
        nodes.TryGetValue(element, out var node) ? node.Root : null;

    /// <summary>Gets the immediate contained children, in containment order.</summary>
    public IEnumerable<object> GetChildren(object element)
    {
        if (!nodes.TryGetValue(element, out var node))
            yield break;

        for (var i = node.Index + 1; i < node.End; i = nodes[Elements[i]].End)
            yield return Elements[i];
    }

    /// <summary>Gets the ancestors from immediate parent to root, excluding the element itself.</summary>
    public IEnumerable<object> GetAncestors(object element)
    {
        for (
            var ancestor = GetParent(element);
            ancestor is not null;
            ancestor = GetParent(ancestor)
        )
            yield return ancestor;
    }

    /// <summary>Gets all contained descendants in depth-first preorder, excluding the element itself.</summary>
    public IEnumerable<object> GetDescendants(object element)
    {
        if (!nodes.TryGetValue(element, out var node))
            yield break;

        for (var i = node.Index + 1; i < node.End; i++)
            yield return Elements[i];
    }

    /// <summary>Gets the contained descendants assignable to <typeparamref name="T"/>.</summary>
    public IEnumerable<T> GetDescendants<T>(object element) => GetDescendants(element).OfType<T>();

    // A subtree is a contiguous interval in Elements. End stays zero while its node is on the DFS stack.
    private readonly record struct Node(object? Parent, object Root, int Index, int End);
}
