namespace Modelwright.Generation;

/// <summary>
/// The planned changes counted by destination. Artefacts are emitted outputs only; schemas, the manifest and
/// every deletion (stale outputs, retired schemas and the old path of a move) are counted separately.
/// </summary>
/// <param name="Artefacts">The emitted outputs that are kept: those created, updated, moved or unchanged.</param>
/// <param name="Created">The artefacts created.</param>
/// <param name="Updated">The artefacts updated.</param>
/// <param name="Moved">The artefacts written to a new path.</param>
/// <param name="Unchanged">The artefacts left as is.</param>
/// <param name="SchemasChanged">The schemas created, updated or moved.</param>
/// <param name="Manifest">The change to the ownership manifest, or null when there is no manifest destination.</param>
/// <param name="Deleted">All files that would be deleted.</param>
public sealed record GenerationPlanSummary(int Artefacts, int Created, int Updated, int Moved, int Unchanged, int SchemasChanged,
    GenerationChangeKind? Manifest, int Deleted)
{
    internal static GenerationPlanSummary Create(IReadOnlyList<PlannedFile> files)
    {
        var changes = files.Where(file => file.Change.HasValue).ToList();
        var artefacts = changes.Where(file => file.Kind == GenerationDestinationKind.Output && file.Change != GenerationChangeKind.Delete).ToList();
        int Count(GenerationChangeKind kind) => artefacts.Count(file => file.Change == kind);
        return new(artefacts.Count, Count(GenerationChangeKind.Create), Count(GenerationChangeKind.Update), Count(GenerationChangeKind.Move),
            Count(GenerationChangeKind.Unchanged),
            changes.Count(file => file.Kind == GenerationDestinationKind.Schema
                && file.Change is not (GenerationChangeKind.Unchanged or GenerationChangeKind.Delete)),
            changes.FirstOrDefault(file => file.Kind == GenerationDestinationKind.Manifest)?.Change,
            changes.Count(file => file.Change == GenerationChangeKind.Delete));
    }
}
