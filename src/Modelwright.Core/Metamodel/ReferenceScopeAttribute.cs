namespace Modelwright.Core;

/// <summary>Specifies a resolution policy for a reference property or each item in a collection of references.</summary>
/// <param name="policy">The reference policy to use.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ReferenceScopeAttribute(ReferencePolicy policy) : Attribute
{
    /// <summary>The declared resolution policy.</summary>
    public ReferencePolicy Policy { get; } = policy;
}
