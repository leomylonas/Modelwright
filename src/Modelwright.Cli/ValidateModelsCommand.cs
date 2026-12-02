using Modelwright.Yaml;

namespace Modelwright.Cli;

internal static class ValidateModelsCommand
{
    internal static int Run(YamlWorkspaceBuilder yaml, string root, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var workspace = yaml.BuildFromDirectory(root);
        cancellationToken.ThrowIfCancellationRequested();
        var (errors, warnings) = DiagnosticFormat.Write(workspace.Diagnostics, error);
        output.WriteLine($"validate models: {workspace.Documents.Count} documents, {workspace.Elements.Count} models, {warnings} warnings, {errors} errors");
        return errors == 0 ? CliHost.Success : CliHost.Failure;
    }
}
