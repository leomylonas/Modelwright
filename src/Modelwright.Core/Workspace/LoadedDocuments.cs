namespace Modelwright.Core;

/// <summary>What a document loader hands to the workspace: its documents, the diagnostics it found and where elements came from.</summary>
/// <param name="Documents">The documents in identity order, including ones that failed to load.</param>
/// <param name="Diagnostics">The loader's own diagnostics, added to the snapshot unchanged.</param>
/// <param name="SourceMap">Locations keyed by the loaded model instances.</param>
/// <param name="DocumentsIncomplete">
/// Whether some documents could not be loaded, so a reference target they held may be missing.
/// Unresolved and wrong-type reference diagnostics then prove nothing and are dropped.
/// </param>
/// <remarks>
/// Which diagnostics an incomplete document suppresses is a Core invariant, because reference resolution lives in Core.
/// The loader only reports that a document is incomplete.
/// </remarks>
internal sealed record LoadedDocuments(List<WorkspaceDocument> Documents, List<Diagnostic> Diagnostics, WorkspaceSourceMap SourceMap, bool DocumentsIncomplete);
