using Modelwright.Core;

namespace Modelwright.Cli;

internal static class CliDiagnostics
{
    internal const string NoCommand = "No command was given.";

    internal static Diagnostic UsageError(string message) => new("CLI001", DiagnosticSeverity.Error, message);

    internal static Diagnostic Cancelled() => new("CLI002", DiagnosticSeverity.Error, "The operation was cancelled.");

    internal static Diagnostic UnexpectedFailure(Exception exception) => new("CLI003", DiagnosticSeverity.Error, exception.Message);

    internal static string MissingPath(string option) => $"Option {option} requires a path.";

    internal static string DuplicateOption(string option) => $"Option {option} was given more than once.";

    internal static string MissingLineEnding(string option) => $"Option {option} requires a value: {RootConfiguration.LineEndingValues}.";

    internal static string InvalidLineEnding(string option, string value) =>
        $"Invalid value '{value}' for {option}. Expected {RootConfiguration.LineEndingValues}.";

    internal static string UnknownOption(string option) => $"Unknown option '{option}'.";

    internal static string UnknownCommand(IEnumerable<string> words) => $"Unknown command '{string.Join(' ', words)}'.";

    internal static string DryRunNotSupported() => $"Option {CliCommands.DryRunOption} applies only to the {CliCommands.DryRunCommandNames} command.";

    internal static string LineEndingNotSupported(string option) => $"Option {option} applies only to {CliCommands.LineEndingCommandNames}.";
}
