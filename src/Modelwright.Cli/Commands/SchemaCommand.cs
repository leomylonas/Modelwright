using Modelwright.Generation;

namespace Modelwright.Cli;

/// <summary>
/// Writes registered schemas whose bytes changed and records only their ownership in the manifest.
/// Never loads models, runs transformations or touches application outputs and their manifest entries.
/// </summary>
internal static class SchemaCommand
{
    /// <summary>Applies the schema-only plan and reports changed schema destinations without counting its manifest update.</summary>
    internal static int Run(CliContext context)
    {
        var (output, error) = (context.Output, context.Error);
        var plan = context
            .Generation.CreateEngine(context.Yaml, context.Options, context.Root, context.LineEnding)
            .PlanSchemas(context.Root, context.CancellationToken);
        var diagnostics = plan.Apply(context.CancellationToken);
        var report = DiagnosticReport.Write(diagnostics, error);
        if (report.Failed)
            return report.ExitCode;

        var schemaCount = plan.SchemaChanges.Count;
        var written = 0;
        foreach (var change in plan.SchemaChanges)
        {
            if (change.Kind == GenerationChangeKind.Unchanged)
                continue;
            output.WriteLine($"  {PlanReport.Describe(change)}");
            written++;
        }
        return report.CompleteWith(output, $"schema: {schemaCount} schemas, {written} written, {schemaCount - written} unchanged, {report.Errors} errors");
    }
}
