using System.ComponentModel;
using Modelwright.Core;

namespace KitchenSink.Generator.Metamodel;

/// <summary>The singleton application document: the namespace and the services to generate.</summary>
[Description("The application: output namespace and the services to generate.")]
public sealed class Application
{
    /// <summary>The application name.</summary>
    public required string Name { get; init; }

    /// <summary>The namespace of all generated C#.</summary>
    [Description("The namespace of all generated C#.")]
    public required string Namespace { get; init; }

    /// <summary>The services to generate, each over one entity that may live in another document.</summary>
    [Description("Services to generate.")]
    public IReadOnlyList<Service> Services { get; init; } = [];
}

/// <summary>A generated service over one entity.</summary>
public sealed class Service
{
    /// <summary>The PascalCase service name.</summary>
    [ModelIdentifier]
    public required string Name { get; init; }

    /// <summary>The entity the service manages.</summary>
    public required ModelReference<Entity> Entity { get; init; }

    /// <summary>Whether the service omits operations that change data.</summary>
    [DefaultValue(false)]
    public bool ReadOnly { get; init; }
}
