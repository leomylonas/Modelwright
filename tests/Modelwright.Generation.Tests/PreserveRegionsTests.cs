using System.Text.Json;
using Modelwright.Core;
using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class PreserveRegionsTests : IDisposable
{
    private const string Output = "out.txt";
    private const string Manifest = ".modelwright/manifest.json";
    private static readonly ProtectedRegionMarkers Markers = new();
    private readonly string root = Directory
        .CreateTempSubdirectory("modelwright-regions-")
        .FullName;
    private readonly WorkspaceSnapshot workspace = new WorkspaceBuilder().Build();

    [Fact]
    public void EnablingAndCustomisingARegionPreservesItsBodyWithoutManifestChurn()
    {
        var generated = "before\n" + Region("body", "default\n") + "after\n";
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        Assert.Equal(generated, Read(Output));
        var manifest = Read(Manifest);
        using var json = JsonDocument.Parse(manifest);
        var entry = Assert.Single(json.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal("preserveRegions", entry.GetProperty("mode").GetString());
        Assert.Equal(
            "sha256:063dc4fc833dff73c113062746091d10d48980be7e0597651cf61dd7569311b8",
            entry.GetProperty("structuralHash").GetString()
        );
        Assert.Equal(
            "sha256:01666ec060466c14b9fa06c613fbac449163f2a2017558fe16526209ab78c6b0",
            entry.GetProperty("regionBaselines").GetProperty("body").GetString()
        );

        var customised =
            "before\n" + Region("body", "  user content\r\n\t\n", enabled: true) + "after\n";
        Write(Output, customised);
        var plan = engine.Plan(workspace);

        Assert.Equal(
            [
                new(Output, GenerationChangeKind.Unchanged),
                new(Manifest, GenerationChangeKind.Unchanged),
            ],
            plan.Changes
        );
        Assert.Empty(plan.Apply());
        Assert.Equal(customised, Read(Output));
        Assert.Equal(manifest, Read(Manifest));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADisabledBodyThatWouldBeDiscardedIsResetWithAWarning(bool disableAfterCustomising)
    {
        var generated = Region("body", "default\n");
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        var manifest = Read(Manifest);
        if (disableAfterCustomising)
        {
            Write(Output, Region("body", "custom\n", enabled: true));
            Assert.Empty(engine.Plan(workspace).Apply());
        }
        var edited = Region("body", "custom\n");
        Write(Output, edited);

        var plan = engine.Plan(workspace);

        Assert.Contains(new GenerationChange(Output, GenerationChangeKind.Update), plan.Changes);
        Assert.Equal(edited, Read(Output));
        var warning = Assert.Single(plan.Apply());
        Assert.Equal(
            ("GEN002", DiagnosticSeverity.Warning, Output, "body"),
            (warning.Code, warning.Severity, warning.Path, warning.Identifier)
        );
        Assert.Equal(generated, Read(Output));
        Assert.Equal(manifest, Read(Manifest));
    }

    [Fact]
    public void UpdatingTheDefaultDoesNotWarnIfTheDisabledBodyIsNotDiscarded()
    {
        var generated = Region("body", "default\n");
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        generated = Region("body", "new default\n");
        Write(Output, generated);

        Assert.Empty(engine.Plan(workspace).Apply());
        Assert.Equal(generated, Read(Output));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void RemovingOrRenamingARegionWarnsOnlyIfItWasEnabled(bool enabled, bool rename)
    {
        var generated = "prefix\n" + Region("old", "default\n", enabled) + "suffix\n";
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        generated = "prefix\n" + (rename ? Region("new", "fresh\n", !enabled) : "") + "suffix\n";

        var diagnostics = engine.Plan(workspace).Apply();

        if (enabled)
        {
            var warning = Assert.Single(diagnostics);
            Assert.Equal(
                ("GEN005", DiagnosticSeverity.Warning, Output, "old"),
                (warning.Code, warning.Severity, warning.Path, warning.Identifier)
            );
        }
        else
        {
            Assert.Empty(diagnostics);
        }
        Assert.Equal(generated, Read(Output));
        using var json = JsonDocument.Parse(Read(Manifest));
        var keys = json
            .RootElement.GetProperty("entries")[0]
            .GetProperty("regionBaselines")
            .EnumerateObject()
            .Select(property => property.Name);
        Assert.Equal(rename ? ["new"] : [], keys);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StaleFilesAreDeletedAndWarnOnlyForEnabledRegions(bool enabled)
    {
        string? generated =
            Region("first", "one\n", enabled)
            + Region("second", "two\n", enabled)
            + Region("disabled", "default\n");
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        generated = null;

        var plan = engine.Plan(workspace);

        Assert.Contains(new GenerationChange(Output, GenerationChangeKind.Delete), plan.Changes);
        Assert.True(File.Exists(Path.Combine(root, Output)));
        var diagnostics = plan.Apply();
        if (enabled)
        {
            var warning = Assert.Single(diagnostics);
            Assert.Equal(
                ("GEN010", DiagnosticSeverity.Warning, Output),
                (warning.Code, warning.Severity, warning.Path)
            );
            Assert.Contains("2 enabled regions", warning.Message);
            Assert.Contains("first", warning.Message);
            Assert.Contains("second", warning.Message);
            Assert.DoesNotContain("disabled", warning.Message);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
        Assert.False(File.Exists(Path.Combine(root, Output)));
        using var json = JsonDocument.Parse(Read(Manifest));
        Assert.Empty(json.RootElement.GetProperty("entries").EnumerateArray());
    }

    [Fact]
    public void MovingAndRestylingRegionsKeepsBodiesByCaseSensitiveIdAndRetainsExistingStates()
    {
        var generated =
            "start\n"
            + Region("z", "original z\n", enabled: true)
            + "middle\n"
            + Region("Z", "original Z\n")
            + "end\n";
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        Write(
            Output,
            "start\n"
                + Region("z", "", enabled: true)
                + "middle\n"
                + Region("Z", "original Z\n")
                + "end\n"
        );
        generated =
            "start\n"
            + Region("Z", "new Z\n", enabled: true, style: ProtectedRegionStyle.Hash)
            + "middle\n"
            + Region("z", "new z\n", style: ProtectedRegionStyle.Xml)
            + "end\n";

        Assert.Empty(engine.Plan(workspace).Apply());

        Assert.Equal(
            "start\n"
                + Region("Z", "new Z\n", style: ProtectedRegionStyle.Hash)
                + "middle\n"
                + Region("z", "", enabled: true, style: ProtectedRegionStyle.Xml)
                + "end\n",
            Read(Output)
        );
        using var json = JsonDocument.Parse(Read(Manifest));
        var keys = json
            .RootElement.GetProperty("entries")[0]
            .GetProperty("regionBaselines")
            .EnumerateObject()
            .Select(property => property.Name);
        Assert.Equal(["Z", "z"], keys);
    }

    [Fact]
    public void ANewTemplateDefaultUpdatesTheBaselineButDoesNotReplaceAnEnabledBody()
    {
        var generated = Region("body", "default\n", enabled: true);
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        var originalManifest = Read(Manifest);
        var edited = Region("body", "custom\n", enabled: true);
        Write(Output, edited);
        generated = Region("body", "abc\n", enabled: true);

        var plan = engine.Plan(workspace);

        Assert.Equal(
            [
                new(Output, GenerationChangeKind.Unchanged),
                new(Manifest, GenerationChangeKind.Update),
            ],
            plan.Changes
        );
        Assert.Empty(plan.Apply());
        Assert.Equal(edited, Read(Output));
        using var before = JsonDocument.Parse(originalManifest);
        using var after = JsonDocument.Parse(Read(Manifest));
        var entry = after.RootElement.GetProperty("entries")[0];
        Assert.Equal(
            before.RootElement.GetProperty("entries")[0].GetProperty("structuralHash").GetString(),
            entry.GetProperty("structuralHash").GetString()
        );
        Assert.Equal(
            "sha256:edeaaff3f1774ad2888673770c6d64097e391bc362d7d6fb34982ddf0efd18cb",
            entry.GetProperty("regionBaselines").GetProperty("body").GetString()
        );

        Write(Output, Region("body", "abc\n"));
        Assert.Empty(engine.Plan(workspace).Apply());
        Assert.Equal(Region("body", "abc\n"), Read(Output));
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void NormalisingLineEndingsDoesNotInvalidateStructureOrDisabledDefaults(string newline)
    {
        var generated =
            Region("enabled", "generated\n", enabled: true) + Region("disabled", "default\n");
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        var manifest = Read(Manifest);
        var custom =
            Region("enabled", "first\nsecond\n", enabled: true) + Region("disabled", "default\n");
        Write(Output, custom.Replace("\n", newline, StringComparison.Ordinal));
        generated = generated.Replace("\n", newline, StringComparison.Ordinal);

        Assert.Empty(engine.Plan(workspace).Apply());

        Assert.Equal(manifest, Read(Manifest));
        Assert.Equal(
            Region("enabled", $"first{newline}second{newline}", enabled: true)
                + Region("disabled", "default\n"),
            Read(Output)
        );
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void EditingMarkerIdsOrGeneratedTextBlocksBothRegenerationAndStaleDeletion(
        bool editId,
        bool stale
    )
    {
        string? generated = "generated\n" + Region("body", "content\n", enabled: true);
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        var manifest = Read(Manifest);
        var mutated = editId
            ? "generated\n" + Region("renamed", "content\n", enabled: true)
            : "edited structure\n" + Region("body", "content\n", enabled: true);
        Write(Output, mutated);
        if (stale)
            generated = null;

        var plan = engine.Plan(workspace);
        var error = Assert.Single(plan.Apply());

        Assert.Equal(
            ("GEN001", DiagnosticSeverity.Error, Output),
            (error.Code, error.Severity, error.Path)
        );
        Assert.Equal(mutated, Read(Output));
        Assert.Equal(manifest, Read(Manifest));
    }

    [Fact]
    public void SwitchingToOverwriteWarnsBeforeDiscardingAnEnabledRegion()
    {
        var preserve = CreateEngine(() => Region("body", "default\n", enabled: true));
        Assert.Empty(preserve.Plan(workspace).Apply());
        var edited = Region("body", "custom\n", enabled: true);
        Write(Output, edited);
        var overwrite = new GenerationEngine(
            new(Manifest),
            defaultRoot: root
        ).RegisterTransformation("models", (_, output) => output.Emit(Output, "replacement\n"));

        var plan = overwrite.Plan(workspace);
        Assert.Equal(edited, Read(Output));
        var warning = Assert.Single(plan.Apply());

        Assert.Equal(
            ("GEN005", DiagnosticSeverity.Warning, Output, "body"),
            (warning.Code, warning.Severity, warning.Path, warning.Identifier)
        );
        Assert.Equal("replacement\n", Read(Output));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MalformedMarkersBlockPlanningInBothExistingAndCandidateText(bool existing)
    {
        const string malformed = "// <protected id=\"body\" enabled=\"invalid\">\n";
        var generated = Region("body", "default\n");
        var engine = CreateEngine(() => generated);
        Assert.Empty(engine.Plan(workspace).Apply());
        var manifest = Read(Manifest);
        if (existing)
            Write(Output, malformed);
        else
            generated = malformed;

        var error = Assert.Single(engine.Plan(workspace).Apply());

        Assert.Equal(
            ("GEN003", DiagnosticSeverity.Error, Output),
            (error.Code, error.Severity, error.Path)
        );
        Assert.Equal(existing ? malformed : Region("body", "default\n"), Read(Output));
        Assert.Equal(manifest, Read(Manifest));
    }

    private GenerationEngine CreateEngine(Func<string?> render) =>
        new GenerationEngine(new(Manifest), defaultRoot: root).RegisterTransformation(
            "models",
            (_, output) =>
            {
                if (render() is { } text)
                    output.Emit(Output, text, GenerationMode.PreserveRegions);
            }
        );

    private static string Region(
        string id,
        string body,
        bool enabled = false,
        ProtectedRegionStyle style = ProtectedRegionStyle.Line
    ) => $"{Markers.Open(id, enabled, style)}\n{body}{Markers.Close(id, style)}\n";

    private string Read(string path) => File.ReadAllText(Path.Combine(root, path));

    private void Write(string path, string content) =>
        File.WriteAllText(Path.Combine(root, path), content);

    public void Dispose() => Directory.Delete(root, recursive: true);
}
