namespace Modelwright.Core;

/// <summary>Registers metamodel roots and builds workspace snapshots.</summary>
public sealed class WorkspaceBuilder
{
    private readonly HashSet<Type> rootTypes = [];
    private readonly List<Func<object>> programmaticFactories = [];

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

    /// <summary>Creates a snapshot from fresh invocations of the registered factories.</summary>
    public WorkspaceSnapshot Build() => new(CreateProgrammaticModels());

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
