namespace Modelwright.Core;

/// <summary>Opens a scope for references and contained elements. The scope's name is the element's identifier, if any.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ModelScopeAttribute : Attribute;

/// <summary>How a reference searches for compatible symbols.</summary>
public enum ReferencePolicy
{
    /// <summary>Searches only the workspace's global scope.</summary>
    Global,
    /// <summary>Searches only the owner's innermost scope.</summary>
    Local,
    /// <summary>Searches outward from the owner's innermost scope, stopping at the first compatible match.</summary>
    Ancestors,
    /// <summary>Follows a dot-separated path of named scopes from the workspace's global scope.</summary>
    Qualified,
    /// <summary>Uses the workspace's configured consumer strategy.</summary>
    Custom
}

/// <summary>Specifies a resolution policy for a reference property or each item in a collection of references.</summary>
/// <param name="policy">The reference policy to use.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ReferenceScopeAttribute(ReferencePolicy policy) : Attribute
{
    /// <summary>The declared resolution policy.</summary>
    public ReferencePolicy Policy { get; } = policy;
}
