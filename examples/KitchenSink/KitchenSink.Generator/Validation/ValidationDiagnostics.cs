namespace KitchenSink.Generator.Validation;

/// <summary>The diagnostic codes and message templates reported by the example's validators.</summary>
internal static class ValidationDiagnostics
{
    /// <summary>A name does not follow its naming convention.</summary>
    internal const string InvalidName = "KSK001";

    /// <summary>Two names collide in the generated output.</summary>
    internal const string NameCollision = "KSK002";

    /// <summary>A model element is structurally invalid: a malformed or reused key, or an enumeration without values.</summary>
    internal const string InvalidStructure = "KSK003";

    /// <summary>An inverse relationship does not point back. The framework never emits this code.</summary>
    internal const string InverseNotReciprocal = "MOD006";

    private const string EntityNameTemplate = "Entity name '{0}' must use ASCII PascalCase.";

    internal static string EntityName(string name) => string.Format(EntityNameTemplate, name);

    private const string EntityKeyFormatTemplate = "Entity key '{0}' must be lower-case words joined by hyphens.";

    internal static string EntityKeyFormat(string key) => string.Format(EntityKeyFormatTemplate, key);

    private const string EntityKeyReusedTemplate =
        "Entity key '{0}' is used by more than one entity; keys identify web outputs across renames and must be unique.";

    internal static string EntityKeyReused(string key) => string.Format(EntityKeyReusedTemplate, key);

    private const string PropertyNameTemplate = "Property name '{0}' must use ASCII camelCase.";

    internal static string PropertyName(string name) => string.Format(PropertyNameTemplate, name);

    private const string RelationshipNameTemplate = "Relationship name '{0}' must use ASCII camelCase.";

    internal static string RelationshipName(string name) => string.Format(RelationshipNameTemplate, name);

    private const string MemberCollisionTemplate = "Member '{0}' generates the C# member name '{1}', which collides with another member or its type.";

    internal static string MemberCollision(string member, string generatedName) => string.Format(MemberCollisionTemplate, member, generatedName);

    private const string InverseNotPointingBackTemplate = "Relationship '{0}.{1}' names '{2}' as its inverse, but that relationship does not point back to it.";

    internal static string InverseNotPointingBack(string entity, string relationship, string inverse) =>
        string.Format(InverseNotPointingBackTemplate, entity, relationship, inverse);

    private const string EnumerationNameTemplate = "Enumeration name '{0}' must use ASCII PascalCase.";

    internal static string EnumerationName(string name) => string.Format(EnumerationNameTemplate, name);

    private const string EnumerationEmptyTemplate = "Enumeration '{0}' needs at least one value.";

    internal static string EnumerationEmpty(string name) => string.Format(EnumerationEmptyTemplate, name);

    private const string EnumerationValueNameTemplate = "Enumeration value '{0}' must use ASCII PascalCase.";

    internal static string EnumerationValueName(string name) => string.Format(EnumerationValueNameTemplate, name);

    private const string EnumerationValueDuplicateTemplate = "Enumeration value '{0}' is declared more than once.";

    internal static string EnumerationValueDuplicate(string name) => string.Format(EnumerationValueDuplicateTemplate, name);

    private const string NamespaceTemplate = "Namespace '{0}' must use dot-separated ASCII PascalCase names.";

    internal static string Namespace(string value) => string.Format(NamespaceTemplate, value);

    private const string ServiceNameTemplate = "Service name '{0}' must use ASCII PascalCase.";

    internal static string ServiceName(string name) => string.Format(ServiceNameTemplate, name);
}
