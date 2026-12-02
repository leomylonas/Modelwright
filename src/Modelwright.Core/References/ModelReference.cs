using System.Diagnostics.CodeAnalysis;

namespace Modelwright.Core;

/// <summary>A reference that names another model element by identifier without containing it.</summary>
/// <param name="identifier">The model identifier to resolve.</param>
public sealed class ModelReference<T>(string identifier) : IModelReference
    where T : class
{
    private T? target;

    /// <summary>The model identifier used for resolution.</summary>
    public string Identifier { get; } = identifier;

    /// <summary>Whether the reference has a target.</summary>
    public bool IsResolved => target is not null;

    /// <summary>The target, or an exception if the reference is unresolved.</summary>
    public T Value => target ?? throw new InvalidOperationException($"Model reference '{Identifier}' is unresolved.");

    /// <summary>Tries to get the resolved target without throwing.</summary>
    public bool TryGetValue([NotNullWhen(true)] out T? value)
    {
        value = target;
        return value is not null;
    }

    Type IModelReference.TargetType => typeof(T);

    /// <inheritdoc />
    void IModelReference.Bind(object? value) => target = (T?)value;
}

internal interface IModelReference
{
    string Identifier { get; }
    Type TargetType { get; }

    /// <summary>Assigns the registry's compatible target, or clears the binding when no unique target exists.</summary>
    void Bind(object? value);
}
