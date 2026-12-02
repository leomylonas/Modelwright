using System.Text.Json;
using Modelwright.Core;
using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class CreateOnlyTests : IDisposable
{
    private const string Manifest = ".modelwright/manifest.json";
    private const string Output = "scaffold.txt";
    private readonly string root = Directory
        .CreateTempSubdirectory("modelwright-create-only-")
        .FullName;
    private readonly WorkspaceSnapshot workspace = new WorkspaceBuilder().Build();

    [Fact]
    public void ScaffoldIsCreatedOnceAndRemainsUnownedAfterEditsAndRemovalFromThePlan()
    {
        const string scaffold = "// <protected id=\"ordinary-text\">\n";
        var engine = CreateEngine()
            .RegisterTransformation("scaffolding", (_, output) =>
                output.Emit(Output, scaffold, GenerationMode.CreateOnly)
            );
        var initial = engine.Plan(workspace);
        Assert.Contains(new GenerationChange(Output, GenerationChangeKind.Create), initial.Changes);
        Assert.Empty(initial.Apply());
        Assert.Equal(scaffold, File.ReadAllText(Absolute(Output)));
        AssertUnowned();

        byte[] userContent = [0xff, 0x0d, 0x0a];
        File.WriteAllBytes(Absolute(Output), userContent);
        var updated = CreateEngine()
            .RegisterTransformation("scaffolding", (_, output) =>
                output.Emit(
                    Output,
                    () =>
                        throw new InvalidOperationException("Existing scaffolds are not rendered."),
                    GenerationMode.CreateOnly
                )
            );
        var second = updated.Plan(workspace);
        Assert.Contains(
            new GenerationChange(Output, GenerationChangeKind.Unchanged),
            second.Changes
        );
        Assert.Empty(second.Apply());
        Assert.Equal(userContent, File.ReadAllBytes(Absolute(Output)));

        var stale = CreateEngine().Plan(workspace);
        Assert.DoesNotContain(stale.Changes, change => change.Path == Output);
        Assert.Empty(stale.Apply());
        Assert.Equal(userContent, File.ReadAllBytes(Absolute(Output)));
    }

    [Theory]
    [InlineData(GenerationMode.Overwrite, false)]
    [InlineData(GenerationMode.PreserveRegions, false)]
    [InlineData(GenerationMode.PreserveRegions, true)]
    public void SwitchingFromManagedReleasesOwnershipWithoutRewriting(
        GenerationMode mode,
        bool customize
    )
    {
        const string scaffold =
            "// <protected id=\"custom\" enabled=\"false\">\noriginal\n// </protected id=\"custom\">\n";
        var text = mode == GenerationMode.PreserveRegions ? scaffold : "original";
        var managed = CreateEngine()
            .RegisterTransformation("generator", (_, output) => output.Emit(Output, text, mode));
        Assert.Empty(managed.Plan(workspace).Apply());

        if (customize)
            File.WriteAllText(
                Absolute(Output),
                scaffold.Replace("false", "true").Replace("original", "my changes")
            );
        var existing = File.ReadAllBytes(Absolute(Output));

        var createOnly = CreateEngine()
            .RegisterTransformation("scaffolding", (_, output) =>
                output.Emit(
                    Output,
                    "do not render me over the existing file",
                    GenerationMode.CreateOnly
                )
            );
        var release = createOnly.Plan(workspace);
        Assert.Contains(
            new GenerationChange(Output, GenerationChangeKind.Unchanged),
            release.Changes
        );
        Assert.Contains(
            new GenerationChange(Manifest, GenerationChangeKind.Update),
            release.Changes
        );
        var diagnostics = release.Apply();
        if (customize)
        {
            var warning = Assert.Single(diagnostics);
            Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
            Assert.Equal((Output, "custom"), (warning.Path, warning.Identifier));
        }
        else
            Assert.Empty(diagnostics);

        Assert.Equal(existing, File.ReadAllBytes(Absolute(Output)));
        AssertUnowned();
        Assert.Empty(CreateEngine().Plan(workspace).Apply());
        Assert.Equal(existing, File.ReadAllBytes(Absolute(Output)));
    }

    [Theory]
    [InlineData(GenerationMode.Overwrite)]
    [InlineData(GenerationMode.PreserveRegions)]
    public void AScaffoldCannotBecomeManagedWhileTheUnownedFileExists(GenerationMode mode)
    {
        var createOnly = CreateEngine()
            .RegisterTransformation("scaffolding", (_, output) =>
                output.Emit(Output, "scaffold", GenerationMode.CreateOnly)
            );
        Assert.Empty(createOnly.Plan(workspace).Apply());

        var managed = CreateEngine()
            .RegisterTransformation("generator", (_, output) =>
                output.Emit(Output, "replacement", mode)
            );
        var plan = managed.Plan(workspace);
        AssertBlocked(plan, "GEN008", Output);
        Assert.Equal("scaffold", File.ReadAllText(Absolute(Output)));
        AssertUnowned();

        File.Delete(Absolute(Output));
        Assert.Empty(managed.Plan(workspace).Apply());
        Assert.Equal("replacement", File.ReadAllText(Absolute(Output)));
    }

    [Theory]
    [InlineData(GenerationMode.Overwrite, GenerationMode.CreateOnly)]
    [InlineData(GenerationMode.CreateOnly, GenerationMode.PreserveRegions)]
    public void ManagedAndCreateOnlyEmissionsCannotShareACanonicalPath(
        GenerationMode first,
        GenerationMode second
    )
    {
        var engine = CreateEngine()
            .RegisterTransformation("first", (_, output) =>
                output.Emit(@"nested\scaffold.txt", "one", first)
            )
            .RegisterTransformation("second", (_, output) =>
                output.Emit("nested/scaffold.txt", "two", second)
            );

        AssertBlocked(engine.Plan(workspace), "GEN007", "nested/scaffold.txt");
        Assert.False(Directory.Exists(Absolute("nested")));
        Assert.False(File.Exists(Absolute(Manifest)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreateOnlyCannotTargetAProtectedModelInput(bool present)
    {
        var options = new GenerationPathOptions(Manifest) { ModelPatterns = ["*.txt"] };
        var engine = new GenerationEngine(options, defaultRoot: root).RegisterTransformation(
            "scaffolding",
            (_, output) => output.Emit(Output, "scaffold", GenerationMode.CreateOnly)
        );
        if (present)
            File.WriteAllText(Absolute(Output), "model input");

        AssertBlocked(engine.Plan(workspace), "GEN011", Output);
        if (present)
            Assert.Equal("model input", File.ReadAllText(Absolute(Output)));
        else
            Assert.False(File.Exists(Absolute(Output)));
        Assert.False(File.Exists(Absolute(Manifest)));
    }

    [Fact]
    public void ApplyDoesNotOverwriteAFileThatAppearedAfterPlanningACreate()
    {
        var engine = CreateEngine()
            .RegisterTransformation("scaffolding", (_, output) =>
                output.Emit(Output, "scaffold", GenerationMode.CreateOnly)
            );
        var plan = engine.Plan(workspace);
        Assert.Contains(new GenerationChange(Output, GenerationChangeKind.Create), plan.Changes);
        File.WriteAllText(Absolute(Output), "concurrent user content");

        var diagnostic = Assert.Single(plan.Apply());
        Assert.Equal(
            ("GEN015", DiagnosticSeverity.Error, Output),
            (diagnostic.Code, diagnostic.Severity, diagnostic.Path)
        );
        Assert.Equal("concurrent user content", File.ReadAllText(Absolute(Output)));
        Assert.False(File.Exists(Absolute(Manifest)));
    }

    private static void AssertBlocked(GenerationPlan plan, string code, string path)
    {
        Assert.False(plan.IsValid);
        var diagnostic = Assert.Single(plan.Apply());
        Assert.Equal(
            (code, DiagnosticSeverity.Error, path),
            (diagnostic.Code, diagnostic.Severity, diagnostic.Path)
        );
    }

    private void AssertUnowned()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Absolute(Manifest)));
        Assert.DoesNotContain(manifest.RootElement.GetProperty("entries").EnumerateArray(), entry =>
            entry.GetProperty("path").GetString() == Output
        );
    }

    private GenerationEngine CreateEngine() =>
        new(new GenerationPathOptions(Manifest), defaultRoot: root);

    private string Absolute(string path) => Path.Combine(root, path);

    public void Dispose() => Directory.Delete(root, recursive: true);
}
