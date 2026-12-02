namespace Modelwright.Core;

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
    Custom,
}
