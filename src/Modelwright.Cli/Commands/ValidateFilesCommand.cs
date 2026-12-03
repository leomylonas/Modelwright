using Modelwright.Generation;

namespace Modelwright.Cli;

/// <summary>Reads the manifest and owned files only: never parses models, renders, formats or writes.</summary>
internal static class ValidateFilesCommand
{
    /// <summary>Checks one selected file or all owned files; an unowned selection is reported separately from errors.</summary>
    internal static int Run(CliContext context)
    {
        var (output, error, file) = (context.Output, context.Error, context.Command.File);
        var expanded = GenerationRegistrations.ExpandPaths(context.Options, context.Yaml);
        var result = new GenerationOwnershipValidator(expanded).ValidateOwnership(file, context.Root, context.CancellationToken);
        var report = DiagnosticReport.Write(result.Diagnostics, error);
        if (result.UnownedPath is { } unowned)
            output.WriteLine($"  {unowned}: not owned by the manifest");
        return report.Complete(output, $"validate files{(file is null ? "" : $" {file}")}");
    }
}
