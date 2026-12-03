namespace Modelwright.Generation;

/// <summary>
/// The planned changes counted by destination. Schemas, the manifest and all deletions
/// (stale files, retired schemas and old paths of moves) are counted separately from emitted outputs.
/// </summary>
/// <param name="Outputs">The emitted outputs that are kept: those created, updated, moved or unchanged.</param>
/// <param name="Created">The outputs created.</param>
/// <param name="Updated">The outputs updated.</param>
/// <param name="Moved">The outputs written to a new path.</param>
/// <param name="Unchanged">The outputs left as is.</param>
/// <param name="SchemasChanged">The schemas created, updated or moved.</param>
/// <param name="Manifest">The change to the ownership manifest, or null when there is no manifest destination.</param>
/// <param name="Deleted">All files that would be deleted.</param>
public sealed record GenerationPlanSummary(
    int Outputs,
    int Created,
    int Updated,
    int Moved,
    int Unchanged,
    int SchemasChanged,
    GenerationChangeKind? Manifest,
    int Deleted
)
{
    /// <summary>Counts planned filesystem effects by destination role for reporting.</summary>
    internal static GenerationPlanSummary Create(IReadOnlyList<PlannedFile> files)
    {
        // Output counts are indexed by change kind.
        var outputs = new int[Enum.GetValues<GenerationChangeKind>().Length];
        int schemasChanged = 0,
            deleted = 0;
        GenerationChangeKind? manifest = null;
        foreach (var file in files)
        {
            var change = file.Change;
            if (change is null)
                continue;
            if (file.Kind == GenerationDestinationKind.Manifest)
                manifest = change;
            // Deletions are reported separately even when their destination was an output or schema.
            if (change == GenerationChangeKind.Delete)
                deleted++;
            else if (file.Kind == GenerationDestinationKind.Schema && change != GenerationChangeKind.Unchanged)
                schemasChanged++;
            else if (file.Kind == GenerationDestinationKind.Output)
                outputs[(int)change.Value]++;
        }

        var (created, updated, moved, unchanged) = (
            outputs[(int)GenerationChangeKind.Create],
            outputs[(int)GenerationChangeKind.Update],
            outputs[(int)GenerationChangeKind.Move],
            outputs[(int)GenerationChangeKind.Unchanged]
        );

        return new(created + updated + moved + unchanged, created, updated, moved, unchanged, schemasChanged, manifest, deleted);
    }
}
