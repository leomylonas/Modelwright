using Modelwright.Core;

namespace Modelwright.Cli;

/// <summary>The outcome of printing a command's diagnostics: severity counts, the one-line summary and the exit code.</summary>
internal readonly record struct DiagnosticReport(int Errors, int Warnings)
{
    internal bool Failed => Errors != 0;

    /// <summary>Writes one stderr line per sorted diagnostic and counts errors and warnings separately.</summary>
    internal static DiagnosticReport Write(IEnumerable<Diagnostic> diagnostics, TextWriter error)
    {
        int errors = 0,
            warnings = 0;
        foreach (var diagnostic in Diagnostic.Sorted(diagnostics))
        {
            error.WriteLine(DiagnosticFormat.Format(diagnostic));
            if (diagnostic.Severity == DiagnosticSeverity.Error)
                errors++;
            else if (diagnostic.Severity == DiagnosticSeverity.Warning)
                warnings++;
        }
        return new(errors, warnings);
    }

    /// <summary>Writes <c>label: [details, ]N warnings, N errors</c> and returns the exit code.</summary>
    internal int Complete(TextWriter output, string label, string? details = null) =>
        Complete(output, $"{label}: {(details is null ? "" : details + ", ")}{Warnings} warnings, {Errors} errors");

    /// <summary>Writes a caller-formatted summary line and returns the exit code.</summary>
    internal int Complete(TextWriter output, string summary)
    {
        output.WriteLine(summary);
        return Failed ? CliHost.Failure : CliHost.Success;
    }

    /// <summary>The exit code without a summary line, for commands that abort on errors before reporting.</summary>
    internal int ExitCode => Failed ? CliHost.Failure : CliHost.Success;
}
