namespace Modelwright.Core;

/// <summary>Checks a workspace once after containment and reference resolution.</summary>
public interface IWorkspaceValidator
{
    /// <summary>Reports semantic problems across the workspace, including potentially unresolved references.</summary>
    void Validate(ValidationContext context);
}
