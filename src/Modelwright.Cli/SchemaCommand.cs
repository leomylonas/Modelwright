using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>
/// Writes registered schemas whose bytes changed and records only their ownership in the manifest.
/// Never loads models, runs transformations or touches application outputs and their manifest entries.
/// </summary>
internal static class SchemaCommand
{
    internal static int Run(YamlWorkspaceBuilder yaml, GenerationRegistrations generation, GenerationPathOptions options, string root,
        TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var plan = generation.CreateEngine(yaml, options, root).PlanSchemas(root, cancellationToken);
        var diagnostics = plan.Apply(cancellationToken);
        var (errors, _) = DiagnosticFormat.Write(diagnostics, error);

        // A schema plan holds only schemas and then the manifest.
        var schemas = plan.Changes.Take(Math.Max(plan.Changes.Count - 1, 0)).ToArray();
        var written = errors == 0 ? schemas.Count(change => change.Kind != GenerationChangeKind.Unchanged) : 0;
        if (errors == 0)
            foreach (var change in schemas.Where(change => change.Kind != GenerationChangeKind.Unchanged))
                output.WriteLine($"  {GenerateCommand.Describe(change)}");
        output.WriteLine($"schema: {schemas.Length} schemas, {written} written, {schemas.Length - written} unchanged, {errors} errors");
        return errors == 0 ? CliHost.Success : CliHost.Failure;
    }
}
