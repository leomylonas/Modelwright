namespace Modelwright.Cli;

/// <summary>Loads, resolves and validates the models only. Ownership, rendering and writing are out of scope.</summary>
internal static class ValidateModelsCommand
{
    /// <summary>Reports model diagnostics and workspace counts, returning failure if validation found any errors.</summary>
    internal static int Run(CliContext context)
    {
        var (output, error, cancellationToken) = (context.Output, context.Error, context.CancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var workspace = context.Yaml.BuildFromDirectory(context.Root, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var (errors, warnings) = DiagnosticFormat.Write(workspace.Diagnostics, error);
        output.WriteLine($"validate models: {workspace.Documents.Count} documents, {workspace.Elements.Count} models, {warnings} warnings, {errors} errors");
        return errors == 0 ? CliHost.Success : CliHost.Failure;
    }
}
