namespace Modelwright.Core;

/// <summary>A workspace scope, compared by identity. A scope can be anonymous.</summary>
public sealed class ModelScope
{
    /// <summary>Creates an empty scope and keeps the root identity used to check workspace membership.</summary>
    internal ModelScope(ModelScope? parent, object? owner, string? name)
    {
        Parent = parent;
        Owner = owner;
        Name = name;
        Root = parent?.Root ?? this;
    }

    /// <summary>The enclosing scope, or null for the global scope.</summary>
    public ModelScope? Parent { get; }

    /// <summary>The element opening this scope, or null for the global scope.</summary>
    public object? Owner { get; }

    /// <summary>The identifier naming this scope in its parent, if any.</summary>
    public string? Name { get; }

    internal Dictionary<string, List<ModelSymbol>> Symbols { get; } = new(StringComparer.Ordinal);
    internal ModelScope Root { get; }
    internal Dictionary<string, List<ModelScope>> Children { get; } = new(StringComparer.Ordinal);
}
