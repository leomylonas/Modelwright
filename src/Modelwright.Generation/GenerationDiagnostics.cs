using Modelwright.Core;

namespace Modelwright.Generation;

internal static class GenerationDiagnostics
{
    private const string DisabledRegionCode = "GEN002";
    private const string InvalidMarkerCode = "GEN003";
    private const string ReleasedRegionCode = "GEN005";
    private const string DestinationConflictCode = "GEN007";
    private const string UnownedDestinationCode = "GEN008";

    internal const string RenderingReturnedNull = "Rendering returned null instead of text.";
    internal const string FormattingReturnedNull = "Formatting returned null instead of text.";
    internal const string FormattingChangedMarkers = "Formatting changed protected-region boundaries, IDs, states, or ordering.";
    internal const string FormattingCancelled = "Formatting was canceled.";

    internal static string FormatterCandidateMissing(string executable) => $"Executable '{executable}' did not leave the staged candidate file.";

    internal static string FormatterTimedOut(string executable, TimeSpan timeout) => $"Executable '{executable}' timed out after {timeout}.";

    internal static string FormatterExitedWithError(string executable, int exitCode, string stdout, string stderr) =>
        $"Executable '{executable}' exited with code {exitCode}.\n{stdout}\n{stderr}".TrimEnd();

    internal static Diagnostic OwnedStructureChanged(ManifestEntry entry) =>
        new("GEN001", DiagnosticSeverity.Error, "The owned file differs from its generated structure.", Path: entry.Path, Transformation: entry.Transformation);

    internal static Diagnostic DisabledRegionChanged(string id, ManifestEntry entry) =>
        new(
            DisabledRegionCode,
            DiagnosticSeverity.Error,
            $"Disabled region '{id}' differs from its generated default.",
            Path: entry.Path,
            Identifier: id,
            Transformation: entry.Transformation
        );

    internal static Diagnostic DisabledRegionReset(string id, ManifestEntry entry) =>
        new(
            DisabledRegionCode,
            DiagnosticSeverity.Warning,
            $"Modified disabled region '{id}' was reset to its generated default.",
            Path: entry.Path,
            Identifier: id,
            Transformation: entry.Transformation
        );

    internal static Diagnostic MalformedMarker(string? path, SourceRange range) => MarkerError("Malformed protected-region marker.", path, range);

    internal static Diagnostic NestedRegion(string? path, SourceRange range, string id, string parent) =>
        MarkerError($"Protected region '{id}' cannot be nested inside '{parent}'.", path, range, id);

    internal static Diagnostic MissingOpeningMarker(string? path, SourceRange range, string id) =>
        MarkerError($"Closing marker for protected region '{id}' has no opening marker.", path, range, id);

    internal static Diagnostic MismatchedClosingId(string? path, SourceRange range, string id, string openingId) =>
        MarkerError($"Closing marker ID '{id}' does not match opening ID '{openingId}'.", path, range, id);

    internal static Diagnostic MismatchedMarkerStyle(
        string? path,
        SourceRange range,
        string id,
        ProtectedRegionStyle closingStyle,
        ProtectedRegionStyle openingStyle
    ) => MarkerError($"Closing marker for protected region '{id}' uses {closingStyle} style instead of {openingStyle} style.", path, range, id);

    internal static Diagnostic MissingClosingMarker(string? path, SourceRange range, string id) =>
        MarkerError($"Protected region '{id}' has no closing marker.", path, range, id);

    internal static Diagnostic MarkersInOverwriteOutput(string path, string id, string transformation) =>
        new(
            InvalidMarkerCode,
            DiagnosticSeverity.Error,
            "Overwrite outputs cannot contain protected-region markers.",
            Path: path,
            Identifier: id,
            Transformation: transformation
        );

    private static Diagnostic MarkerError(string message, string? path, SourceRange range, string? id = null) =>
        new(InvalidMarkerCode, DiagnosticSeverity.Error, message, range, path, id);

    internal static Diagnostic DuplicateRegion(string? path, SourceRange range, string id) =>
        new("GEN004", DiagnosticSeverity.Error, $"Duplicate protected-region ID '{id}'.", range, path, id);

    internal static Diagnostic RegionUnmanaged(string path, string id, string transformation) =>
        new(
            ReleasedRegionCode,
            DiagnosticSeverity.Warning,
            $"Enabled region '{id}' will no longer be managed; its contents will be preserved.",
            Path: path,
            Identifier: id,
            Transformation: transformation
        );

    internal static Diagnostic RegionRemoved(string path, string id, string transformation) =>
        new(ReleasedRegionCode, DiagnosticSeverity.Warning, $"Enabled region '{id}' was removed.", Path: path, Identifier: id, Transformation: transformation);

    internal static Diagnostic OwnedFileMissing(ManifestEntry entry) =>
        new("GEN006", DiagnosticSeverity.Error, "The owned file is missing.", Path: entry.Path, Transformation: entry.Transformation);

    internal static Diagnostic DuplicateDestination(string path) => DestinationConflict(path, "The destination was emitted more than once.");

    internal static Diagnostic DuplicateSchemaDestination(string path) => DestinationConflict(path, "The schema destination was registered more than once.");

    internal static Diagnostic SchemaOwnedByOutput(string path) => DestinationConflict(path, "The schema destination is owned by a generated output.");

    internal static Diagnostic OutputOwnedBySchema(string path, string? id, string transformation) =>
        DestinationConflict(path, "The destination is owned as a derived schema.", id, transformation);

    internal static Diagnostic OutputAliasesOwnedPath(string path, string aliasedPath, string? id, string transformation) =>
        DestinationConflict(path, $"The destination aliases prior owned path '{aliasedPath}'.", id, transformation);

    internal static Diagnostic MoveIntoOwnedPath(string path, string previousPath, string? id, string transformation) =>
        DestinationConflict(path, $"Cannot move '{previousPath}' into a path owned by another output.", id, transformation);

    internal static Diagnostic DestinationHasDifferentId(string path, string oldId, string id, string transformation) =>
        DestinationConflict(path, $"The destination belongs to a different stable output ID '{oldId}'.", id, transformation);

    private static Diagnostic DestinationConflict(string path, string message, string? id = null, string? transformation = null) =>
        new(DestinationConflictCode, DiagnosticSeverity.Error, message, Path: path, Identifier: id, Transformation: transformation);

    internal static Diagnostic UnownedDestination(string path, string transformation) =>
        new(
            UnownedDestinationCode,
            DiagnosticSeverity.Error,
            "The destination exists and is not owned by the manifest.",
            Path: path,
            Transformation: transformation
        );

    internal static Diagnostic UnownedSchemaDestination(string path) =>
        new(
            UnownedDestinationCode,
            DiagnosticSeverity.Error,
            "The schema destination exists, is not owned by the manifest and differs from the schema.",
            Path: path
        );

    /// <summary>Describes how a file differs from a fresh plan, or returns null when the file is already fresh.</summary>
    internal static Diagnostic? OutOfDateFile(PlannedFile file)
    {
        var message = file.Change switch
        {
            GenerationChangeKind.Create => file.Kind == GenerationDestinationKind.Manifest
                ? "The ownership manifest is missing."
                : "The expected file is missing.",
            GenerationChangeKind.Update => file.Kind == GenerationDestinationKind.Manifest
                ? "The ownership manifest is out of date."
                : "The file is out of date.",
            GenerationChangeKind.Move => $"The file has moved from '{file.PreviousPath}' and is out of date.",
            GenerationChangeKind.Delete => "The file would be deleted.",
            _ => null,
        };
        return message is null ? null : new("GEN009", DiagnosticSeverity.Error, message, Path: file.Path.RelativePath);
    }

    internal static Diagnostic StaleEnabledRegions(ManifestEntry entry, string[] enabled) =>
        new(
            "GEN010",
            DiagnosticSeverity.Warning,
            $"Stale file will be deleted with {enabled.Length} enabled {(enabled.Length == 1 ? "region" : "regions")}: {string.Join(", ", enabled)}.",
            Path: entry.Path,
            Transformation: entry.Transformation
        );

    internal static Diagnostic InvalidPath(string? path, string reason) => new("GEN011", DiagnosticSeverity.Error, reason, Path: path);

    internal static class PathReasons
    {
        internal const string NonCanonicalRoot = "The invocation root must be a canonical absolute path.";
        internal const string InvalidManifestPath = "The manifest path must be a valid root-relative file path.";
        internal const string InvalidSchemaPath = "A schema path must be a valid root-relative file path.";
        internal const string InvalidSelectedPath = "The selected file must be a valid root-relative file path.";
        internal const string InvalidDestination = "Generation destinations must be valid root-relative file paths without traversal or ambiguous segments.";
        internal const string ProtectedInput = "The destination conflicts with a protected input.";
        internal const string NotManifestPath = "The destination is not the configured manifest path.";
        internal const string NotSchemaPath = "The destination is not a registered schema path.";
        internal const string RegisteredSchemaPath = "The destination is a registered schema path.";
        internal const string ReservedManifestPath = "The destination conflicts with the reserved manifest path.";
        internal const string ReservedSchemaPath = "The destination conflicts with a reserved schema path.";
        internal const string OutsideAllowedOutputs = "The destination is outside the configured output paths.";
        internal const string InvalidConfiguredPattern = "Configured paths and patterns must be valid, root-relative locations.";
        internal const string FileDestinationIsDirectory = "A generation file destination cannot be a directory.";

        internal static string CannotInspectRoot(Exception exception) => $"Cannot inspect the invocation root: {exception.Message}";

        internal static string ReservedSchemaDestination(string path) => $"The schema destination conflicts with reserved destination '{path}'.";

        internal static string CannotInspectDestination(Exception exception) => $"Cannot inspect the generation destination: {exception.Message}";

        internal static string AliasedDestination(string path) => $"The destination aliases or conflicts with '{path}'.";

        internal static string InvalidRootComponent(string path) => $"Generation root component '{path}' is no longer a directory or is a link/reparse point.";

        internal static string LinkedDestinationComponent(string name) => $"Destination component '{name}' is a symbolic link or reparse point.";

        internal static string AliasedDestinationComponent(string name) => $"Destination component '{name}' aliases a differently spelled filesystem entry.";

        internal static string InvalidDestinationParent(string name) => $"Destination parent component '{name}' is not a directory.";
    }

    internal static Diagnostic InvalidOwnershipManifest(ValidatedGenerationPath path, string message) =>
        new("GEN012", DiagnosticSeverity.Error, $"Invalid ownership manifest: {message}", Path: path.RelativePath);

    internal static class ManifestReasons
    {
        internal const string ManifestIsNotObject = "The manifest must be a JSON object.";
        internal const string EntriesAreNotArray = "The manifest entries must be an array.";
        internal const string InvalidEntryMode = "Invalid manifest entry mode.";

        internal static string NonCanonicalOwnedPath(string path) => $"Owned path '{path}' is not canonical.";

        internal static string InconsistentOwnership(Diagnostic collision) => $"Inconsistent ownership at '{collision.Path}': {collision.Message}";

        internal static string InvalidOwnedPath(string path, Diagnostic error) => $"Invalid owned path '{path}': {error.Message}";

        internal static string UnsupportedVersion(int version, int expected) => $"Unsupported manifest version {version}; expected {expected}.";

        internal static string InvalidEntry(string? path) => $"Invalid manifest entry for '{path}'.";

        internal static string MismatchedRegionBaselines(string path) => $"Region baselines do not match the owned structure of '{path}'.";
    }

    internal static Diagnostic IoError(string? path, Exception exception) =>
        new("GEN013", DiagnosticSeverity.Error, $"Generation filesystem operation failed: {exception.Message}", Path: path);

    internal static Diagnostic RenderError(string transformation, string? template, string? path, Exception exception) =>
        new(
            "GEN014",
            DiagnosticSeverity.Error,
            $"Transformation '{transformation}'{(template is null ? "" : $" (template '{template}')")} failed: {exception.Message}",
            Path: path,
            Transformation: transformation
        );

    internal static Diagnostic FileChangedAfterPlanning(string path) =>
        new("GEN015", DiagnosticSeverity.Error, "The file changed after planning; generate a new plan.", Path: path);

    internal static string DuplicateStableOutputIdMessage(string stableId) => $"Duplicate stable output ID '{stableId}'.";

    internal static Diagnostic DuplicateStableOutputId(string stableId, string path, string? transformation = null) =>
        new("GEN016", DiagnosticSeverity.Error, DuplicateStableOutputIdMessage(stableId), Path: path, Identifier: stableId, Transformation: transformation);

    internal static Diagnostic FormatterFailed(FormatterStage stage, string formatter, string path, string transformation, string message) =>
        new("GEN017", DiagnosticSeverity.Error, $"{stage} formatter '{formatter}' failed: {message}", Path: path, Transformation: transformation);
}
