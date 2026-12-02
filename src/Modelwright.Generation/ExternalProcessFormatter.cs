using System.Diagnostics;

namespace Modelwright.Generation;

/// <summary>Runs a trusted executable on an isolated temporary copy of a formatting candidate.</summary>
/// <remarks>The executable and arguments are not sandboxed. Configure the tool to modify only the staged candidate, not repository files.</remarks>
public sealed class ExternalProcessFormatter : IGenerationFormatter
{
    /// <summary>Replaced with the absolute staging path within each configured argument that contains it.</summary>
    public const string CandidatePlaceholder = "{candidate}";

    private readonly string executable;
    private readonly string[] arguments;
    private readonly string? exactPath;
    private readonly GenerationPathPattern? pattern;
    private readonly string? workingDirectory;
    private readonly TimeSpan timeout;

    /// <summary>Configures an executable that edits its staged candidate in place.</summary>
    /// <param name="executable">Executable name on PATH, an absolute path, or a path relative to the generation root.</param>
    /// <param name="arguments">Discrete arguments, not shell syntax. At least one must include <see cref="CandidatePlaceholder"/>.</param>
    /// <param name="pathPattern">Optional root-relative path or glob using forward slashes (for example, <c>**/*.cs</c>).</param>
    /// <param name="workingDirectory">Absolute or root-relative process working directory. Defaults to the generation root.</param>
    /// <param name="timeout">Maximum time for the process and its output. Defaults to 30 seconds.</param>
    public ExternalProcessFormatter(
        string executable,
        IEnumerable<string> arguments,
        string? pathPattern = null,
        string? workingDirectory = null,
        TimeSpan? timeout = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(arguments);
        this.executable = executable;
        this.arguments = arguments.ToArray();
        if (
            !this.arguments.Any(argument =>
                argument.Contains(CandidatePlaceholder, StringComparison.Ordinal)
            )
        )
            throw new ArgumentException(
                $"Arguments must contain the {CandidatePlaceholder} placeholder.",
                nameof(arguments)
            );
        if (pathPattern is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(pathPattern);
            if (pathPattern.AsSpan().ContainsAny('*', '?'))
                pattern = new(pathPattern);
            else
                exactPath = pathPattern;
        }
        this.workingDirectory = workingDirectory;
        this.timeout = timeout ?? TimeSpan.FromSeconds(30);
        if (this.timeout <= TimeSpan.Zero || this.timeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(timeout));
    }

    /// <inheritdoc/>
    public bool AppliesTo(string destinationPath) =>
        pattern?.Matches(destinationPath)
        ?? (
            exactPath is null
            || string.Equals(exactPath, destinationPath, StringComparison.OrdinalIgnoreCase)
        );

    /// <inheritdoc/>
    public async ValueTask<string> FormatAsync(
        string text,
        GenerationFormattingContext context,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var staging = Directory.CreateTempSubdirectory("modelwright-format-");
        try
        {
            var candidatePath = Path.Combine(
                staging.FullName,
                Path.GetFileName(context.DestinationPath)
            );
            await File.WriteAllTextAsync(
                    candidatePath,
                    text,
                    GenerationManifest.Utf8,
                    cancellationToken
                )
                .ConfigureAwait(false);
            await RunAsync(candidatePath, context.Root, cancellationToken).ConfigureAwait(false);
            try
            {
                return await File.ReadAllTextAsync(
                        candidatePath,
                        GenerationManifest.Utf8,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            catch (IOException exception)
                when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                throw new InvalidOperationException(
                    $"Executable '{executable}' did not leave the staged candidate file.",
                    exception
                );
            }
        }
        finally
        {
            if (Directory.Exists(staging.FullName))
                staging.Delete(recursive: true);
        }
    }

    private async Task RunAsync(string candidate, string root, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName =
                Path.GetFileName(executable) == executable
                    ? executable
                    : Path.GetFullPath(executable, root),
            WorkingDirectory = workingDirectory is null
                ? root
                : Path.GetFullPath(workingDirectory, root),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(
                argument.Replace(CandidatePlaceholder, candidate, StringComparison.Ordinal)
            );

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        deadline.Token.ThrowIfCancellationRequested();
        using var process = Process.Start(startInfo)!;
        var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
        try
        {
            await Task.WhenAll(process.WaitForExitAsync(deadline.Token), stdout, stderr)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited)
                {
                    // It exited between the status check and termination.
                }
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"Executable '{executable}' timed out after {timeout}.");
        }

        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                $"Executable '{executable}' exited with code {process.ExitCode}.\n{stdout.Result}\n{stderr.Result}".TrimEnd()
            );
    }
}
