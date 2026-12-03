using Modelwright.Generation;

namespace Modelwright.Cli;

/// <summary>Formats generation plans for the command line: operation lines and the plan summary. Paths and counts only, never content.</summary>
internal static class PlanReport
{
    /// <summary>Summarizes output operations separately from schema and manifest changes.</summary>
    internal static string Summarise(GenerationPlanSummary summary) =>
        $"{summary.Outputs} outputs ({summary.Created} created, {summary.Updated} updated, {summary.Moved} moved, {summary.Unchanged} unchanged), "
        + $"{summary.SchemasChanged} schemas changed, manifest {ManifestState(summary.Manifest)}, {summary.Deleted} deleted";

    /// <summary>Produces a path-only operation label, including both paths for a move.</summary>
    internal static string Describe(GenerationChange change) =>
        change.Kind == GenerationChangeKind.Move ? $"move {change.PreviousPath} -> {change.Path}" : $"{Verb(change.Kind)} {change.Path}";

    /// <summary>Names how the plan changes the manifest: the change in the past tense, or unchanged when there is none.</summary>
    private static string ManifestState(GenerationChangeKind? change) =>
        change is GenerationChangeKind.Create or GenerationChangeKind.Update or GenerationChangeKind.Delete ? $"{Verb(change.Value)}d" : "unchanged";

    /// <summary>The imperative label of a change, shared by operation lines and the manifest state.</summary>
    private static string Verb(GenerationChangeKind kind) =>
        kind switch
        {
            GenerationChangeKind.Create => "create",
            GenerationChangeKind.Update => "update",
            GenerationChangeKind.Move => "move",
            GenerationChangeKind.Delete => "delete",
            _ => "unchanged",
        };
}
