using Modelwright.Core;
using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>
/// Parses a command line and runs it without prompting. Exit codes: 0 success (warnings included),
/// 1 failure (invalid models, ownership or planning errors, stale <c>check</c>, failed writes, unexpected errors), 2 usage error.
/// Summaries go to the output writer; help and diagnostics go to the error writer for failures.
/// </summary>
public sealed class CliHost
{
    /// <summary>Exit code for success.</summary>
    public const int Success = 0;

    /// <summary>Exit code for a validation, planning or I/O failure.</summary>
    public const int Failure = 1;

    /// <summary>Exit code for a usage error.</summary>
    public const int UsageError = 2;

    internal const string Help = """
        Usage: <executable> <command> [options]

        Commands:
          schema                 Write registered JSON schemas whose content changed.
          validate               Validate models, then file ownership. Writes nothing.
          validate models        Load, resolve and validate models. Writes nothing.
          validate files [path]  Validate manifest ownership of all managed files, or one file. Writes nothing.
          check                  Plan generation and fail if any generated file or the manifest would change. Writes nothing.
          generate               Plan and apply generation, writing changed files only.
          generate --dry-run     Plan generation and list the operations and warnings. Writes nothing.

        Options:
          --root <path>          Repository root. Defaults to the configured root, then the working directory.
          --line-ending <value>  auto, lf, or crlf. Overrides .modelwright.json for generate, check and schema.
          -h, --help             Show this help.

        Exit codes: 0 success, 1 failure, 2 usage error.
        Summaries go to stdout; diagnostics go to stderr.
        """;

    private readonly YamlWorkspaceBuilder yaml;
    private readonly string? defaultRoot;
    private readonly Func<GenerationPathOptions> paths;

    private readonly GenerationRegistrations generation;

    internal CliHost(YamlWorkspaceBuilder yaml, string? defaultRoot, Func<GenerationPathOptions> paths, GenerationRegistrations generation) =>
        (this.yaml, this.defaultRoot, this.paths, this.generation) = (yaml, defaultRoot, paths, generation);

    /// <summary>Runs the command using the process console.</summary>
    public int Run(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Runs the command, writing summaries to <paramref name="output"/> and diagnostics to <paramref name="error"/>.</summary>
    public int Run(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (!CommandLine.TryParse(args, out var command, out var message))
        {
            if (message is not null)
                error.WriteLine($"error CLI001: {message}");
            error.WriteLine("Run with --help for usage.");
            return UsageError;
        }
        if (command.ShowHelp)
        {
            output.WriteLine(Help);
            return Success;
        }

        try
        {
            var handler = command.Command!;
            var root = GenerationRoot.Resolve(command.Root, defaultRoot);
            var configuredLineEnding = handler.AcceptsLineEnding ? RootConfiguration.ReadLineEnding(root) : GenerationLineEnding.Auto;
            var context = new CliContext(
                yaml,
                generation,
                paths(),
                root,
                command.LineEnding ?? configuredLineEnding,
                command,
                output,
                error,
                cancellationToken
            );
            return handler.Run(context);
        }
        catch (OperationCanceledException)
        {
            error.WriteLine("error CLI002: The operation was cancelled.");
            return Failure;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            error.WriteLine($"error CLI003: {exception.Message}");
            return Failure;
        }
    }
}

internal sealed record ParsedCommand(
    CliCommand? Command,
    string? Root,
    bool ShowHelp,
    bool DryRun = false,
    string? File = null,
    GenerationLineEnding? LineEnding = null
);

internal static class CommandLine
{
    internal static bool TryParse(string[] args, out ParsedCommand command, out string? error)
    {
        command = new(null, null, false);
        error = null;
        string? root = null;
        GenerationLineEnding? lineEnding = null;
        var help = false;
        var dryRun = false;
        List<string> words = [];
        for (var i = 0; i < args.Length; i++)
        {
            var argument = args[i];
            if (argument is "-h" or "--help" || argument == "help" && words.Count == 0)
                help = true;
            else if (argument == "--dry-run")
                dryRun = true;
            else if (argument == "--root" || argument.StartsWith("--root=", StringComparison.Ordinal))
            {
                string? value;
                if (argument == "--root")
                    value = i + 1 < args.Length ? args[++i] : null;
                else
                    value = argument["--root=".Length..];
                if (string.IsNullOrEmpty(value))
                {
                    error = "Option --root requires a path.";
                    return false;
                }
                if (root is not null)
                {
                    error = "Option --root was given more than once.";
                    return false;
                }
                root = value;
            }
            else if (argument == "--line-ending" || argument.StartsWith("--line-ending=", StringComparison.Ordinal))
            {
                if (lineEnding is not null)
                {
                    error = "Option --line-ending was given more than once.";
                    return false;
                }

                var value =
                    argument == "--line-ending"
                        ? i + 1 < args.Length && !args[i + 1].StartsWith('-')
                            ? args[++i]
                            : null
                        : argument["--line-ending=".Length..];
                if (string.IsNullOrEmpty(value))
                {
                    error = $"Option --line-ending requires a value: {RootConfiguration.LineEndingValues}.";
                    return false;
                }
                lineEnding = RootConfiguration.ParseLineEnding(value);
                if (lineEnding is null)
                {
                    error = $"Invalid value '{value}' for --line-ending. Expected {RootConfiguration.LineEndingValues}.";
                    return false;
                }
            }
            else if (argument.StartsWith('-'))
            {
                error = $"Unknown option '{argument}'.";
                return false;
            }
            else
                words.Add(argument);
        }

        if (help)
        {
            command = new(null, null, true);
            return true;
        }
        if (!CliCommands.TryMatch(words, out var match, out var arguments))
        {
            error = words.Count == 0 ? "No command was given." : $"Unknown command '{string.Join(' ', words)}'.";
            return false;
        }
        if (dryRun && !match.AcceptsDryRun)
        {
            error =
                $"Option --dry-run applies only to the {string.Join(" and ", CliCommands.All.Where(command => command.AcceptsDryRun).Select(command => command.Name))} command.";
            return false;
        }
        if (lineEnding is not null && !match.AcceptsLineEnding)
        {
            error = "Option --line-ending applies only to generate, check and schema.";
            return false;
        }
        var file = arguments.Count == 1 ? arguments[0] : null;
        command = new(match, root, false, dryRun, file, lineEnding);
        return true;
    }
}
