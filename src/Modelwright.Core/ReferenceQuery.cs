namespace Modelwright.Core;

/// <summary>A lookup using the same visibility and assignability rules as reference resolution.</summary>
/// <param name="Identifier">The requested identifier or qualified name.</param>
/// <param name="TargetType">The expected CLR type.</param>
/// <param name="Policy">The effective policy.</param>
/// <param name="Scope">The innermost scope in effect at the reference site.</param>
public sealed record ReferenceQuery(
    string Identifier,
    Type TargetType,
    ReferencePolicy Policy,
    ModelScope Scope
);
