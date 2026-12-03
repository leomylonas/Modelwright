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
}
