using Microsoft.Extensions.DependencyInjection;
using Modelwright.Core;
using Modelwright.Generation;

namespace Modelwright.Cli;

internal enum GenerateMode
{
    Apply,
    DryRun,
    Check,
}

/// <summary>Plans the whole workspace, then applies it, previews it or tests its freshness. Prints counts and paths, never content.</summary>
internal static class GenerateCommand
{
    /// <summary>Reports plan or apply diagnostics as a CLI exit code; only apply mode writes files.</summary>
    internal static int Run(GenerateMode mode, CliContext context)
    {
        var (output, error, cancellationToken) = (context.Output, context.Error, context.CancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        WorkspaceSnapshot workspace;
        GenerationPlan plan;
        // Validation and transformation resolve services from the same per-run scope.
        using (var provider = context.Yaml.Workspace.Services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }))
        using (var scope = provider.CreateScope())
        {
            var services = scope.ServiceProvider;
            workspace = context.Yaml.BuildFromDirectory(context.Root, cancellationToken, services);
            plan = context
                .Generation.CreateEngine(context.Yaml, context.Options, context.Root, context.LineEnding)
                .Plan(workspace, context.Root, cancellationToken, services);
        }

        var diagnostics = mode switch
        {
            GenerateMode.Check => plan.Check(),
            GenerateMode.DryRun => plan.Diagnostics,
            _ => plan.Apply(cancellationToken),
        };

        var (errors, warnings) = DiagnosticFormat.Write(diagnostics, error);
        if (mode == GenerateMode.Apply && errors != 0)
            return CliHost.Failure;

        var name = mode switch
        {
            GenerateMode.Check => "check",
            GenerateMode.DryRun => "generate --dry-run",
            _ => "generate",
        };
        if (mode != GenerateMode.Check)
            foreach (var change in plan.Changes.Where(change => change.Kind != GenerationChangeKind.Unchanged))
                output.WriteLine($"  {Describe(change)}");

        output.WriteLine(
            $"{name}: {workspace.Documents.Count} documents, {workspace.Elements.Count} elements, {Summarise(plan.Summary)}, "
                + $"{warnings} warnings, {errors} errors"
        );
        return CliHost.ExitCode(errors);
    }

    /// <summary>Summarizes output operations separately from schema and manifest changes.</summary>
    internal static string Summarise(GenerationPlanSummary summary) =>
        $"{summary.Outputs} outputs ({summary.Created} created, {summary.Updated} updated, {summary.Moved} moved, {summary.Unchanged} unchanged), "
        + $"{summary.SchemasChanged} schemas changed, manifest {ManifestState(summary.Manifest)}, {summary.Deleted} deleted";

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

    /// <summary>Produces a path-only operation label, including both paths for a move.</summary>
    internal static string Describe(GenerationChange change) =>
        change.Kind == GenerationChangeKind.Move ? $"move {change.PreviousPath} -> {change.Path}" : $"{Verb(change.Kind)} {change.Path}";
}
