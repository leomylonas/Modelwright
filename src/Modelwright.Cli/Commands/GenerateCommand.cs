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
        // Validation, transformations and formatters share the same per-run scope.
        using (var provider = context.Yaml.Workspace.Services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }))
        using (var scope = provider.CreateScope())
        {
            var services = scope.ServiceProvider;
            workspace = context.Yaml.BuildFromDirectory(context.Root, cancellationToken, services);
            var engine = context.Generation.CreateEngine(context.Yaml, context.Options, context.Root, context.LineEnding);
            if (workspace.IsValid)
                context.Generation.RegisterExtensions(engine, services);
            plan = engine.Plan(workspace, context.Root, cancellationToken, services);
        }

        var diagnostics = mode switch
        {
            GenerateMode.Check => plan.Check(),
            GenerateMode.DryRun => plan.Diagnostics,
            _ => plan.Apply(cancellationToken),
        };

        var report = DiagnosticReport.Write(diagnostics, error);
        if (mode == GenerateMode.Apply && report.Failed)
            return report.ExitCode;

        var name = mode switch
        {
            GenerateMode.Check => "check",
            GenerateMode.DryRun => "generate --dry-run",
            _ => "generate",
        };
        if (mode != GenerateMode.Check)
            foreach (var change in plan.Changes.Where(change => change.Kind != GenerationChangeKind.Unchanged))
                output.WriteLine($"  {PlanReport.Describe(change)}");

        return report.Complete(
            output,
            name,
            $"{workspace.Documents.Count} documents, {workspace.Elements.Count} elements, {PlanReport.Summarise(plan.Summary)}"
        );
    }
}
