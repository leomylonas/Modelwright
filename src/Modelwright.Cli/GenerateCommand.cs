using Modelwright.Core;
using Modelwright.Generation;

namespace Modelwright.Cli;

internal enum GenerateMode
{
    Apply,
    DryRun,
    Check
}

/// <summary>Plans the whole workspace, then applies it, previews it or tests its freshness. Prints counts and paths, never content.</summary>
internal static class GenerateCommand
{
    internal static int Run(GenerateMode mode, CliContext context)
    {
        var (output, error, cancellationToken) = (context.Output, context.Error, context.CancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var workspace = context.Yaml.BuildFromDirectory(context.Root, cancellationToken);
        var plan = context.Generation.CreateEngine(context.Yaml, context.Options, context.Root).Plan(workspace, context.Root, cancellationToken);
        var diagnostics = mode switch
        {
            GenerateMode.Check => plan.Check(),
            GenerateMode.DryRun => plan.Diagnostics,
            _ => plan.Apply(cancellationToken),
        };

        var (errors, warnings) = DiagnosticFormat.Write(diagnostics, error);
        var name = mode switch { GenerateMode.Check => "check", GenerateMode.DryRun => "generate --dry-run", _ => "generate" };
        if (mode != GenerateMode.Check)
            foreach (var change in plan.Changes.Where(change => change.Kind != GenerationChangeKind.Unchanged))
                output.WriteLine($"  {Describe(change)}");

        output.WriteLine($"{name}: {workspace.Documents.Count} documents, {workspace.Elements.Count} models, {Summarise(plan.Summary)}, "
            + $"{warnings} warnings, {errors} errors");
        return errors == 0 ? CliHost.Success : CliHost.Failure;
    }

    internal static string Summarise(GenerationPlanSummary summary) =>
        $"{summary.Artefacts} artefacts ({summary.Created} created, {summary.Updated} updated, {summary.Moved} moved, {summary.Unchanged} unchanged), "
        + $"{summary.SchemasChanged} schemas changed, manifest {summary.Manifest switch
        {
            GenerationChangeKind.Create => "created",
            GenerationChangeKind.Update => "updated",
            GenerationChangeKind.Delete => "deleted",
            _ => "unchanged",
        }}, {summary.Deleted} stale deleted";

    internal static string Describe(GenerationChange change) => change.Kind switch
    {
        GenerationChangeKind.Create => $"create {change.Path}",
        GenerationChangeKind.Update => $"update {change.Path}",
        GenerationChangeKind.Move => $"move {change.PreviousPath} -> {change.Path}",
        GenerationChangeKind.Delete => $"delete {change.Path}",
        _ => $"unchanged {change.Path}",
    };
}
