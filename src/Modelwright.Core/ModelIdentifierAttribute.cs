namespace Modelwright.Core;

/// <summary>Marks a string property as the identifier used to index a model element.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ModelIdentifierAttribute : Attribute;
