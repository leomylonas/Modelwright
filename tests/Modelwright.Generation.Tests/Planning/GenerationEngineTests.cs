using Modelwright.Core;
using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class GenerationEngineTests : IDisposable
{
    private const string Manifest = ".modelwright/manifest.json";
    private readonly string root = Directory.CreateTempSubdirectory("modelwright-generation-").FullName;

    [Fact]
    public void PlansWithoutWritingAndDoesNotRewriteIdenticalOutputsOrManifest()
    {
        var engine = CreateEngine()
            .RegisterTransformation("models", (_, output) =>
            {
                output.Emit("z.txt", "hello\r\nworld\r");
                output.Emit("a.txt", () => "abc", template: "example");
            });
        var workspace = new WorkspaceBuilder().Build();
        var first = engine.Plan(workspace);

        Assert.True(first.IsValid);
        Assert.False(File.Exists(Absolute(Manifest)));
        Assert.False(File.Exists(Absolute("a.txt")));
        Assert.Contains(new GenerationChange("a.txt", GenerationChangeKind.Create), first.Changes);
        Assert.Empty(first.Apply());
        Assert.Equal("hello\nworld\n", File.ReadAllText(Absolute("z.txt")));
        Assert.Equal("abc", File.ReadAllText(Absolute("a.txt")));
        var manifest = File.ReadAllText(Absolute(Manifest));
        using var json = System.Text.Json.JsonDocument.Parse(manifest);
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
        var entries = json.RootElement.GetProperty("entries").EnumerateArray().ToArray();
        Assert.Equal(["a.txt", "z.txt"], entries.Select(entry => entry.GetProperty("path").GetString()));
        Assert.Equal("overwrite", entries[0].GetProperty("mode").GetString());
        Assert.Equal("models", entries[0].GetProperty("transformation").GetString());
        Assert.Equal("example", entries[0].GetProperty("template").GetString());
        Assert.Equal("sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", entries[0].GetProperty("structuralHash").GetString());
        Assert.Equal("sha256:4a1e67f2fe1d1cc7b31d0ca2ec441da4778203a036a77da10344c85e24ff0f92", entries[1].GetProperty("structuralHash").GetString());

        var paths = new[] { Absolute(Manifest), Absolute("a.txt"), Absolute("z.txt") };
        foreach (var path in paths)
            File.SetLastWriteTimeUtc(path, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var before = paths.Select(File.GetLastWriteTimeUtc).ToArray();
        var second = engine.Plan(workspace);

        Assert.All(second.Changes, change => Assert.Equal(GenerationChangeKind.Unchanged, change.Kind));
        Assert.Empty(second.Apply());
        Assert.Equal(before, paths.Select(File.GetLastWriteTimeUtc));
        Assert.Equal(manifest, File.ReadAllText(Absolute(Manifest)));
    }

    [Fact]
    public void UpdatesOwnedOutputsAndDeletesOnlyStaleManagedFiles()
    {
        var keepStale = true;
        var text = "before";
        var engine = CreateEngine()
            .RegisterTransformation("models", (_, output) =>
            {
                output.Emit("out/current.txt", text);
                if (keepStale)
                {
                    output.Emit("out/stale.txt", "stale");
                    output.Emit("out/already-missing.txt", "missing");
                }
            });
        var workspace = new WorkspaceBuilder().Build();
        Assert.Empty(engine.Plan(workspace).Apply());
        File.Delete(Absolute("out/already-missing.txt"));
        File.WriteAllText(Absolute("out/unowned.txt"), "user content");
        keepStale = false;
        text = "after";

        var plan = engine.Plan(workspace);
        Assert.True(plan.IsValid);
        Assert.Equal(
            [
                new("out/current.txt", GenerationChangeKind.Update),
                new("out/stale.txt", GenerationChangeKind.Delete),
                new(Manifest, GenerationChangeKind.Update),
            ],
            plan.Changes
        );
        Assert.Equal("before", File.ReadAllText(Absolute("out/current.txt")));
        Assert.True(File.Exists(Absolute("out/stale.txt")));
        Assert.Empty(plan.Apply());
        Assert.Equal("after", File.ReadAllText(Absolute("out/current.txt")));
        Assert.False(File.Exists(Absolute("out/stale.txt")));
        Assert.Equal("user content", File.ReadAllText(Absolute("out/unowned.txt")));
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Absolute(Manifest)));
        var entry = Assert.Single(json.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal("out/current.txt", entry.GetProperty("path").GetString());
    }

    [Theory]
    [InlineData(false, "duplicate.txt", "duplicate.txt", "duplicate.txt")]
    [InlineData(true, "duplicate.txt", "duplicate.txt", "duplicate.txt")]
    [InlineData(false, @"out\duplicate.txt", "out/duplicate.txt", "out/duplicate.txt")]
    [InlineData(true, @"out\duplicate.txt", "out/duplicate.txt", "out/duplicate.txt")]
    public void DuplicateDestinationsFromDifferentTransformationsAreRejected(bool reverse, string first, string second, string canonical)
    {
        var engine = CreateEngine();
        void First(WorkspaceSnapshot _, GenerationEmissionContext output)
        {
            output.Emit("a.txt", "nonconflicting");
            output.Emit(first, "one");
        }
        void Second(WorkspaceSnapshot _, GenerationEmissionContext output) => output.Emit(second, "two");
        if (reverse)
            engine.RegisterTransformation("second", Second).RegisterTransformation("first", First);
        else
            engine.RegisterTransformation("first", First).RegisterTransformation("second", Second);

        AssertBlocked(engine.Plan(new WorkspaceBuilder().Build()), "GEN007", canonical);
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact]
    public void ExistingUnownedContentBlocksTheEntirePlanEvenWhenItMatchesTheEmission()
    {
        File.WriteAllText(Absolute("unowned.txt"), "existing");
        var engine = CreateEngine()
            .RegisterTransformation("models", (_, output) =>
            {
                output.Emit("a.txt", "candidate");
                output.Emit("unowned.txt", "existing");
            });

        AssertBlocked(engine.Plan(new WorkspaceBuilder().Build()), "GEN008", "unowned.txt");
        Assert.Equal("existing", File.ReadAllText(Absolute("unowned.txt")));
        Assert.Equal(Absolute("unowned.txt"), Assert.Single(Directory.EnumerateFileSystemEntries(root)));
    }

    [Fact]
    public void AThrowingRendererAbortsAfterAnotherOutputHasRendered()
    {
        var engine = CreateEngine()
            .RegisterTransformation("models", (_, output) =>
            {
                output.Emit("a.txt", () => "candidate");
                output.Emit("z.txt", () => throw new InvalidOperationException("Missing required name"), template: "model-template");
            });

        var diagnostic = AssertBlocked(engine.Plan(new WorkspaceBuilder().Build()), "GEN014", "z.txt");
        Assert.Equal("models", diagnostic.Transformation);
        Assert.Contains("model-template", diagnostic.Message);
        Assert.Contains("Missing required name", diagnostic.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact]
    public void InvalidWorkspaceCannotRenderOrDeletePreviouslyManagedFiles()
    {
        var workspace = new WorkspaceBuilder().Build();
        Assert.Empty(CreateEngine().RegisterTransformation("models", (_, output) => output.Emit("owned.txt", "owned")).Plan(workspace).Apply());
        var before = File.ReadAllBytes(Absolute(Manifest));
        var cycle = new Model();
        cycle.Child = cycle;
        var invalid = new WorkspaceBuilder().AddProgrammaticModel(() => cycle).Build();
        var engine = CreateEngine().RegisterTransformation("must not render", (_, _) => Assert.Fail("Invalid workspace reached a transformation."));

        AssertBlocked(engine.Plan(invalid), "MOD004", null);
        Assert.Equal("owned", File.ReadAllText(Absolute("owned.txt")));
        Assert.Equal(before, File.ReadAllBytes(Absolute(Manifest)));
    }

    [Theory]
    [InlineData("this is not JSON")]
    [InlineData("""{"version":2,"entries":[]}""")]
    [InlineData("""{"version":1,"version":1,"entries":[]}""")]
    [InlineData("""{"version":1,"entries":[{"path":"owned.txt","mode":"overwrite","transformation":"models","structuralHash":"sha256:todo"}]}""")]
    [InlineData(
        """{"version":1,"entries":[{"path":"out\\owned.txt","mode":"overwrite","transformation":"models","structuralHash":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"}]}"""
    )]
    [InlineData(
        """{"version":1,"entries":[{"path":"../outside.txt","mode":"overwrite","transformation":"models","structuralHash":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"}]}"""
    )]
    [InlineData(
        """{"version":1,"entries":[{"path":"owned.txt","mode":"Overwrite","transformation":"models","structuralHash":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"}]}"""
    )]
    [InlineData(
        """{"version":1,"entries":[{"path":"owned.txt","mode":0,"transformation":"models","structuralHash":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"}]}"""
    )]
    public void InvalidManifestsAreNotTreatedAsMissing(string manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Absolute(Manifest))!);
        File.WriteAllText(Absolute(Manifest), manifest);
        var engine = CreateEngine().RegisterTransformation("models", (_, output) => output.Emit("new.txt", "new"));

        AssertBlocked(engine.Plan(new WorkspaceBuilder().Build()), "GEN012", Manifest);
        Assert.False(File.Exists(Absolute("new.txt")));
        Assert.Equal(manifest, File.ReadAllText(Absolute(Manifest)));
    }

    [Fact]
    public void ConflictingPriorManifestEntriesAreRejectedEvenWhenTheirFilesAreMissing()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Absolute(Manifest))!);
        const string entry =
            """{"path":"owned.txt","mode":"overwrite","transformation":"models","structuralHash":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"}""";
        var manifest = $$"""{"version":1,"entries":[{{entry}},{{entry}}]}""";
        File.WriteAllText(Absolute(Manifest), manifest);

        AssertBlocked(CreateEngine().Plan(new WorkspaceBuilder().Build()), "GEN012", Manifest);
        Assert.Equal(manifest, File.ReadAllText(Absolute(Manifest)));
    }

    [Theory]
    [InlineData("// <protected id=\"body\" enabled=\"false\">\nbody\n// </protected id=\"body\">")]
    [InlineData("// <protected id=\"malformed\">")]
    public void OverwriteRejectsBothWellFormedAndMalformedReservedMarkers(string text)
    {
        var engine = CreateEngine().RegisterTransformation("models", (_, output) => output.Emit("out.txt", text));

        AssertBlocked(engine.Plan(new WorkspaceBuilder().Build()), "GEN003", "out.txt");
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact]
    public void StaleManagedFileWithUserEditsIsNotDeleted()
    {
        var workspace = new WorkspaceBuilder().Build();
        var generate = CreateEngine().RegisterTransformation("models", (_, output) => output.Emit("stale.txt", "generated"));
        Assert.Empty(generate.Plan(workspace).Apply());
        var manifestBefore = File.ReadAllBytes(Absolute(Manifest));
        File.WriteAllText(Absolute("stale.txt"), "user edits");

        AssertBlocked(CreateEngine().Plan(workspace), "GEN001", "stale.txt");
        Assert.Equal("user edits", File.ReadAllText(Absolute("stale.txt")));
        Assert.Equal(manifestBefore, File.ReadAllBytes(Absolute(Manifest)));
    }

    [Fact]
    public void ApplyDoesNotOverwriteAnUnownedFileThatAppearedAfterPlanning()
    {
        var engine = CreateEngine()
            .RegisterTransformation("models", (_, output) =>
            {
                output.Emit("a.txt", "another candidate");
                output.Emit("z.txt", "candidate");
            });
        var plan = engine.Plan(new WorkspaceBuilder().Build());
        Assert.True(plan.IsValid);
        File.WriteAllText(Absolute("z.txt"), "concurrent user content");

        Assert.Contains(plan.Apply(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Path == "z.txt");
        Assert.Equal("concurrent user content", File.ReadAllText(Absolute("z.txt")));
        Assert.False(File.Exists(Absolute("a.txt")));
        Assert.False(File.Exists(Absolute(Manifest)));
    }

    [Fact]
    public void ApplyReplacesExistingFileInsteadOfTruncatingItsOpenHandle()
    {
        var workspace = new WorkspaceBuilder().Build();
        var text = "old contents";
        var engine = CreateEngine().RegisterTransformation("models", (_, output) => output.Emit("output.txt", text));
        Assert.Empty(engine.Plan(workspace).Apply());
        using var oldHandle = new StreamReader(new FileStream(Absolute("output.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        text = "new contents";

        Assert.Empty(engine.Plan(workspace).Apply());
        Assert.Equal("new contents", File.ReadAllText(Absolute("output.txt")));
        Assert.Equal("old contents", oldHandle.ReadToEnd());
    }

    [Fact]
    public void StagingConflictsAreFoundBeforeAnyWriteWhateverNameTheWriteUses()
    {
        // About 1 in 16 random staging names matches the protected pattern, so any name chosen after preflight would eventually trip it mid-apply.
        for (var attempt = 0; attempt < 150; attempt++)
        {
            var attemptRoot = Directory.CreateTempSubdirectory("modelwright-staging-").FullName;
            try
            {
                var engine = new GenerationEngine(
                    new GenerationPathOptions(Manifest) { ProtectedPaths = ["b/.modelwright-a*.tmp"] },
                    defaultRoot: attemptRoot
                ).RegisterTransformation("models", (_, output) =>
                {
                    output.Emit("a/first.txt", "first");
                    output.Emit("b/second.txt", "second");
                });

                var diagnostics = engine.Plan(new WorkspaceBuilder().Build()).Apply();

                if (diagnostics.Count != 0)
                    Assert.False(File.Exists(Path.Combine(attemptRoot, "a/first.txt")), "A rejected apply must not have written earlier outputs.");
            }
            finally
            {
                Directory.Delete(attemptRoot, recursive: true);
            }
        }
    }

    private static Diagnostic AssertBlocked(GenerationPlan plan, string code, string? path)
    {
        Assert.False(plan.IsValid);
        var diagnostic = Assert.Single(plan.Apply());
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(path, diagnostic.Path);
        return diagnostic;
    }

    private sealed class Model
    {
        public Model? Child { get; set; }
    }

    private GenerationEngine CreateEngine() => new(new GenerationPathOptions(Manifest), defaultRoot: root) { LineEnding = GenerationLineEnding.Lf };

    private string Absolute(string path) => Path.Combine(root, path);

    public void Dispose() => Directory.Delete(root, recursive: true);
}
