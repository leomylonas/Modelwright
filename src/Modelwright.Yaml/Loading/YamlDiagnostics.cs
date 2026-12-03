using Modelwright.Core;

namespace Modelwright.Yaml;

internal static class YamlDiagnostics
{
    private const string RegistrationConflictCode = "YAML003";
    private const string DocumentIoFailureCode = "YAML005";

    internal const string DirectivesNotSupported = "YAML directives are not supported.";
    internal const string RootCannotBeNull = "The document root cannot be null.";
    internal const string RootMustBeMapping = "The document root must be a mapping.";
    internal const string AliasesNotSupported = "YAML aliases are not supported.";
    internal const string InvalidMappingKey = "Mapping keys must be strings; YAML merge keys are not supported.";
    internal const string NonNullValueRequired = "A non-null value is required.";
    internal const string InvalidEnumValue = "An enum value must use a valid string name with its exact casing.";
    internal const string InvalidReferenceIdentifier = "A model reference must be a nonempty string identifier.";
    internal const string InvalidNode = "Expected a YAML mapping, sequence or scalar.";
    internal const string AnchorsNotSupported = "YAML anchors are not supported.";
    internal const string TagsNotSupported = "Explicit YAML tags are not supported.";

    internal static string RootTypeMustBeMapping(Type type) => $"Root type '{type}' cannot be loaded from a YAML mapping; use a model object or dictionary.";

    internal static string NestingLimitExceeded(int limit) => $"YAML nesting exceeds the limit of {limit} levels.";

    internal static string DuplicateMappingKey(string key) => $"Duplicate mapping key '{key}'.";

    internal static Diagnostic InvalidYaml(string path, string message, SourceRange range) => Error("YAML001", message, path, range);

    internal static Diagnostic InvalidModelData(string path, string message, SourceRange range, string? member) =>
        Error("YAML002", message, path, range, member);

    internal static Diagnostic RepeatedIdentity(string path) =>
        Error(RegistrationConflictCode, "The document provider returned this identity more than once.", path);

    internal static Diagnostic NoRegistration(string path, Type? rootType) =>
        Error(
            RegistrationConflictCode,
            rootType is null ? "No model registration matches this document." : $"No model registration for '{rootType}' matches this document.",
            path
        );

    internal static Diagnostic AmbiguousRegistration(string path, ModelDocumentRegistration[] matches) =>
        Error(
            RegistrationConflictCode,
            $"Multiple model registrations match this document: {string.Join(", ", matches.Select(match => $"{match.RootType} ({match.Pattern})").Order(StringComparer.Ordinal))}.",
            path
        );

    internal static Diagnostic RepeatedRegistration(Type rootType) =>
        Error(RegistrationConflictCode, $"Root type '{rootType}' has multiple model registrations.");

    internal static string SharedSchemaDestinationMessage(string[] types) => $"Multiple root types share a schema destination: {string.Join(", ", types)}.";

    internal static Diagnostic SharedSchemaDestination(string path, string message) => Error(RegistrationConflictCode, message, path);

    internal static Diagnostic SingletonCardinality(ModelDocumentRegistration registration, int count) =>
        Error("YAML004", $"Singleton registration for '{registration.RootType}' requires exactly one document, but found {count}.", registration.Pattern);

    internal static Diagnostic DocumentReadFailed(string path, Exception exception) =>
        Error(DocumentIoFailureCode, $"Could not read model document: {exception.Message}", path);

    internal static Diagnostic DocumentDiscoveryFailed(string path, Exception exception) =>
        Error(DocumentIoFailureCode, $"Could not discover model documents: {exception.Message}", path);

    private static Diagnostic Error(string code, string message, string? path = null, SourceRange? range = null, string? identifier = null) =>
        new(code, DiagnosticSeverity.Error, message, range, path, identifier);
}
