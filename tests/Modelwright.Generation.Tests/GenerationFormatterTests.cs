using System.Text.Json;
using Modelwright.Core;
using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class GenerationFormatterTests : IDisposable
{
    private const string Output = "out.txt";
    private const string Manifest = ".modelwright/manifest.json";
    private static readonly ProtectedRegionMarkers Markers = new();
    private readonly string root = Directory
        .CreateTempSubdirectory("modelwright-formatters-")
        .FullName;
    private readonly WorkspaceSnapshot workspace = new WorkspaceBuilder().Build();

    [Fact]
    public async Task FormattersRunInRegistrationOrderWithinEachStageAndPlanningDoesNotWrite()
    {
        var generated =
            Region("body", "default\n", enabled: true) + Region("disabled", "default\n");
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        var edited = Region("body", "  user\r\n", enabled: true) + Region("disabled", "default\n");
        File.WriteAllText(Path.Combine(root, Output), edited);
        var oldManifest = Read(Manifest);

        engine
            .RegisterFormatter(Replace("default", "before-1"), FormatterStage.BeforeMerge)
            .RegisterFormatter(Replace("before-2", "after-1"))
            .RegisterFormatter(Replace("before-1", "before-2"), FormatterStage.BeforeMerge)
            .RegisterFormatter(Replace("after-1", "after-2"))
            .RegisterFormatter(new TestFormatter(text => text + "unexpected\n", ".json"));

        var plan = await engine.PlanAsync(workspace);

        Assert.Equal(edited, Read(Output));
        Assert.Equal(oldManifest, Read(Manifest));
        Assert.Empty(plan.Apply());
        Assert.Equal(
            Region("body", "  user\r\n", enabled: true) + Region("disabled", "after-2\n"),
            Read(Output)
        );
    }

    [Fact]
    public async Task ContextSensitiveFormattingUsesFinalDisabledBodiesAndTemplateEnabledBaselines()
    {
        var generated =
            "header default\n"
            + Region("enabled", "template\n", enabled: true)
            + Region("disabled", "default\n");
        var engine = CreateEngine(() => generated)
            .RegisterFormatter(Replace("template", "abc"), FormatterStage.BeforeMerge)
            .RegisterFormatter(
                new TestFormatter(
                    text =>
                        text.Contains("user directive", StringComparison.Ordinal)
                            ? text.Replace("default", "custom", StringComparison.Ordinal)
                                .Replace(
                                    "  user directive",
                                    "user directive",
                                    StringComparison.Ordinal
                                )
                            : text,
                    ".txt"
                )
            );
        Assert.Empty((await engine.PlanAsync(workspace)).Apply());
        File.WriteAllText(
            Path.Combine(root, Output),
            "header default\n"
                + Region("enabled", "  user directive\n", enabled: true)
                + Region("disabled", "default\n")
        );

        Assert.Empty((await engine.PlanAsync(workspace)).Apply());

        Assert.Equal(
            "header custom\n"
                + Region("enabled", "user directive\n", enabled: true)
                + Region("disabled", "custom\n"),
            Read(Output)
        );
        Assert.Empty(
            new GenerationOwnershipValidator(new(Manifest), defaultRoot: root)
                .ValidateOwnership()
                .Diagnostics
        );
        using var manifest = JsonDocument.Parse(Read(Manifest));
        var entry = manifest.RootElement.GetProperty("entries")[0];
        Assert.Equal(
            "sha256:e6f0de860a8930194986b6a9fccde313f672cd4a4e5a2de3d9634ddbf590c57b",
            entry.GetProperty("structuralHash").GetString()
        );
        var baselines = entry.GetProperty("regionBaselines");
        Assert.Equal(
            "sha256:edeaaff3f1774ad2888673770c6d64097e391bc362d7d6fb34982ddf0efd18cb",
            baselines.GetProperty("enabled").GetString()
        );
        Assert.Equal(
            "sha256:c95b74032c438c7a91af14ef1af75c773ccd775ad81bf98a2a1fbdd1d75ea38d",
            baselines.GetProperty("disabled").GetString()
        );
        var repeat = await engine.PlanAsync(workspace);
        Assert.Empty(repeat.Diagnostics);
        Assert.Equal(
            [
                new(Output, GenerationChangeKind.Unchanged),
                new(Manifest, GenerationChangeKind.Unchanged),
            ],
            repeat.Changes
        );
    }

    [Theory]
    [InlineData(FormatterStage.BeforeMerge, "corrupt")]
    [InlineData(FormatterStage.AfterMerge, "remove")]
    [InlineData(FormatterStage.AfterMerge, "reorder")]
    [InlineData(FormatterStage.BeforeMerge, "state")]
    [InlineData(FormatterStage.AfterMerge, "introduce")]
    public async Task AFormatterCannotChangeProtectedRegionMarkers(
        FormatterStage stage,
        string edit
    )
    {
        var first = Region("first", "one\n");
        var second = Region("second", "two\n");
        var generated = first + second;
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        var manifest = Read(Manifest);
        var changed = edit switch
        {
            "corrupt" => generated.Replace("\"false\"", "\"ambiguous\"", StringComparison.Ordinal),
            "remove" => second,
            "reorder" => second + first,
            "state" => Region("first", "one\n", enabled: true) + second,
            "introduce" => generated + Region("extra", "three\n"),
            _ => throw new ArgumentOutOfRangeException(nameof(edit)),
        };
        engine.RegisterFormatter(new TestFormatter(_ => changed, ".txt"), stage);
        engine.RegisterFormatter(new TestFormatter(_ => generated, ".txt"), stage);

        var diagnostic = AssertFormatterFailure(await engine.PlanAsync(workspace));

        Assert.Contains(stage.ToString(), diagnostic.Message);
        Assert.Equal(generated, Read(Output));
        Assert.Equal(manifest, Read(Manifest));
    }

    [Fact]
    public async Task CancellationWhileFormattingRejectsTheEntirePlan()
    {
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var engine = CreateEngine(() => "text\n").RegisterFormatter(new BlockingFormatter(entered));
        var pending = engine.PlanAsync(workspace, cancellationToken: cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        var diagnostic = AssertFormatterFailure(await pending);

        Assert.Contains("canceled", diagnostic.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact]
    public async Task CreateOnlyFilesAreFormattedOnInitialCreationWithoutInterpretingMarkerText()
    {
        const string scaffold = "// <protected id=\"ordinary-text\">\n";
        var skipExisting = false;
        var engine = new GenerationEngine(new(Manifest), defaultRoot: root)
            .RegisterTransformation("test", (_, output) =>
                output.Emit(Output, scaffold, GenerationMode.CreateOnly)
            )
            .RegisterFormatter(Replace("ordinary-text", "before"), FormatterStage.BeforeMerge)
            .RegisterFormatter(
                new TestFormatter(
                    text =>
                        skipExisting
                            ? throw new InvalidOperationException(
                                "Existing files must not be formatted."
                            )
                            : text.Replace("before", "after", StringComparison.Ordinal),
                    ".txt"
                )
            );

        Assert.Empty((await engine.PlanAsync(workspace)).Apply());
        Assert.Equal("// <protected id=\"after\">\n", Read(Output));
        var manifest = Read(Manifest);
        File.WriteAllText(Path.Combine(root, Output), "user-owned content\n");
        skipExisting = true;

        var plan = await engine.PlanAsync(workspace);

        Assert.Empty(plan.Apply());
        Assert.Equal(
            [
                new(Output, GenerationChangeKind.Unchanged),
                new(Manifest, GenerationChangeKind.Unchanged),
            ],
            plan.Changes
        );
        Assert.Equal("user-owned content\n", Read(Output));
        Assert.Equal(manifest, Read(Manifest));
    }

    [Fact]
    public async Task ExternalFormatterEditsOnlyAStagedCandidateUsingItsConfiguredWorkingDirectory()
    {
        const string workingDirectory = "tool config";
        Directory.CreateDirectory(Path.Combine(root, workingDirectory));
        File.WriteAllText(Path.Combine(root, workingDirectory, "config.txt"), "formatted");
        var (executable, args) = CreateTool(
            """
            test "$2" = "literal value" || exit 1
            test "${1##*.}" = "txt" || exit 2
            printf '%s\n%s\n' "$(cat config.txt)" "$1" >> "$1"
            """,
            """
            param([string]$candidate, [string]$literal)
            if ($literal -ne 'literal value' -or [IO.Path]::GetExtension($candidate) -ne '.txt') { exit 1 }
            $config = [IO.File]::ReadAllText((Join-Path (Get-Location) 'config.txt'))
            [IO.File]::AppendAllText($candidate, "$config`n$candidate`n")
            """
        );
        var engine = CreateEngine(() => "content\n")
            .RegisterFormatter(
                new ExternalProcessFormatter(
                    executable,
                    [.. args, ExternalProcessFormatter.CandidatePlaceholder, "literal value"],
                    pathPattern: "**/*.txt",
                    workingDirectory: workingDirectory
                )
            );

        var plan = await engine.PlanAsync(workspace);

        Assert.False(File.Exists(Path.Combine(root, Output)));
        Assert.False(File.Exists(Path.Combine(root, Manifest)));
        Assert.Empty(plan.Apply());
        var lines = File.ReadAllLines(Path.Combine(root, Output));
        Assert.Equal(["content", "formatted"], lines[..2]);
        var stagedPath = lines[2];
        Assert.NotEqual(Path.Combine(root, Output), stagedPath);
        Assert.False(Directory.Exists(Path.GetDirectoryName(stagedPath)));
    }

    [Theory]
    [InlineData("exit", "exited with code 7")]
    [InlineData("missing", "did not leave the staged candidate")]
    [InlineData("timeout", "timed out")]
    public async Task ExternalFormatterFailuresRejectThePlan(string failure, string message)
    {
        var (shell, powershell) = failure switch
        {
            "exit" => (
                """printf '%s\n' "$1"; printf '%s\n' 'tool error' >&2; exit 7""",
                """param([string]$candidate); Write-Output $candidate; [Console]::Error.WriteLine('tool error'); exit 7"""
            ),
            "missing" => (
                """rm -- "$1" """,
                """param([string]$candidate); [IO.File]::Delete($candidate)"""
            ),
            "timeout" => ("sleep 30", "Start-Sleep -Seconds 30"),
            _ => throw new ArgumentOutOfRangeException(nameof(failure)),
        };
        var (executable, args) = CreateTool(shell, powershell);
        var engine = CreateEngine(() => "text\n")
            .RegisterFormatter(
                new ExternalProcessFormatter(
                    executable,
                    [.. args, ExternalProcessFormatter.CandidatePlaceholder],
                    timeout: failure == "timeout" ? TimeSpan.FromMilliseconds(250) : null
                )
            );

        var diagnostic = AssertFormatterFailure(await engine.PlanAsync(workspace));

        Assert.Contains(message, diagnostic.Message);
        if (failure == "exit")
        {
            var lines = diagnostic.Message.Split(
                '\n',
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
            );
            Assert.Equal("tool error", lines[2]);
            Assert.EndsWith(Output, lines[1]);
            Assert.False(Directory.Exists(Path.GetDirectoryName(lines[1])));
        }
        Assert.False(File.Exists(Path.Combine(root, Output)));
        Assert.False(File.Exists(Path.Combine(root, Manifest)));
    }

    private static Diagnostic AssertFormatterFailure(GenerationPlan plan)
    {
        Assert.False(plan.IsValid);
        Assert.Empty(plan.Changes);
        var diagnostic = Assert.Single(plan.Apply());
        Assert.Equal(
            ("GEN017", DiagnosticSeverity.Error, Output, "test"),
            (diagnostic.Code, diagnostic.Severity, diagnostic.Path, diagnostic.Transformation)
        );
        return diagnostic;
    }

    private (string Executable, string[] Args) CreateTool(string shell, string powershell)
    {
        var script = Path.Combine(root, OperatingSystem.IsWindows() ? "tool.ps1" : "tool.sh");
        File.WriteAllText(script, OperatingSystem.IsWindows() ? powershell : shell);
        return OperatingSystem.IsWindows()
            ? (
                "powershell.exe",
                ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script]
            )
            : ("/bin/sh", [script]);
    }

    private GenerationEngine CreateEngine(Func<string> render) =>
        new GenerationEngine(new(Manifest), defaultRoot: root).RegisterTransformation(
            "test",
            (_, output) => output.Emit(Output, render, GenerationMode.PreserveRegions)
        );

    private static TestFormatter Replace(string from, string to) =>
        new(text => text.Replace(from, to, StringComparison.Ordinal), ".txt");

    private static string Region(string id, string body, bool enabled = false) =>
        $"{Markers.Open(id, enabled)}\n{body}{Markers.Close(id)}\n";

    private string Read(string path) => File.ReadAllText(Path.Combine(root, path));

    public void Dispose() => Directory.Delete(root, recursive: true);

    private sealed class TestFormatter(Func<string, string> format, string extension)
        : IGenerationFormatter
    {
        public bool AppliesTo(string destinationPath) =>
            Path.GetExtension(destinationPath) == extension;

        public ValueTask<string> FormatAsync(
            string text,
            GenerationFormattingContext context,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(format(text));
    }

    private sealed class BlockingFormatter(TaskCompletionSource entered) : IGenerationFormatter
    {
        public async ValueTask<string> FormatAsync(
            string text,
            GenerationFormattingContext context,
            CancellationToken cancellationToken
        )
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return text;
        }
    }
}
