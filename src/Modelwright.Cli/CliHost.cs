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
        Usage: <executable> <command> [--root <path>]

        Commands:
          schema                 Write registered JSON schemas whose content changed.
          validate               Validate models, then file ownership. Writes nothing.
          validate models        Load, resolve and validate models. Writes nothing.
          validate files [path]  Validate manifest ownership of all managed files, or one file. Writes nothing.
          check                  Plan generation and fail if outputs, schemas or the manifest are stale. Writes nothing.
          generate               Plan and apply generation, writing changed artefacts only.
          generate --dry-run     Plan generation and list the operations and warnings. Writes nothing.

        Options:
          --root <path>     Repository root. Defaults to the configured root, then the working directory.
          -h, --help        Show this help.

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
            var root = GenerationRoot.Resolve(command.Root, defaultRoot);
            var options = paths();
            int Generate(GenerateMode mode) => GenerateCommand.Run(mode, yaml, generation, options, root, output, error, cancellationToken);
            int ValidateFiles() => ValidateFilesCommand.Run(yaml, options, root, command.File, output, error, cancellationToken);
            return command.Name switch
            {
                "schema" => SchemaCommand.Run(yaml, generation, options, root, output, error, cancellationToken),
                "validate models" => ValidateModelsCommand.Run(yaml, root, output, error, cancellationToken),
                "validate files" => ValidateFiles(),
                "validate" => Math.Max(ValidateModelsCommand.Run(yaml, root, output, error, cancellationToken), ValidateFiles()),
                "check" => Generate(GenerateMode.Check),
                "generate" => Generate(command.DryRun ? GenerateMode.DryRun : GenerateMode.Apply),
                _ => throw new InvalidOperationException($"Unhandled command '{command.Name}'."),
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

internal sealed record ParsedCommand(string Name, string? Root, bool ShowHelp, bool DryRun = false, string? File = null);

internal static class CommandLine
{
    internal static bool TryParse(string[] args, out ParsedCommand command, out string? error)
    {
        command = new("", null, false);
        error = null;
        string? root = null;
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
        var file = words is ["validate", "files", var selected] ? selected : null;
        var name = file is null ? string.Join(' ', words) : "validate files";
        if (name is not ("schema" or "validate" or "validate models" or "validate files" or "check" or "generate"))
        {
            error = words.Count == 0 ? "No command was given." : $"Unknown command '{string.Join(' ', words)}'.";
            return false;
        }
        if (dryRun && name != "generate")
        {
            error = "Option --dry-run applies only to the generate command.";
            return false;
        }
        command = new(name, root, false, dryRun, file);
        return true;
    }
}
