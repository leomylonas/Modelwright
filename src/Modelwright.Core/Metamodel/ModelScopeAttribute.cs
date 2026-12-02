namespace Modelwright.Core;

/// <summary>Opens a scope for references and contained elements. The scope's name is the element's identifier, if any.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ModelScopeAttribute : Attribute;
