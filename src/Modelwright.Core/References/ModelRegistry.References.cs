namespace Modelwright.Core;

public sealed partial class ModelRegistry
{
    /// <summary>Resolves every reference occurrence and binds shared wrappers, returning occurrences and per-target candidate offsets.</summary>
    private (List<ReferenceOccurrence> References, Dictionary<object, List<int>> CandidatesByTarget) ResolveReferences(
        WorkspaceSnapshot workspace,
        ReferenceConfiguration configuration,
        List<Diagnostic> diagnostics
    )
    {
        // Keep candidate and resolved-reference indexes separate: ambiguity still leaves useful candidates.
        var references = new List<ReferenceOccurrence>();
        var candidatesByTarget = new Dictionary<object, List<int>>(ReferenceEqualityComparer.Instance);
        var wrappers = new Dictionary<IModelReference, (int First, List<int>? Repeated)>(ReferenceEqualityComparer.Instance);
        foreach (var element in workspace.Elements)
        foreach (var (reference, member, item, nestedItemPath) in MetamodelDescriptor.For(element.GetType()).GetReferences(element))
        {
            var query = new ReferenceQuery(reference.Identifier, reference.TargetType, configuration.GetPolicy(element.GetType(), member), scopes[element]);
            var location = workspace.SourceMap.GetReferenceLocation(element, member.Property, item, nestedItemPath);
            CandidateMatch match;
            var resolverFailed = false;
            try
            {
                match = Lookup(query);
            }
            catch (Exception exception)
                when (query.Policy == ReferencePolicy.Custom && customResolver is { } resolver && exception is not OperationCanceledException)
            {
                diagnostics.Add(ModelDiagnostics.ReferenceResolverFailed(resolver, query, member.Property.Name, location, exception));
                match = default;
                resolverFailed = true;
            }
            var target = match.Multiple is null ? match.First?.Target : null;
            if (!wrappers.TryAdd(reference, (references.Count, null)))
            {
                var (first, repeated) = wrappers[reference];
                if (repeated is null)
                    wrappers[reference] = (first, repeated = []);
                repeated.Add(references.Count);
            }
            references.Add(new(query, element, member.Property, item, target, location?.Range) { NestedItemPath = nestedItemPath });
            if (match.Multiple is { } candidates)
                foreach (var candidate in candidates)
                    AddCandidateReference(candidate.Target);
            else if (match.First is { } single)
                AddCandidateReference(single.Target);
            if (target is null && !resolverFailed)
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
        return (references, candidatesByTarget);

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
    }
}
