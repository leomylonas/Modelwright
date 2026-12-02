namespace Modelwright.Core;

/// <summary>Registers metamodel roots and builds workspace snapshots.</summary>
public sealed class WorkspaceBuilder
{
    private readonly HashSet<Type> rootTypes = [];
    private readonly List<Func<object>> programmaticFactories = [];
    private readonly ReferenceConfiguration references = new();

    /// <summary>Allows roots assignable to <typeparamref name="T"/>.</summary>
    public WorkspaceBuilder RegisterModel<T>() where T : class
    {
        rootTypes.Add(typeof(T));
        return this;
    }

    /// <summary>Registers a factory that supplies a fresh root and its contained models on each build.</summary>
    public WorkspaceBuilder AddProgrammaticModel<T>(Func<T> factory) where T : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        programmaticFactories.Add(factory);
        return this;
    }

    /// <summary>Overrides the identifier for this class and its derived classes. Returning null opts out of primary indexing.</summary>
    public WorkspaceBuilder SetIdentifier<T>(Func<T, string?> selector) where T : class
    {
        ArgumentNullException.ThrowIfNull(selector);
        references.SetIdentifier(selector);
        return this;
    }

    /// <summary>Overrides whether this class and its derived classes open a scope.</summary>
    public WorkspaceBuilder SetScope<T>(bool opensScope) where T : class
    {
        references.SetScope(typeof(T), opensScope);
        return this;
    }

    /// <summary>Overrides the reference policy of a serialisable property by its CLR name.</summary>
    public WorkspaceBuilder SetReferencePolicy<T>(string memberName, ReferencePolicy policy) where T : class
    {
        if (!Enum.IsDefined(policy))
            throw new ArgumentOutOfRangeException(nameof(policy));
        var member = MetamodelDescriptor.For(typeof(T)).Members.SingleOrDefault(member =>
            member.ReferenceTargetType is not null && StringComparer.Ordinal.Equals(member.Property.Name, memberName));
        if (member is null)
            throw new ArgumentException($"'{typeof(T)}' has no reference property named '{memberName}'.", nameof(memberName));
        references.SetPolicy(typeof(T), member.Property, policy);
        return this;
    }

    /// <summary>Changes the policy for members with no override or attribute. The default is Global.</summary>
    public WorkspaceBuilder SetDefaultReferencePolicy(ReferencePolicy policy)
    {
        if (!Enum.IsDefined(policy))
            throw new ArgumentOutOfRangeException(nameof(policy));
        references.SetDefaultPolicy(policy);
        return this;
    }

    /// <summary>Adds extra identifiers in the enclosing scope of each assignable object, without replacing its primary identifier.</summary>
    public WorkspaceBuilder AddIndexAliases<T>(Func<T, IEnumerable<string>> selector) where T : class
    {
        ArgumentNullException.ThrowIfNull(selector);
        references.Aliases.Add((typeof(T), element => selector((T)element)));
        return this;
    }

    /// <summary>
    /// Registers a deterministic strategy for Custom queries. Return indexed symbols, using the registry's scopes, symbols
    /// or built-in lookup policies; reference occurrences are not yet available during resolution.
    /// </summary>
    public WorkspaceBuilder SetCustomReferenceResolver(Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>> resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        references.SetCustomResolver(resolver);
        return this;
    }

    /// <summary>Creates a snapshot from fresh invocations of the registered factories.</summary>
    public WorkspaceSnapshot Build() => new(CreateProgrammaticModels(), references);

    internal WorkspaceSnapshot BuildDocuments(List<WorkspaceDocument> documents, List<Diagnostic> diagnostics) =>
        new(documents.Where(document => document.Root is not null).Select(document => document.Root!)
            .Concat(CreateProgrammaticModels()), references, documents, diagnostics);

    private IEnumerable<object> CreateProgrammaticModels()
    {
        foreach (var factory in programmaticFactories)
        {
            var root = factory() ?? throw new InvalidOperationException("A programmatic model factory returned null.");
            if (!rootTypes.Any(type => type.IsInstanceOfType(root)))
                throw new InvalidOperationException($"Programmatic model type '{root.GetType()}' has no registered root type.");

            yield return root;
        }
    }
}
