using System.Diagnostics;
using System.Text.Json;
using Modelwright.Generation;

namespace KitchenSink.Generator.Formatting;

/// <summary>
/// Applies ESLint's automatic fixes to TypeScript and TSX candidates. ESLint resolves its configuration relative to the linted file,
/// so the text is piped through <c>--stdin</c> with the file name the output would have under the tools directory, and
/// <c>--fix-dry-run</c> returns the fixed text without touching any file.
/// </summary>
public sealed class EslintFormatter(string webDirectory, string toolsDirectory)
    : IGenerationFormatter
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    public bool AppliesTo(string destinationPath) =>
        destinationPath.StartsWith(webDirectory + "/", StringComparison.Ordinal)
        && (
            destinationPath.EndsWith(".ts", StringComparison.Ordinal)
            || destinationPath.EndsWith(".tsx", StringComparison.Ordinal)
        );

    public async ValueTask<string> FormatAsync(
        string text,
        GenerationFormattingContext context,
        CancellationToken cancellationToken
    )
    {
        var tools = Path.GetFullPath(toolsDirectory, context.Root);
        var relative = DestinationRelativeToWeb(context.DestinationPath);
        var startInfo = new ProcessStartInfo("node")
        {
            WorkingDirectory = tools,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (
            var argument in new[]
            {
                Path.Combine(tools, "node_modules", "eslint", "bin", "eslint.js"),
                "--config",
                Path.Combine(tools, "eslint.config.mjs"),
                "--stdin",
                "--stdin-filename",
                Path.Combine(tools, relative),
                "--fix-dry-run",
                "--format",
                "json",
            }
        )
            startInfo.ArgumentList.Add(argument);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Timeout);
        using var process = Process.Start(startInfo)!;
        var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
        await process
            .StandardInput.WriteAsync(text.AsMemory(), deadline.Token)
            .ConfigureAwait(false);
        process.StandardInput.Close();
        await Task.WhenAll(process.WaitForExitAsync(deadline.Token), stdout, stderr)
            .ConfigureAwait(false);

        // ESLint exits 1 when unfixable lint errors remain; that is not a formatting failure. Exit 2 is a crash or bad configuration.
        if (process.ExitCode > 1)
            throw new InvalidOperationException(
                $"ESLint exited with code {process.ExitCode}.\n{stdout.Result}\n{stderr.Result}".TrimEnd()
            );

        using var report = JsonDocument.Parse(stdout.Result);
        var file = report.RootElement[0];
        var fatal = file.GetProperty("messages")
            .EnumerateArray()
            .FirstOrDefault(message =>
                message.TryGetProperty("fatal", out var f) && f.GetBoolean()
            );
        if (fatal.ValueKind != JsonValueKind.Undefined)
            throw new InvalidOperationException(
                $"ESLint could not process {context.DestinationPath}: {fatal.GetProperty("message").GetString()}"
            );

        return file.TryGetProperty("output", out var output) ? output.GetString()! : text;
    }

    private string DestinationRelativeToWeb(string destinationPath) =>
        destinationPath[(webDirectory.Length + 1)..];
}
