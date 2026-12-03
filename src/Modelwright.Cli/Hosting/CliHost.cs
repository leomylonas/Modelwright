using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>
/// Parses a command line and runs it without prompting. Exit codes: 0 success (warnings included),
/// 1 failure (invalid models, ownership or planning errors, out-of-date <c>check</c>, failed writes, unexpected errors), 2 usage error.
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

    /// <summary>Maps a command's error count to its exit code.</summary>
    internal static int ExitCode(int errors) => errors == 0 ? Success : Failure;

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
                error.WriteLine(DiagnosticFormat.Format(CliDiagnostics.UsageError(message)));
            error.WriteLine($"Run with {CommandLine.HelpOptionName} for usage.");
            return UsageError;
        }
        if (command.ShowHelp)
        {
            CliHelp.Write(output);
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
            error.WriteLine(DiagnosticFormat.Format(CliDiagnostics.Cancelled()));
            return Failure;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            error.WriteLine(DiagnosticFormat.Format(CliDiagnostics.UnexpectedFailure(exception)));
            return Failure;
        }
    }
}
