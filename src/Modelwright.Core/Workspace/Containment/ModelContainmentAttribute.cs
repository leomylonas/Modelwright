namespace Modelwright.Core;

/// <summary>Declares whether a property is actual containment: the owner holds the model elements it refers to.</summary>
/// <remarks>
/// By default every serialisable property that holds model objects (or a collection of them) is containment.
/// Use <c>[ModelContainment(false)]</c> for a domain relationship or value object that must not give its target a parent,
/// a place in the element order or a scope. Reference wrappers and scalar values can never be containment.
/// A workspace can override this with <see cref="WorkspaceBuilder.SetContainment{T}"/>.
/// </remarks>
/// <param name="isContainment">Whether the property is actual containment.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ModelContainmentAttribute(bool isContainment = true) : Attribute
{
    /// <summary>Whether the property is actual containment.</summary>
    public bool IsContainment { get; } = isContainment;
}
