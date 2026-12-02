using Modelwright.Core;

namespace Modelwright.Cli;

internal static class DiagnosticFormat
{
    /// <summary>Formats as <c>path:line:column: severity CODE: message [identifier]</c>, with 1-based positions.</summary>
    internal static string Format(Diagnostic diagnostic)
    {
        var location = diagnostic.Path ?? "";
        if (diagnostic.Range is { Start: var start })
            location += $":{start.Line + 1}:{start.Character + 1}";
        var prefix = location.Length == 0 ? "" : location + ": ";
        var severity = diagnostic.Severity.ToString().ToLowerInvariant();
        var suffix = diagnostic.Identifier is null ? "" : $" [{diagnostic.Identifier}]";
        var message = diagnostic.Message.ReplaceLineEndings(" ");
        return $"{prefix}{severity} {diagnostic.Code}: {message}{suffix}";
    }

    /// <summary>Writes one line per sorted diagnostic and counts errors and warnings separately for the command summary.</summary>
    internal static (int Errors, int Warnings) Write(IEnumerable<Diagnostic> diagnostics, TextWriter error)
    {
        int errors = 0,
            warnings = 0;
        foreach (var diagnostic in Diagnostic.Sorted(diagnostics))
        {
            error.WriteLine(Format(diagnostic));
            if (diagnostic.Severity == DiagnosticSeverity.Error)
                errors++;
            else if (diagnostic.Severity == DiagnosticSeverity.Warning)
                warnings++;
        }
        return (errors, warnings);
    }
}
