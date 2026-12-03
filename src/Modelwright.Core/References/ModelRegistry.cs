namespace Modelwright.Core;

/// <summary>The immutable symbol and reference index for a workspace snapshot.</summary>
public sealed partial class ModelRegistry
{
    private readonly Dictionary<object, ModelScope> scopes = new(ReferenceEqualityComparer.Instance);
    private readonly ILookup<object, ReferenceOccurrence>? incoming;
    private readonly Dictionary<object, List<int>>? candidateReferences;
    private readonly Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>>? customResolver;

    /// <summary>Indexes workspace symbols before resolving every reference occurrence against the completed index.</summary>
    internal ModelRegistry(WorkspaceSnapshot workspace, ReferenceConfiguration configuration, List<Diagnostic> diagnostics)
    {
        customResolver = configuration.CustomResolver;
        Symbols = IndexSymbols(workspace, configuration, diagnostics).AsReadOnly();

        var (references, candidatesByTarget) = ResolveReferences(workspace, configuration, diagnostics);
        References = references.AsReadOnly();
        candidateReferences = candidatesByTarget;
        incoming = references.Where(reference => reference.Target is not null).ToLookup(reference => reference.Target!, ReferenceEqualityComparer.Instance);
    }

    /// <summary>The workspace's outermost scope. Documents do not open scopes.</summary>
    public ModelScope GlobalScope { get; } = new(null, null, null);

    /// <summary>Indexed symbols in workspace traversal order.</summary>
    public IReadOnlyList<ModelSymbol> Symbols { get; }

    /// <summary>All reference occurrences, including unresolved ones.</summary>
    public IReadOnlyList<ReferenceOccurrence> References { get; } = [];

    /// <summary>The innermost scope at an element, or null for a non-workspace element.</summary>
    public ModelScope? GetScope(object element) => scopes.GetValueOrDefault(element);

    /// <summary>Finds all compatible candidates at the position and identifier specified by the query.</summary>
    public IReadOnlyList<ModelSymbol> GetCandidates(ReferenceQuery query)
    {
        if (!ReferenceEquals(query.Scope.Root, GlobalScope))
            throw new ArgumentException("The query scope belongs to another workspace.", nameof(query));
        var match = Lookup(query);
        return match.Multiple is not null ? match.Multiple
            : match.First is { } symbol ? [symbol]
            : [];
    }

    /// <summary>Finds all resolved references to this exact target object.</summary>
    public IEnumerable<ReferenceOccurrence> GetIncomingReferences(object target) => incoming?[target] ?? [];

    /// <summary>
    /// Finds occurrences in workspace traversal order for which this exact object was a compatible candidate,
    /// including unresolved occurrences.
    /// </summary>
    public IEnumerable<ReferenceOccurrence> GetCandidateReferences(object target)
    {
        if (candidateReferences is not null && candidateReferences.TryGetValue(target, out var offsets))
            foreach (var offset in offsets)
                yield return References[offset];
    }
}
