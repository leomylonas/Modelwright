using System.Diagnostics;
using Xunit;

namespace KitchenSink.Tests;

/// <summary>The external tools the example's opt-in tests need.</summary>
internal enum Tool
{
    /// <summary>Node.js with the npm packages restored in <c>examples/KitchenSink/target/web</c> (<c>npm ci</c>).</summary>
    Npm,

    /// <summary>The CSharpier local tool restored from <c>examples/KitchenSink/.config/dotnet-tools.json</c> (<c>dotnet tool restore</c>).</summary>
    CSharpier,
}

/// <summary>A fact that is reported as skipped, with the command that fixes it, when its tool is not installed. It never passes without running the tool.</summary>
internal sealed class ToolFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> NpmProblem = new(() => ProbeNpm());
    private static readonly Lazy<string?> CSharpierProblem = new(() => ProbeCSharpier());

    public ToolFactAttribute(params Tool[] tools)
    {
        Skip = tools
            .Select(tool =>
                tool switch
                {
                    Tool.Npm => NpmProblem.Value,
                    Tool.CSharpier => CSharpierProblem.Value,
                    _ => throw new ArgumentOutOfRangeException(nameof(tools)),
                }
            )
            .FirstOrDefault(problem => problem is not null);
    }

    private static string? ProbeNpm()
    {
        var packages = Path.Combine(ExampleCopy.Source, "target/web", "node_modules");
        if (
            !Directory.Exists(Path.Combine(packages, "prettier"))
            || !Directory.Exists(Path.Combine(packages, "eslint"))
            || !Directory.Exists(Path.Combine(packages, "typescript"))
        )
            return "npm packages are not restored: run `npm ci` in examples/KitchenSink/target/web.";
        return Run("node", ["--version"], ExampleCopy.Source) ? null : "node is not on the PATH (see examples/KitchenSink/README.md).";
    }

    private static string? ProbeCSharpier() =>
        Run("dotnet", ["tool", "run", "csharpier", "--", "--version"], ExampleCopy.Source)
            ? null
            : "CSharpier is not restored: run `dotnet tool restore` in examples/KitchenSink.";

    private static bool Run(string executable, string[] arguments, string directory)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(startInfo)!;
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            return process.WaitForExit(TimeSpan.FromSeconds(60)) && process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
