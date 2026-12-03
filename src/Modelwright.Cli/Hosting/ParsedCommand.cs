using Modelwright.Generation;

namespace Modelwright.Cli;

internal sealed record ParsedCommand(
    CliCommand? Command,
    string? Root,
    bool ShowHelp,
    bool DryRun = false,
    string? File = null,
    GenerationLineEnding? LineEnding = null
);
