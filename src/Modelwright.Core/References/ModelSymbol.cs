namespace Modelwright.Core;

/// <summary>An indexed symbol.</summary>
public sealed class ModelSymbol
{
    /// <summary>Captures an identifier in its indexing scope and its source range when available.</summary>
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
