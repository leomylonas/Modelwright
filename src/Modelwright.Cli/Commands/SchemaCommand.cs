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
        var (errors, _) = DiagnosticFormat.Write(diagnostics, error);
        if (errors != 0)
            return CliHost.Failure;

        // A schema plan holds only schemas and then the manifest.
        var changes = plan.Changes;
        var schemaCount = changes.Count - 1;
        var written = 0;
        for (var index = 0; index < schemaCount; index++)
        {
            var change = changes[index];
            if (change.Kind == GenerationChangeKind.Unchanged)
                continue;
            output.WriteLine($"  {GenerateCommand.Describe(change)}");
            written++;
        }
        output.WriteLine($"schema: {schemaCount} schemas, {written} written, {schemaCount - written} unchanged, 0 errors");
        return CliHost.Success;
    }
}
