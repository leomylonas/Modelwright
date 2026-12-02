namespace Modelwright.Core;

/// <summary>The immutable symbol and reference index for a workspace snapshot.</summary>
public sealed class ModelRegistry
{
    private readonly Dictionary<object, ModelScope> scopes = new(
        ReferenceEqualityComparer.Instance
    );
    private readonly ILookup<object, ReferenceOccurrence>? incoming;
    private readonly Dictionary<object, List<int>>? candidateReferences;
    private readonly Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>>? customResolver;

    internal ModelRegistry(
        WorkspaceSnapshot workspace,
        ReferenceConfiguration configuration,
        List<Diagnostic> diagnostics
    )
    {
        customResolver = configuration.CustomResolver;
        var symbols = new List<ModelSymbol>();
        foreach (var element in workspace.Elements)
        {
            var type = element.GetType();
            var descriptor = MetamodelDescriptor.For(type);
            var enclosing = workspace.GetParent(element) is { } parent
                ? scopes[parent]
                : GlobalScope;
            var name = GetIdentifier(element, type, descriptor);

            var opensScope = configuration.OpensScope(type, descriptor);
            if (name is not null)
                Index(
                    name,
                    element,
                    enclosing,
                    opensScope,
                    GetIdentifierLocation(element, type, descriptor)
                );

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
                            throw new InvalidOperationException(
                                "A custom index strategy must use scopes from this workspace."
                            );
                        if (IsSegment(entry.Identifier))
                            Index(entry.Identifier, element, indexScope);
                        else
                            ReportInvalidIdentifier(entry.Identifier, $"index alias for '{type}'");
                    }
        }
        Symbols = symbols.AsReadOnly();

        var references = new List<ReferenceOccurrence>();
        var candidatesByTarget = new Dictionary<object, List<int>>(
            ReferenceEqualityComparer.Instance
        );
        var wrappers = new Dictionary<IModelReference, (int First, List<int>? Repeated)>(
            ReferenceEqualityComparer.Instance
        );
        foreach (var element in workspace.Elements)
        foreach (
            var (reference, member, item, nestedItemPath) in MetamodelDescriptor
                .For(element.GetType())
                .GetReferences(element)
        )
        {
            var query = new ReferenceQuery(
                reference.Identifier,
                reference.TargetType,
                configuration.GetPolicy(element.GetType(), member),
                scopes[element]
            );
            var match = Lookup(query);
            var target = match.Multiple is null ? match.First?.Target : null;
            if (!wrappers.TryAdd(reference, (references.Count, null)))
            {
                var (first, repeated) = wrappers[reference];
                if (repeated is null)
                    wrappers[reference] = (first, repeated = []);
                repeated.Add(references.Count);
            }
            var location = workspace.SourceMap.GetReferenceLocation(
                element,
                member.Property,
                item,
                nestedItemPath
            );
            references.Add(
                new(query, element, member.Property, item.Index, target, location?.Range, item.Key)
                {
                    NestedItemPath = nestedItemPath,
                }
            );
            if (match.Multiple is { } candidates)
                foreach (var candidate in candidates)
                    AddCandidateReference(candidate.Target);
            else if (match.First is { } single)
                AddCandidateReference(single.Target);
            if (target is null)
            {
                var (code, reason) =
                    match.Multiple is not null
                        ? ("MOD005", "multiple compatible targets are visible")
                    : match.WrongType ? ("MOD003", "visible symbols have the wrong target type")
                    : ("MOD001", "no visible symbol has this identifier");
                diagnostics.Add(
                    new(
                        code,
                        DiagnosticSeverity.Error,
                        $"Could not resolve reference '{query.Identifier}' on '{member.Property.Name}' to '{query.TargetType}': {reason}.",
                        location?.Range,
                        location?.Path,
                        query.Identifier
                    )
                );
            }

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
            if (
                repeated is not null
                && repeated.Exists(offset => !ReferenceEquals(references[offset].Target, target))
            )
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
        incoming = references
            .Where(reference => reference.Target is not null)
            .ToLookup(reference => reference.Target!, ReferenceEqualityComparer.Instance);

        void Invalidate(int offset)
        {
            var occurrence = references[offset];
            if (occurrence.Target is null)
                return;
            references[offset] = occurrence with { Target = null };
            var location = workspace.SourceMap.GetOccurrenceLocation(occurrence);
            diagnostics.Add(
                new(
                    "MOD005",
                    DiagnosticSeverity.Error,
                    $"Reference '{occurrence.Query.Identifier}' on '{occurrence.Member.Name}' shares a wrapper with an occurrence that resolves differently.",
                    location?.Range,
                    location?.Path,
                    occurrence.Query.Identifier
                )
            );
        }

        string? GetIdentifier(object element, Type type, MetamodelDescriptor descriptor)
        {
            if (configuration.GetIdentifier(type) is { } select)
            {
                var selected = select(element);
                if (selected is null || IsSegment(selected))
                    return selected;
                ReportInvalidIdentifier(selected, $"identifier selected for '{type}'");
                return null;
            }

            if (descriptor.IdentifierMembers.Length > 1)
                throw new InvalidOperationException(
                    $"'{type}' declares more than one model identifier."
                );
            if (descriptor.IdentifierMembers.Length == 0)
                return null;
            var property = descriptor.IdentifierMembers[0].Property;
            var identifier = property.GetValue(element) as string;
            if (IsSegment(identifier))
                return identifier;
            ReportInvalidIdentifier(
                identifier,
                $"identifier on '{type}.{property.Name}'",
                workspace.SourceMap.GetMemberLocation(element, property.Name)?.Value
            );
            return null;
        }

        SourceLocation? GetIdentifierLocation(
            object element,
            Type type,
            MetamodelDescriptor descriptor
        ) =>
            configuration.GetIdentifier(type) is null && descriptor.IdentifierMembers.Length == 1
                ? workspace
                    .SourceMap.GetMemberLocation(
                        element,
                        descriptor.IdentifierMembers[0].Property.Name
                    )
                    ?.Value
                : null;

        void Index(
            string identifier,
            object element,
            ModelScope scope,
            bool opensScope = false,
            SourceLocation? location = null
        )
        {
            var type = element.GetType();
            var duplicate = opensScope && scope.Children.ContainsKey(identifier);
            if (scope.Symbols.TryGetValue(identifier, out var bucket))
                foreach (var other in bucket)
                {
                    if (ReferenceEquals(other.Target, element))
                        return;
                    duplicate |=
                        other.TargetType.IsAssignableFrom(type)
                        || type.IsAssignableFrom(other.TargetType);
                }
            if (duplicate)
                diagnostics.Add(
                    new(
                        "MOD002",
                        DiagnosticSeverity.Error,
                        $"Duplicate identifier '{identifier}' in {DescribeScope(scope)}.",
                        location?.Range,
                        location?.Path,
                        identifier
                    )
                );
            var symbol = new ModelSymbol(identifier, scope, element, location?.Range);
            AddToBucket(scope.Symbols, identifier, symbol);
            symbols.Add(symbol);
        }

        void ReportInvalidIdentifier(
            string? identifier,
            string site,
            SourceLocation? location = null
        ) =>
            diagnostics.Add(
                new(
                    "MOD007",
                    DiagnosticSeverity.Error,
                    $"The {site} must be a nonempty string and cannot contain '.'.",
                    location?.Range,
                    location?.Path,
                    identifier
                )
            );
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
            throw new ArgumentException(
                "The query scope belongs to another workspace.",
                nameof(query)
            );
        var match = Lookup(query);
        return match.Multiple is not null ? match.Multiple
            : match.First is { } symbol ? [symbol]
            : [];
    }

    /// <summary>Finds all resolved references to this exact target object.</summary>
    public IEnumerable<ReferenceOccurrence> GetIncomingReferences(object target) =>
        incoming?[target] ?? [];

    /// <summary>
    /// Finds occurrences in workspace traversal order for which this exact object was a compatible candidate,
    /// including unresolved occurrences.
    /// </summary>
    public IEnumerable<ReferenceOccurrence> GetCandidateReferences(object target)
    {
        if (
            candidateReferences is not null
            && candidateReferences.TryGetValue(target, out var offsets)
        )
            foreach (var offset in offsets)
                yield return References[offset];
    }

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
                if (IsSegment(name))
                    for (
                        ModelScope? scope = query.Scope;
                        scope is not null && match.First is null;
                        scope = scope.Parent
                    )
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
                    throw new InvalidOperationException(
                        "Custom reference policy requires a workspace reference resolver."
                    );
                foreach (var symbol in customResolver(this, query))
                {
                    if (!ReferenceEquals(symbol.Scope.Root, GlobalScope))
                        throw new InvalidOperationException(
                            "A custom reference resolver must return symbols from this workspace."
                        );
                    if (!match.ContainsTarget(symbol.Target))
                        Consider(symbol);
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(query),
                    query.Policy,
                    "Unknown reference policy."
                );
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

        internal void Add(ModelSymbol symbol)
        {
            if (First is null)
                First = symbol;
            else
                (Multiple ??= [First]).Add(symbol);
        }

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

    private static bool IsSegment(
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? name
    ) => !string.IsNullOrWhiteSpace(name) && !name.Contains('.');

    private static string DescribeScope(ModelScope scope) =>
        scope.Owner is null ? "global scope"
        : scope.Name is { } name ? $"scope '{name}'"
        : $"the anonymous scope of '{scope.Owner.GetType()}'";

    private static void AddToBucket<T>(Dictionary<string, List<T>> index, string key, T value)
    {
        if (!index.TryGetValue(key, out var bucket))
            index.Add(key, bucket = []);
        bucket.Add(value);
    }
}
