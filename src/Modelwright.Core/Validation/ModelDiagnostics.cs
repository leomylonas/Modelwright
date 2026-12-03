namespace Modelwright.Core;

internal static class ModelDiagnostics
{
    internal const string UnresolvedReferenceCode = "MOD001";
    internal const string WrongReferenceTypeCode = "MOD003";
    private const string InvalidContainmentCode = "MOD004";
    private const string AmbiguousReferenceCode = "MOD005";
    private const string ConsumerFailureCode = "MOD008";

    internal static Diagnostic ReferenceNotResolved(ReferenceQuery query, string member, SourceLocation? location, bool multiple, bool wrongType)
    {
        var (code, reason) =
            multiple ? (AmbiguousReferenceCode, "multiple compatible targets are visible")
            : wrongType ? (WrongReferenceTypeCode, "visible symbols have the wrong target type")
            : (UnresolvedReferenceCode, "no visible symbol has this identifier");
        return Error(code, $"Could not resolve reference '{query.Identifier}' on '{member}' to '{query.TargetType}': {reason}.", location, query.Identifier);
    }

    internal static Diagnostic DuplicateIdentifier(string identifier, string scope, SourceLocation? location) =>
        Error("MOD002", $"Duplicate identifier '{identifier}' in {scope}.", location, identifier);

    internal static Diagnostic ContainmentCycle(Type parent, Type ancestor, SourceLocation? location) =>
        Error(InvalidContainmentCode, $"Containment cycle detected: '{parent}' contains its ancestor '{ancestor}'.", location, location?.SemanticPath);

    internal static Diagnostic ContainmentCollectionCycle(Type owner, string member, SourceLocation? location) =>
        Error(
            InvalidContainmentCode,
            $"Containment cycle detected: '{owner}.{member}' contains a collection that leads back to itself.",
            location,
            location?.SemanticPath
        );

    internal static Diagnostic MultipleContainers(Type element, Type parent, Type? existingParent, SourceLocation? location)
    {
        var firstOwner = existingParent is null ? "a workspace root" : $"already contained by '{existingParent}'";
        return Error(InvalidContainmentCode, $"Element '{element}' cannot be contained by '{parent}': it is {firstOwner}.", location, location?.SemanticPath);
    }

    internal static Diagnostic SharedReferenceWrapper(ReferenceOccurrence occurrence, SourceLocation? location) =>
        Error(
            AmbiguousReferenceCode,
            $"Reference '{occurrence.Query.Identifier}' on '{occurrence.Member.Name}' shares a wrapper with an occurrence that resolves differently.",
            location,
            occurrence.Query.Identifier
        );

    internal static Diagnostic InvalidIdentifier(string? identifier, Type type, SourceLocation? location = null, string? member = null)
    {
        var site = member is null ? $"identifier selected for '{type}'" : $"identifier on '{type}.{member}'";
        return InvalidIdentifierAt(identifier, site, location);
    }

    internal static Diagnostic InvalidIndexAlias(string? identifier, Type type) => InvalidIdentifierAt(identifier, $"index alias for '{type}'", location: null);

    private static Diagnostic InvalidIdentifierAt(string? identifier, string site, SourceLocation? location) =>
        Error("MOD007", $"The {site} must be a nonempty string and cannot contain '.'.", location, identifier);

    internal static Diagnostic WorkspaceValidatorFailed(Type validator, Exception exception) =>
        Error(ConsumerFailureCode, $"Validator '{validator}' failed for the workspace: {ExceptionDetail(exception)}");

    internal static Diagnostic ElementValidatorFailed(Type validator, Type element, string name, Exception exception, SourceLocation? location) =>
        Error(ConsumerFailureCode, $"Validator '{validator}' failed for '{element}' element '{name}': {ExceptionDetail(exception)}", location, name);

    internal static Diagnostic ReferenceResolverFailed(Delegate resolver, ReferenceQuery query, string member, SourceLocation? location, Exception exception)
    {
        var method = resolver.Method;
        var identity = method.DeclaringType is { } type ? $"{type}.{method.Name}" : method.Name;
        return Error(
            ConsumerFailureCode,
            $"Custom reference resolver '{identity}' failed for reference '{query.Identifier}' on '{member}': {ExceptionDetail(exception)}",
            location,
            query.Identifier
        );
    }

    private static string ExceptionDetail(Exception exception) => $"{exception.GetType().Name}: {exception.Message}";

    private static Diagnostic Error(string code, string message, SourceLocation? location = null, string? identifier = null) =>
        new(code, DiagnosticSeverity.Error, message, location?.Range, location?.Path, identifier);
}
