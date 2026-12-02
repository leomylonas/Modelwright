namespace Modelwright.Core;

/// <summary>The impact of a diagnostic.</summary>
public enum DiagnosticSeverity
{
    /// <summary>Informational guidance.</summary>
    Info,

    /// <summary>A non-blocking problem.</summary>
    Warning,

    /// <summary>A problem that blocks the operation.</summary>
    Error,
}

/// <summary>A zero-based position measured in UTF-16 code units.</summary>
public readonly record struct SourcePosition(int Line, int Character);

/// <summary>A source range with an exclusive end position.</summary>
public readonly record struct SourceRange(SourcePosition Start, SourcePosition End);

/// <summary>A problem or message reported by Modelwright.</summary>
/// <param name="Code">A stable diagnostic code.</param>
/// <param name="Severity">The impact of the diagnostic.</param>
/// <param name="Message">A human-readable explanation.</param>
/// <param name="Range">The source range, if known.</param>
/// <param name="Path">The input or output path, if applicable.</param>
/// <param name="Identifier">The relevant model, member, or region identifier, if applicable.</param>
/// <param name="Transformation">The responsible transformation or template, if applicable.</param>
public sealed record Diagnostic(
    string Code,
    DiagnosticSeverity Severity,
    string Message,
    SourceRange? Range = null,
    string? Path = null,
    string? Identifier = null,
    string? Transformation = null
)
{
    /// <summary>Sorts by path, range, code, severity, and message, then by contextual identifiers.</summary>
    public static IReadOnlyList<Diagnostic> Sorted(IEnumerable<Diagnostic> diagnostics) =>
        Array.AsReadOnly(
            diagnostics
                .OrderBy(diagnostic => diagnostic.Path, StringComparer.Ordinal)
                .ThenBy(diagnostic => diagnostic.Range?.Start.Line)
                .ThenBy(diagnostic => diagnostic.Range?.Start.Character)
                .ThenBy(diagnostic => diagnostic.Range?.End.Line)
                .ThenBy(diagnostic => diagnostic.Range?.End.Character)
                .ThenBy(diagnostic => diagnostic.Code, StringComparer.Ordinal)
                .ThenBy(diagnostic => diagnostic.Severity)
                .ThenBy(diagnostic => diagnostic.Message, StringComparer.Ordinal)
                .ThenBy(diagnostic => diagnostic.Identifier, StringComparer.Ordinal)
                .ThenBy(diagnostic => diagnostic.Transformation, StringComparer.Ordinal)
                .ToArray()
        );
}
