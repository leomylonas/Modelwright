namespace Modelwright.Core;

/// <summary>Checks an element after workspace references are resolved.</summary>
/// <typeparam name="T">The type of element validated, including derived types.</typeparam>
public interface IModelValidator<in T>
    where T : class
{
    /// <summary>Reports semantic problems; references may be unresolved.</summary>
    void Validate(T element, ValidationContext context);
}
