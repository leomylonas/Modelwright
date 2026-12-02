namespace Modelwright.Core;

/// <summary>The immutable symbol and reference index for a workspace snapshot.</summary>
public sealed class ModelRegistry
{
    private readonly Dictionary<object, ModelScope> scopes = new(ReferenceEqualityComparer.Instance);
    private readonly ILookup<object, ReferenceOccurrence>? incoming;
    private readonly Dictionary<object, List<int>>? candidateReferences;
    private readonly Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>>? customResolver;

    /// <summary>Indexes workspace symbols before resolving every reference occurrence against the completed index.</summary>
    internal ModelRegistry(WorkspaceSnapshot workspace, ReferenceConfiguration configuration, List<Diagnostic> diagnostics)
    {
        customResolver = configuration.CustomResolver;
        var symbols = new List<ModelSymbol>();
        // Containment preorder guarantees a parent's effective scope exists before any child uses it.
        foreach (var element in workspace.Elements)
        {
            var type = element.GetType();
            var descriptor = MetamodelDescriptor.For(type);
            var enclosing = workspace.GetParent(element) is { } parent ? scopes[parent] : GlobalScope;
            var name = GetIdentifier(element, type, descriptor);

            // A named scope is indexed in its enclosing scope; only its contents use the new scope.
            var opensScope = configuration.OpensScope(type, descriptor);
            if (name is not null)
                Index(name, element, enclosing, opensScope, GetIdentifierLocation(element, type, descriptor));

            var scope = enclosing;
            if (opensScope)
            {
                scope = new ModelScope(enclosing, element, name);
                if (name is not null)
                    AddToBucket(enclosing.Children, name, scope);
            }
            scopes.Add(element, scope);

            foreach (var (targetType, select) in configuration.IndexStrategies)
                if (targetType.IsAssignableFrom(type))
                    foreach (var entry in select(element, new(descriptor, enclosing, scope)))
                    {
                        var indexScope = entry.Scope ?? enclosing;
                        if (!ReferenceEquals(indexScope.Root, GlobalScope))
                            throw new InvalidOperationException("A custom index strategy must use scopes from this workspace.");
                        if (IsSegment(entry.Identifier))
                            Index(entry.Identifier, element, indexScope);
                        else
                            diagnostics.Add(ModelDiagnostics.InvalidIndexAlias(entry.Identifier, type));
                    }
        }
        Symbols = symbols.AsReadOnly();

        // Keep candidate and resolved-reference indexes separate: ambiguity still leaves useful candidates.
        var references = new List<ReferenceOccurrence>();
        var candidatesByTarget = new Dictionary<object, List<int>>(ReferenceEqualityComparer.Instance);
        var wrappers = new Dictionary<IModelReference, (int First, List<int>? Repeated)>(ReferenceEqualityComparer.Instance);
        foreach (var element in workspace.Elements)
        foreach (var (reference, member, item, nestedItemPath) in MetamodelDescriptor.For(element.GetType()).GetReferences(element))
        {
            var query = new ReferenceQuery(reference.Identifier, reference.TargetType, configuration.GetPolicy(element.GetType(), member), scopes[element]);
            var match = Lookup(query);
            var target = match.Multiple is null ? match.First?.Target : null;
            if (!wrappers.TryAdd(reference, (references.Count, null)))
            {
                var (first, repeated) = wrappers[reference];
                if (repeated is null)
                    wrappers[reference] = (first, repeated = []);
                repeated.Add(references.Count);
            }
            var location = workspace.SourceMap.GetReferenceLocation(element, member.Property, item, nestedItemPath);
            references.Add(new(query, element, member.Property, item.Index, target, location?.Range, item.Key) { NestedItemPath = nestedItemPath });
            if (match.Multiple is { } candidates)
                foreach (var candidate in candidates)
                    AddCandidateReference(candidate.Target);
            else if (match.First is { } single)
                AddCandidateReference(single.Target);
            if (target is null)
                diagnostics.Add(ModelDiagnostics.ReferenceNotResolved(query, member.Property.Name, location, match.Multiple is not null, match.WrongType));

            // Keep offsets rather than copies so candidate lookups see occurrences after shared-wrapper invalidation.
            void AddCandidateReference(object candidateTarget)
            {
                if (!candidatesByTarget.TryGetValue(candidateTarget, out var offsets))
                    candidatesByTarget.Add(candidateTarget, offsets = []);
                offsets.Add(references.Count - 1);
            }
        }

        // A shared wrapper can hold only one target. Don't bind any site if their lookups disagree.
        foreach (var (wrapper, (first, repeated)) in wrappers)
        {
            var target = references[first].Target;
            if (repeated is not null && repeated.Exists(offset => !ReferenceEquals(references[offset].Target, target)))
            {
                Invalidate(first);
                foreach (var offset in repeated)
                    Invalidate(offset);
                target = null;
            }
            wrapper.Bind(target);
        }

        References = references.AsReadOnly();
        candidateReferences = candidatesByTarget;
        incoming = references.Where(reference => reference.Target is not null).ToLookup(reference => reference.Target!, ReferenceEqualityComparer.Instance);

        void Invalidate(int offset)
        {
            var occurrence = references[offset];
            // An unresolved occurrence already has a lookup diagnostic; report the conflict at the resolved sites.
            if (occurrence.Target is null)
                return;
            references[offset] = occurrence with { Target = null };
            var location = workspace.SourceMap.GetOccurrenceLocation(occurrence);
            diagnostics.Add(ModelDiagnostics.SharedReferenceWrapper(occurrence, location));
        }

        string? GetIdentifier(object element, Type type, MetamodelDescriptor descriptor)
        {
            if (configuration.GetIdentifier(type) is { } select)
            {
                var selected = select(element);
                if (selected is null || IsSegment(selected))
                    return selected;
                diagnostics.Add(ModelDiagnostics.InvalidIdentifier(selected, type));
                return null;
            }

            if (descriptor.IdentifierMembers.Length > 1)
                throw new InvalidOperationException($"'{type}' declares more than one model identifier.");
            if (descriptor.IdentifierMembers.Length == 0)
                return null;
            var property = descriptor.IdentifierMembers[0].Property;
            var identifier = property.GetValue(element) as string;
            if (IsSegment(identifier))
                return identifier;
            diagnostics.Add(
                ModelDiagnostics.InvalidIdentifier(identifier, type, workspace.SourceMap.GetMemberLocation(element, property.Name)?.Value, property.Name)
            );
            return null;
        }

        // A custom selector need not read any particular member, so it has no attributable property location.
        SourceLocation? GetIdentifierLocation(object element, Type type, MetamodelDescriptor descriptor) =>
            configuration.GetIdentifier(type) is null && descriptor.IdentifierMembers.Length == 1
                ? workspace.SourceMap.GetMemberLocation(element, descriptor.IdentifierMembers[0].Property.Name)?.Value
                : null;

        void Index(string identifier, object element, ModelScope scope, bool opensScope = false, SourceLocation? location = null)
        {
            var type = element.GetType();
            // Unrelated types can share an identifier; overlapping target types or sibling named scopes cannot.
            var duplicate = opensScope && scope.Children.ContainsKey(identifier);
            if (scope.Symbols.TryGetValue(identifier, out var bucket))
                foreach (var other in bucket)
                {
                    if (ReferenceEquals(other.Target, element))
                        return;
                    duplicate |= other.TargetType.IsAssignableFrom(type) || type.IsAssignableFrom(other.TargetType);
                }
            if (duplicate)
                diagnostics.Add(ModelDiagnostics.DuplicateIdentifier(identifier, DescribeScope(scope), location));
            var symbol = new ModelSymbol(identifier, scope, element, location?.Range);
            AddToBucket(scope.Symbols, identifier, symbol);
            symbols.Add(symbol);
        }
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

    /// <summary>Applies the query's scope policy and records both compatible candidates and wrong-type matches.</summary>
    private CandidateMatch Lookup(ReferenceQuery query)
    {
        var match = new CandidateMatch();
        var name = query.Identifier;
        switch (query.Policy)
        {
            case ReferencePolicy.Global:
                if (IsSegment(name))
                    Visit(GlobalScope, name);
                break;
            case ReferencePolicy.Local:
                if (IsSegment(name))
                    Visit(query.Scope, name);
                break;
            case ReferencePolicy.Ancestors:
                // A wrong-type name in a nearer scope does not hide a compatible target farther out.
                if (IsSegment(name))
                    for (ModelScope? scope = query.Scope; scope is not null && match.First is null; scope = scope.Parent)
                        Visit(scope, name);
                break;
            case ReferencePolicy.Qualified:
                if (IsSegment(name))
                    Visit(GlobalScope, name);
                else if (!string.IsNullOrWhiteSpace(name))
                {
                    var segments = name.Split('.');
                    if (segments.All(static segment => !string.IsNullOrWhiteSpace(segment)))
                        VisitQualified(GlobalScope, segments, 0);
                }
                break;
            case ReferencePolicy.Custom:
                if (customResolver is null)
                    throw new InvalidOperationException("Custom reference policy requires a workspace reference resolver.");
                foreach (var symbol in customResolver(this, query))
                {
                    if (!ReferenceEquals(symbol.Scope.Root, GlobalScope))
                        throw new InvalidOperationException("A custom reference resolver must return symbols from this workspace.");
                    if (!match.ContainsTarget(symbol.Target))
                        Consider(symbol);
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(query), query.Policy, "Unknown reference policy.");
        }
        return match;

        void Visit(ModelScope scope, string segment)
        {
            if (!scope.Symbols.TryGetValue(segment, out var bucket))
                return;
            foreach (var symbol in bucket)
                Consider(symbol);
        }

        void Consider(ModelSymbol symbol)
        {
            if (query.TargetType.IsAssignableFrom(symbol.TargetType))
                match.Add(symbol);
            else
                match.WrongType = true;
        }

        // A qualified path may cross multiple same-named scopes already reported as duplicates.
        void VisitQualified(ModelScope scope, string[] segments, int index)
        {
            var segment = segments[index];
            if (index == segments.Length - 1)
                Visit(scope, segment);
            else if (scope.Children.TryGetValue(segment, out var children))
                foreach (var child in children)
                    VisitQualified(child, segments, index + 1);
        }
    }

    private struct CandidateMatch
    {
        internal ModelSymbol? First { get; private set; }
        internal List<ModelSymbol>? Multiple { get; private set; }
        internal bool WrongType { get; set; }

        /// <summary>Records a compatible symbol, allocating a list only once the match is ambiguous.</summary>
        internal void Add(ModelSymbol symbol)
        {
            if (First is null)
                First = symbol;
            else
                (Multiple ??= [First]).Add(symbol);
        }

        /// <summary>Checks target identity so custom resolution can collapse aliases for the same object.</summary>
        internal readonly bool ContainsTarget(object target)
        {
            if (ReferenceEquals(First?.Target, target))
                return true;
            if (Multiple is not null)
                foreach (var symbol in Multiple)
                    if (ReferenceEquals(symbol.Target, target))
                        return true;
            return false;
        }
    }

    /// <summary>Tests whether a name can be used as one segment of a qualified identifier.</summary>
    private static bool IsSegment([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? name) => !string.IsNullOrWhiteSpace(name) && !name.Contains('.');

    /// <summary>Names a scope for diagnostics, distinguishing global, named and anonymous scopes.</summary>
    private static string DescribeScope(ModelScope scope) =>
        scope.Owner is null ? "global scope"
        : scope.Name is { } name ? $"scope '{name}'"
        : $"the anonymous scope of '{scope.Owner.GetType()}'";

    /// <summary>Appends a value without replacing other entries for the same name.</summary>
    private static void AddToBucket<T>(Dictionary<string, List<T>> index, string key, T value)
    {
        if (!index.TryGetValue(key, out var bucket))
            index.Add(key, bucket = []);
        bucket.Add(value);
    }
}
