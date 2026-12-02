using Modelwright.Core;
using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>
/// Parses a command line and runs it without prompting. Exit codes: 0 success (warnings included),
/// 1 failure (invalid models, unsafe or failed schema writes, unexpected errors), 2 usage error.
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
        Usage: <executable> <command> [--root <path>]

        Commands:
          schema            Write registered JSON schemas whose content changed.
          validate models   Load, resolve and validate models. Writes nothing.

        Options:
          --root <path>     Repository root. Defaults to the configured root, then the working directory.
          -h, --help        Show this help.

        Exit codes: 0 success, 1 failure, 2 usage error.
        Summaries go to stdout; diagnostics go to stderr.
        """;

    private readonly YamlWorkspaceBuilder yaml;
    private readonly string? defaultRoot;
    private readonly Func<GenerationPathOptions> paths;

    internal CliHost(YamlWorkspaceBuilder yaml, string? defaultRoot, Func<GenerationPathOptions> paths) =>
        (this.yaml, this.defaultRoot, this.paths) = (yaml, defaultRoot, paths);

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
            var root = GenerationRoot.Resolve(command.Root, defaultRoot);
            return command.Name switch
            {
                "schema" => new SchemaCommand(yaml, paths()).Run(root, output, error),
                _ => ValidateModelsCommand.Run(yaml, root, output, error, cancellationToken),
            };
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

internal sealed record ParsedCommand(string Name, string? Root, bool ShowHelp);

internal static class CommandLine
{
    internal static bool TryParse(string[] args, out ParsedCommand command, out string? error)
    {
        command = new("", null, false);
        error = null;
        string? root = null;
        var help = false;
        List<string> words = [];
        for (var i = 0; i < args.Length; i++)
        {
            var argument = args[i];
            if (argument is "-h" or "--help" || argument == "help" && words.Count == 0)
                help = true;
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
            command = new("", null, true);
            return true;
        }
        var name = string.Join(' ', words);
        if (name is not ("schema" or "validate models"))
        {
            error = words.Count == 0 ? "No command was given." : $"Unknown command '{name}'.";
            return false;
        }
        command = new(name, root, false);
        return true;
    }
}
