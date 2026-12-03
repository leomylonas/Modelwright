using Microsoft.Extensions.DependencyInjection;

namespace Modelwright.Core;

/// <summary>Registers metamodel roots and builds workspace snapshots.</summary>
/// <remarks>
/// For the Set methods, registering the same value again has no effect and registering a different value
/// throws <see cref="InvalidOperationException"/>. <see cref="SetIdentifier{T}"/> is the exception:
/// any repeat registration for the same class throws, even with the same selector.
/// </remarks>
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
    /// <exception cref="InvalidOperationException">An identifier selector has already been registered for this class.</exception>
    public WorkspaceBuilder SetIdentifier<T>(Func<T, string?> selector)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(selector);
        references.SetIdentifier(selector);
        return this;
    }

    /// <summary>Overrides whether this class and its derived classes open a scope.</summary>
    /// <exception cref="InvalidOperationException">A different scope override has already been registered for this class.</exception>
    public WorkspaceBuilder SetScope<T>(bool opensScope)
        where T : class
    {
        references.SetScope(typeof(T), opensScope);
        return this;
    }

    /// <summary>Overrides the reference policy of a serialisable property by its CLR name.</summary>
    /// <exception cref="InvalidOperationException">A different reference policy has already been registered for this property on this class.</exception>
    public WorkspaceBuilder SetReferencePolicy<T>(string memberName, ReferencePolicy policy)
        where T : class
    {
        if (!Enum.IsDefined(policy))
            throw new ArgumentOutOfRangeException(nameof(policy));
        references.SetPolicy(typeof(T), memberName, policy);
        return this;
    }

    /// <summary>Overrides whether a property is actual containment, taking precedence over <see cref="ModelContainmentAttribute"/>.</summary>
    /// <remarks>Only properties that hold model elements qualify; references and scalar values are never containment.</remarks>
    /// <exception cref="InvalidOperationException">A different containment override has already been registered for this property on this class.</exception>
    public WorkspaceBuilder SetContainment<T>(string memberName, bool isContainment)
        where T : class
    {
        references.SetContainment(typeof(T), memberName, isContainment);
        return this;
    }

    /// <summary>Changes the policy for members with no override or attribute. The default is Global.</summary>
    /// <exception cref="InvalidOperationException">A different default reference policy has already been registered for this workspace.</exception>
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
        return AddIndexStrategy<T>((element, _) => selector(element).Select(static alias => new ModelIndexEntry(alias)));
    }

    /// <summary>
    /// Adds a deterministic strategy that contributes additional index entries for each assignable element.
    /// The strategy receives the actual type's metamodel descriptor and the element's effective scopes.
    /// </summary>
    public WorkspaceBuilder AddIndexStrategy<T>(Func<T, ModelIndexContext, IEnumerable<ModelIndexEntry>> strategy)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(strategy);
        references.AddIndexStrategy(strategy);
        return this;
    }

    /// <summary>
    /// Registers a deterministic strategy for Custom queries. Return matching symbols from this workspace;
    /// the registry filters incompatible types and diagnoses wrong-type or ambiguous matches.
    /// Reference occurrences are not yet available during resolution.
    /// </summary>
    /// <exception cref="InvalidOperationException">A different custom resolver has already been registered for this workspace.</exception>
    public WorkspaceBuilder SetCustomReferenceResolver(Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>> resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        references.SetCustomResolver(resolver);
        return this;
    }

    /// <summary>Creates and validates a snapshot from fresh invocations of the registered factories.</summary>
    public WorkspaceSnapshot Build() => Build(CancellationToken.None);

    /// <summary>Creates and validates a snapshot from fresh invocations of the registered factories.</summary>
    public WorkspaceSnapshot Build(CancellationToken cancellationToken) => BuildSnapshot(CreateProgrammaticModels(cancellationToken), cancellationToken);

    /// <summary>Builds from a loader's documents and fresh programmatic roots, retaining the loader's diagnostics.</summary>
    internal WorkspaceSnapshot BuildDocuments(LoadedDocuments loaded, CancellationToken cancellationToken, IServiceProvider? services) =>
        BuildSnapshot(
            loaded
                .Documents.Where(document => document.Root is not null)
                .Select(document => document.Root!)
                .Concat(CreateProgrammaticModels(cancellationToken)),
            cancellationToken,
            loaded,
            services
        );

    /// <summary>Constructs the containment and reference indexes before running semantic validators.</summary>
    private WorkspaceSnapshot BuildSnapshot(
        IEnumerable<object> candidates,
        CancellationToken cancellationToken,
        LoadedDocuments? loaded = null,
        IServiceProvider? services = null
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var workspace = new WorkspaceSnapshot(candidates, references, loaded);
        validators.Run(workspace, Services, cancellationToken, services);
        cancellationToken.ThrowIfCancellationRequested();
        return workspace;
    }

    /// <summary>Invokes each factory in registration order, checking cancellation before handing control to it.</summary>
    private IEnumerable<object> CreateProgrammaticModels(CancellationToken cancellationToken)
    {
        foreach (var factory in programmaticFactories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = factory() ?? throw new InvalidOperationException("A programmatic model factory returned null.");
            yield return root;
        }
    }
}
