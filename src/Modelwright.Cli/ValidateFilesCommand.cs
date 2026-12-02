using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>Reads the manifest and owned files only: never parses models, renders, formats or writes.</summary>
internal static class ValidateFilesCommand
{
    internal static int Run(YamlWorkspaceBuilder yaml, GenerationPathOptions options, string root, string? file,
        TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var expanded = GenerationRegistrations.Expand(options, yaml, ModelSchemaExporter.Export(yaml));
        var result = new GenerationOwnershipValidator(expanded).ValidateOwnership(file, root, cancellationToken);
        var (errors, warnings) = DiagnosticFormat.Write(result.Diagnostics, error);
        if (result.UnownedPath is { } unowned)
            output.WriteLine($"  {unowned}: not owned by the manifest");
        output.WriteLine($"validate files{(file is null ? "" : $" {file}")}: {warnings} warnings, {errors} errors");
        return errors == 0 ? CliHost.Success : CliHost.Failure;
    }
}
