using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>Loads, resolves and validates the models only. Ownership, rendering and writing are out of scope.</summary>
internal static class ValidateModelsCommand
{
    internal static int Run(YamlWorkspaceBuilder yaml, string root, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var workspace = yaml.BuildFromDirectory(root, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var (errors, warnings) = DiagnosticFormat.Write(workspace.Diagnostics, error);
        output.WriteLine($"validate models: {workspace.Documents.Count} documents, {workspace.Elements.Count} models, {warnings} warnings, {errors} errors");
        return errors == 0 ? CliHost.Success : CliHost.Failure;
    }
}
