using System.Reflection;

namespace Modelwright.Core;

/// <summary>A workspace scope, compared by identity. A scope can be anonymous.</summary>
public sealed class ModelScope
{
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

/// <summary>An indexed symbol.</summary>
public sealed class ModelSymbol
{
    internal ModelSymbol(string identifier, ModelScope scope, object target, SourceRange? range = null)
    {
        Identifier = identifier;
        Scope = scope;
        Target = target;
        Range = range;
    }

    /// <summary>The ordinal, case-sensitive identifier within its scope.</summary>
    public string Identifier { get; }
    /// <summary>The scope in which the symbol is indexed.</summary>
    public ModelScope Scope { get; }
    /// <summary>The indexed object's identity.</summary>
    public object Target { get; }
    /// <summary>The identifier's source range, when known.</summary>
    public SourceRange? Range { get; }
    /// <summary>The actual CLR type of the target.</summary>
    public Type TargetType => Target.GetType();
}

/// <summary>A lookup using the same visibility and assignability rules as reference resolution.</summary>
/// <param name="Identifier">The requested identifier or qualified name.</param>
/// <param name="TargetType">The expected CLR type.</param>
/// <param name="Policy">The effective policy.</param>
/// <param name="Scope">The innermost scope in effect at the reference site.</param>
public sealed record ReferenceQuery(string Identifier, Type TargetType, ReferencePolicy Policy, ModelScope Scope);

/// <summary>A reference position in a workspace, including positions that could not be resolved.</summary>
/// <param name="Query">The identifier, expected type, effective policy and scope.</param>
/// <param name="Owner">The element declaring the reference member.</param>
/// <param name="Member">The CLR property containing the wrapper or collection.</param>
/// <param name="ItemIndex">The zero-based position for a sequence item, otherwise null.</param>
/// <param name="Target">The resolved object, or null if unresolved.</param>
/// <param name="Range">The source range of the reference value, when known.</param>
/// <param name="ItemKey">The key for a dictionary value, otherwise null.</param>
public sealed record ReferenceOccurrence(ReferenceQuery Query, object Owner, PropertyInfo Member,
    int? ItemIndex, object? Target, SourceRange? Range = null, object? ItemKey = null);
