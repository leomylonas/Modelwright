using Microsoft.Extensions.DependencyInjection;

namespace Modelwright.Core;

/// <summary>Registers metamodel roots and builds workspace snapshots.</summary>
public sealed class WorkspaceBuilder
{
    private readonly List<Func<object>> programmaticFactories = [];
    private readonly ReferenceConfiguration references = new();
    private readonly WorkspaceValidators validators = new();

    /// <summary>Registers services for semantic validation.</summary>
    /// <remarks>Validation creates and disposes a service provider and scope on each build.</remarks>
    public IServiceCollection Services { get; } = new ServiceCollection();

    /// <summary>Runs a DI-resolved validator on every element assignable to <typeparamref name="T"/>.</summary>
    public WorkspaceBuilder AddValidator<T, TValidator>()
        where T : class
        where TValidator : class, IModelValidator<T>
    {
        validators.Add<T, TValidator>(Services);
        return this;
    }

    /// <summary>Runs a DI-resolved validator once per workspace build.</summary>
    public WorkspaceBuilder AddWorkspaceValidator<TValidator>()
        where TValidator : class, IWorkspaceValidator
    {
        validators.AddWorkspace<TValidator>(Services);
        return this;
    }

    /// <summary>Registers a factory that supplies a fresh root and its contained models on each build.</summary>
    public WorkspaceBuilder AddProgrammaticModel<T>(Func<T> factory)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        programmaticFactories.Add(factory);
        return this;
    }

    /// <summary>Overrides the identifier for this class and its derived classes. Returning null opts out of primary indexing.</summary>
    public WorkspaceBuilder SetIdentifier<T>(Func<T, string?> selector)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(selector);
        references.SetIdentifier(selector);
        return this;
    }

    /// <summary>Overrides whether this class and its derived classes open a scope.</summary>
    public WorkspaceBuilder SetScope<T>(bool opensScope)
        where T : class
    {
        references.SetScope(typeof(T), opensScope);
        return this;
    }

    /// <summary>Overrides the reference policy of a serialisable property by its CLR name.</summary>
    public WorkspaceBuilder SetReferencePolicy<T>(string memberName, ReferencePolicy policy)
        where T : class
    {
        if (!Enum.IsDefined(policy))
            throw new ArgumentOutOfRangeException(nameof(policy));
        var member = MetamodelDescriptor
            .For(typeof(T))
            .Members.SingleOrDefault(member =>
                member.ReferenceTargetType is not null
                && StringComparer.Ordinal.Equals(member.Property.Name, memberName)
            );
        if (member is null)
            throw new ArgumentException(
                $"'{typeof(T)}' has no reference property named '{memberName}'.",
                nameof(memberName)
            );
        references.SetPolicy(typeof(T), member.Property, policy);
        return this;
    }

    /// <summary>Overrides whether a property is actual containment, taking precedence over <see cref="ModelContainmentAttribute"/>.</summary>
    /// <remarks>Only properties that hold model elements qualify; references and scalar values are never containment.</remarks>
    public WorkspaceBuilder SetContainment<T>(string memberName, bool isContainment)
        where T : class
    {
        var member = MetamodelDescriptor
            .For(typeof(T))
            .Members.SingleOrDefault(member =>
                member.CanContain && StringComparer.Ordinal.Equals(member.Property.Name, memberName)
            );
        if (member is null)
            throw new ArgumentException(
                $"'{typeof(T)}' has no property named '{memberName}' that can hold model elements.",
                nameof(memberName)
            );
        references.SetContainment(typeof(T), member.Property, isContainment);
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
    public WorkspaceBuilder AddIndexAliases<T>(Func<T, IEnumerable<string>> selector)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(selector);
        return AddIndexStrategy<T>(
            (element, _) => selector(element).Select(static alias => new ModelIndexEntry(alias))
        );
    }

    /// <summary>
    /// Adds a deterministic strategy that contributes additional index entries for each assignable element.
    /// The strategy receives the actual type's metamodel descriptor and the element's effective scopes.
    /// </summary>
    public WorkspaceBuilder AddIndexStrategy<T>(
        Func<T, ModelIndexContext, IEnumerable<ModelIndexEntry>> strategy
    )
        where T : class
    {
        ArgumentNullException.ThrowIfNull(strategy);
        references.IndexStrategies.Add(
            (typeof(T), (element, context) => strategy((T)element, context))
        );
        return this;
    }

    /// <summary>
    /// Registers a deterministic strategy for Custom queries. Return matching symbols from this workspace;
    /// the registry filters incompatible types and diagnoses wrong-type or ambiguous matches.
    /// Reference occurrences are not yet available during resolution.
    /// </summary>
    public WorkspaceBuilder SetCustomReferenceResolver(
        Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>> resolver
    )
    {
        ArgumentNullException.ThrowIfNull(resolver);
        references.SetCustomResolver(resolver);
        return this;
    }

    /// <summary>Creates and validates a snapshot from fresh invocations of the registered factories.</summary>
    public WorkspaceSnapshot Build() => Build(CancellationToken.None);

    /// <summary>Creates and validates a snapshot from fresh invocations of the registered factories.</summary>
    public WorkspaceSnapshot Build(CancellationToken cancellationToken) =>
        BuildSnapshot(CreateProgrammaticModels(cancellationToken), cancellationToken);

    internal WorkspaceSnapshot BuildDocuments(
        List<WorkspaceDocument> documents,
        List<Diagnostic> diagnostics,
        WorkspaceSourceMap? sourceMap,
        CancellationToken cancellationToken,
        IServiceProvider? services
    ) =>
        BuildSnapshot(
            documents
                .Where(document => document.Root is not null)
                .Select(document => document.Root!)
                .Concat(CreateProgrammaticModels(cancellationToken)),
            cancellationToken,
            documents,
            diagnostics,
            sourceMap,
            services
        );

    private WorkspaceSnapshot BuildSnapshot(
        IEnumerable<object> candidates,
        CancellationToken cancellationToken,
        List<WorkspaceDocument>? documents = null,
        List<Diagnostic>? documentDiagnostics = null,
        WorkspaceSourceMap? sourceMap = null,
        IServiceProvider? services = null
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var workspace = new WorkspaceSnapshot(
            candidates,
            references,
            sourceMap,
            documents,
            documentDiagnostics
        );
        validators.Run(workspace, Services, cancellationToken, services);
        cancellationToken.ThrowIfCancellationRequested();
        return workspace;
    }

    private IEnumerable<object> CreateProgrammaticModels(CancellationToken cancellationToken)
    {
        foreach (var factory in programmaticFactories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = factory()
                ?? throw new InvalidOperationException(
                    "A programmatic model factory returned null."
                );
            yield return root;
        }
    }
}
