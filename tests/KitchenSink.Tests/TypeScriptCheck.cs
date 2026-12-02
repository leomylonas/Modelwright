using System.Diagnostics;
using Xunit;

namespace KitchenSink.Tests;

/// <summary>Runs the TypeScript compiler on the web project of an example copy, using the packages restored in the committed example.</summary>
internal static class TypeScriptCheck
{
    public static void AssertPasses(ExampleCopy copy)
    {
        var modules = Path.Combine(ExampleCopy.Source, "web", "node_modules").Replace('\\', '/');
        // The copy has no node_modules, so point module and type resolution at the restored packages instead of copying 67 MB.
        copy.Write(
            "web/tsconfig.json",
            $$"""
            {
              "compilerOptions": {
                "target": "ES2022", "lib": ["ES2022", "DOM"], "module": "ESNext", "moduleResolution": "Bundler",
                "jsx": "react-jsx", "strict": true, "noEmit": true, "noUnusedLocals": true, "noFallthroughCasesInSwitch": true,
                "skipLibCheck": true, "forceConsistentCasingInFileNames": true,
                "baseUrl": ".", "typeRoots": ["{{modules}}/@types"],
                "paths": { "*": ["{{modules}}/@types/*", "{{modules}}/*"] }
              },
              "include": ["src"]
            }
            """
        );
        var startInfo = new ProcessStartInfo("node")
        {
            WorkingDirectory = copy.Path_("web"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (
            var argument in new[]
            {
                Path.Combine(ExampleCopy.Source, "web", "node_modules", "typescript", "bin", "tsc"),
                "-p",
                ".",
            }
        )
            startInfo.ArgumentList.Add(argument);
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(TimeSpan.FromSeconds(120)), "tsc timed out");
        Assert.True(process.ExitCode == 0, $"tsc reported errors:\n{output.Result}{error.Result}");
    }
}
