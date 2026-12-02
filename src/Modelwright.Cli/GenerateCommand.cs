using Modelwright.Core;
using Modelwright.Generation;
using Modelwright.Yaml;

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
    internal static int Run(GenerateMode mode, YamlWorkspaceBuilder yaml, GenerationRegistrations generation, GenerationPathOptions options,
        string root, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var workspace = yaml.BuildFromDirectory(root, cancellationToken);
        var plan = generation.CreateEngine(yaml, options, root).Plan(workspace, root, cancellationToken);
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

        output.WriteLine($"{name}: {workspace.Documents.Count} documents, {workspace.Elements.Count} models, {Summarise(plan.Changes)}, "
            + $"{warnings} warnings, {errors} errors");
        return errors == 0 ? CliHost.Success : CliHost.Failure;
    }

    /// <summary>Counts emitted artefacts only; schemas, the manifest and every deletion are reported separately.</summary>
    internal static string Summarise(IReadOnlyList<GenerationChange> changes)
    {
        var artefacts = changes.Where(change => change.Destination == GenerationDestinationKind.Output && change.Kind != GenerationChangeKind.Delete).ToList();
        int Count(GenerationChangeKind kind) => artefacts.Count(change => change.Kind == kind);
        var schemas = changes.Count(change => change.Destination == GenerationDestinationKind.Schema
            && change.Kind is not (GenerationChangeKind.Unchanged or GenerationChangeKind.Delete));
        var manifest = changes.FirstOrDefault(change => change.Destination == GenerationDestinationKind.Manifest)?.Kind switch
        {
            GenerationChangeKind.Create => "created",
            GenerationChangeKind.Update => "updated",
            GenerationChangeKind.Delete => "deleted",
            _ => "unchanged",
        };
        return $"{artefacts.Count} artefacts ({Count(GenerationChangeKind.Create)} created, {Count(GenerationChangeKind.Update)} updated, "
            + $"{Count(GenerationChangeKind.Move)} moved, {Count(GenerationChangeKind.Unchanged)} unchanged), {schemas} schemas changed, "
            + $"manifest {manifest}, {changes.Count(change => change.Kind == GenerationChangeKind.Delete)} stale deleted";
    }

    internal static string Describe(GenerationChange change) => change.Kind switch
    {
        GenerationChangeKind.Create => $"create {change.Path}",
        GenerationChangeKind.Update => $"update {change.Path}",
        GenerationChangeKind.Move => $"move {change.PreviousPath} -> {change.Path}",
        GenerationChangeKind.Delete => $"delete {change.Path}",
        _ => $"unchanged {change.Path}",
    };
}
