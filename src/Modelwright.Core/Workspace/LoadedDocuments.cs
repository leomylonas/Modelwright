namespace Modelwright.Core;

/// <summary>What a document loader hands to the workspace: its documents, the diagnostics it found and where elements came from.</summary>
/// <param name="Documents">The documents in identity order, including ones that failed to load.</param>
/// <param name="Diagnostics">The loader's own diagnostics, added to the snapshot unchanged.</param>
/// <param name="SourceMap">Locations keyed by the loaded model instances.</param>
/// <param name="KeepIndexDiagnostic">
/// Decides which diagnostics from indexing and resolving the loaded models survive, or null to keep them all.
/// A loader uses it to drop diagnostics that the models it could not load might explain.
/// </param>
internal sealed record LoadedDocuments(
    List<WorkspaceDocument> Documents,
    List<Diagnostic> Diagnostics,
    WorkspaceSourceMap SourceMap,
    Func<Diagnostic, bool>? KeepIndexDiagnostic
);
