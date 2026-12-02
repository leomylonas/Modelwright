using System.Text.Json;
using Modelwright.Core;
using Modelwright.Yaml;
using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class DryRunCheckTests : IDisposable
{
    private const string Manifest = ".modelwright/manifest.json";
    private const string Schema = "schemas/doc.schema.json";
    private readonly string root = Directory.CreateTempSubdirectory("modelwright-check-").FullName;
    private readonly WorkspaceSnapshot workspace = new WorkspaceBuilder().Build();

    [Fact]
    public void DryRunListsEveryOperationAndWarningWithoutWriting()
    {
        var generation = 1;
        var engine = new GenerationEngine(
            new GenerationPathOptions(Manifest),
            root
        ).RegisterTransformation("operations", (_, output) =>
        {
            output.Emit("kept.txt", "kept");
            output.Emit("updated.txt", generation == 1 ? "v1" : "v2");
            if (generation == 1)
            {
                output.Emit("moved/old.txt", "moved", stableId: "move");
                output.Emit("custom/stale.txt", Region("body"), GenerationMode.PreserveRegions);
            }
            else
            {
                output.Emit("moved/new.txt", "moved", stableId: "move");
                output.Emit("new.txt", "created");
            }
        });
        Assert.Empty(engine.Plan(workspace).Apply());
        Enable("custom/stale.txt");
        generation = 2;
        var before = Snapshot();

        var plan = engine.Plan(workspace);

        Assert.True(plan.IsValid);
        Assert.Equal(
            new HashSet<GenerationChange>
            {
                new("kept.txt", GenerationChangeKind.Unchanged),
                new("moved/new.txt", GenerationChangeKind.Move) { PreviousPath = "moved/old.txt" },
                new("new.txt", GenerationChangeKind.Create),
                new("updated.txt", GenerationChangeKind.Update),
                new("custom/stale.txt", GenerationChangeKind.Delete),
                new("moved/old.txt", GenerationChangeKind.Delete),
                new(Manifest, GenerationChangeKind.Update),
            },
            plan.Changes.ToHashSet()
        );
        Assert.Contains(plan.Diagnostics, diagnostic =>
            diagnostic
                is {
                    Code: "GEN010",
                    Severity: DiagnosticSeverity.Warning,
                    Path: "custom/stale.txt"
                }
        );
        Assert.Equal(before.Keys.Order(), Snapshot().Keys.Order());
        Assert.All(before, pair => Assert.Equal(pair.Value, Snapshot()[pair.Key]));
    }

    [Fact]
    public void CheckPassesWhenCurrentAndWithOnlyEnabledBodyEdits()
    {
        var engine = RegionEngine();
        Assert.Empty(engine.Plan(workspace).Apply());
        Assert.True(
            engine
                .Plan(workspace)
                .Check()
                .All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error)
        );

        Enable("regions.txt", body: "custom business logic");

        Assert.DoesNotContain(engine.Plan(workspace).Check(), diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error
        );
        Assert.Contains("custom business logic", File.ReadAllText(Absolute("regions.txt")));
    }

    [Fact]
    public void CheckFailsForAModifiedDisabledBody()
    {
        var engine = RegionEngine();
        Assert.Empty(engine.Plan(workspace).Apply());
        File.WriteAllText(
            Absolute("regions.txt"),
            File.ReadAllText(Absolute("regions.txt")).Replace("default", "drifted")
        );
        var plan = engine.Plan(workspace);

        Assert.True(plan.IsValid);
        Assert.Contains(plan.Check(), diagnostic =>
            diagnostic
                is { Code: "GEN009", Severity: DiagnosticSeverity.Error, Path: "regions.txt" }
        );
    }

    [Fact]
    public void CheckFailsForMissingStaleSchemaAndManifestDifferences()
    {
        var text = "one";
        var schema = "{}\n";
        var engine = CreateEngine(new GenerationPathOptions(Manifest) { SchemaPaths = [Schema] })
            .RegisterSchema(Schema, () => schema)
            .RegisterTransformation("models", (_, output) => output.Emit("out.txt", () => text));
        Assert.Empty(engine.Plan(workspace).Apply());
        Assert.DoesNotContain(engine.Plan(workspace).Check(), diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error
        );

        File.Delete(Absolute("out.txt"));
        AssertStale(engine, "out.txt");
        File.WriteAllText(Absolute("out.txt"), "one");

        text = "two";
        AssertStale(engine, "out.txt", Manifest);
        text = "one";

        schema = "{ }\n";
        AssertStale(engine, Schema, Manifest);
        schema = "{}\n";

        File.AppendAllText(Absolute(Manifest), "\n");
        AssertStale(engine, Manifest);
    }

    [Fact]
    public void CheckFailsForStaleOutputsAndMovesAndOwnershipErrors()
    {
        var path = "old.txt";
        var engine = CreateEngine(new GenerationPathOptions(Manifest))
            .RegisterTransformation("models", (_, output) =>
                output.Emit(path, "text", stableId: "id")
            );
        Assert.Empty(engine.Plan(workspace).Apply());
        path = "new.txt";
        Assert.Contains(engine.Plan(workspace).Check(), diagnostic =>
            diagnostic is { Code: "GEN009", Path: "old.txt" }
        );
        File.WriteAllText(Absolute("old.txt"), "edited structure");

        var check = engine.Plan(workspace).Check();
        Assert.Contains(check, diagnostic =>
            diagnostic is { Code: "GEN001", Severity: DiagnosticSeverity.Error }
        );
        Assert.DoesNotContain(check, diagnostic => diagnostic.Code == "GEN009");
    }

    [Fact]
    public void SchemaCandidatesAreManagedAndUnchangedSchemasAreNotRewritten()
    {
        var schema = "{ \"a\": 1 }\r\n";
        var engine = SchemaEngine(() => schema)
            .RegisterTransformation("models", (_, output) => output.Emit("out.txt", "x"));
        var first = engine.Plan(workspace);

        Assert.Contains(new GenerationChange(Schema, GenerationChangeKind.Create), first.Changes);
        Assert.Empty(first.Apply());
        Assert.Equal("{ \"a\": 1 }\n", File.ReadAllText(Absolute(Schema)));
        using (var json = JsonDocument.Parse(File.ReadAllText(Absolute(Manifest))))
            Assert.Contains(json.RootElement.GetProperty("entries").EnumerateArray(), entry =>
                entry.GetProperty("path").GetString() == Schema
            );

        File.SetLastWriteTimeUtc(
            Absolute(Schema),
            new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        );
        var second = engine.Plan(workspace);
        Assert.All(second.Changes, change =>
            Assert.Equal(GenerationChangeKind.Unchanged, change.Kind)
        );
        Assert.Empty(second.Apply());
        Assert.Equal(
            new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            File.GetLastWriteTimeUtc(Absolute(Schema))
        );

        schema = "{ \"a\": 2 }\n";
        Assert.Contains(
            new GenerationChange(Schema, GenerationChangeKind.Update),
            engine.Plan(workspace).Changes
        );
    }

    [Fact]
    public void SchemaOwnershipIsValidatedByTheStandaloneValidator()
    {
        var options = new GenerationPathOptions(Manifest) { SchemaPaths = [Schema] };
        Assert.Empty(SchemaEngine(() => "{}\n").Plan(workspace).Apply());

        Assert.True(new GenerationOwnershipValidator(options, root).ValidateOwnership().IsValid);
        File.WriteAllText(Absolute(Schema), "hand edited");
        Assert.Contains(
            new GenerationOwnershipValidator(options, root).ValidateOwnership().Diagnostics,
            diagnostic => diagnostic.Code == "GEN001"
        );
    }

    [Fact]
    public void RemovedSchemaRegistrationIsStaleCleanedUpFromTheTrackedManifest()
    {
        Assert.Empty(SchemaEngine(() => "{}\n").Plan(workspace).Apply());
        var without = CreateEngine(new GenerationPathOptions(Manifest))
            .RegisterTransformation("models", (_, output) => output.Emit("out.txt", "x"));

        var plan = without.Plan(workspace);
        Assert.Contains(new GenerationChange(Schema, GenerationChangeKind.Delete), plan.Changes);
        Assert.Contains(plan.Check(), diagnostic => diagnostic is { Code: "GEN009", Path: Schema });
        Assert.Empty(plan.Apply());
        Assert.False(File.Exists(Absolute(Schema)));
        using var json = JsonDocument.Parse(File.ReadAllText(Absolute(Manifest)));
        Assert.DoesNotContain(json.RootElement.GetProperty("entries").EnumerateArray(), entry =>
            entry.GetProperty("path").GetString() == Schema
        );
    }

    [Fact]
    public void FirstUseAdoptsAnIdenticalSchemaButNeverClobbersAnUnrelatedOne()
    {
        Directory.CreateDirectory(Absolute("schemas"));
        File.WriteAllText(Absolute(Schema), "{}\n");
        var plan = SchemaEngine(() => "{}\n").Plan(workspace);
        Assert.True(plan.IsValid);
        Assert.Contains(new GenerationChange(Schema, GenerationChangeKind.Unchanged), plan.Changes);
        Assert.Contains(plan.Check(), diagnostic =>
            diagnostic is { Code: "GEN009", Path: Manifest }
        );
        Assert.Empty(plan.Apply());
        Assert.True(
            new GenerationOwnershipValidator(new(Manifest) { SchemaPaths = [Schema] }, root)
                .ValidateOwnership()
                .IsValid
        );

        File.Delete(Absolute(Manifest));
        File.WriteAllText(Absolute(Schema), "unrelated\n");
        var blocked = SchemaEngine(() => "{}\n").Plan(workspace);
        Assert.False(blocked.IsValid);
        Assert.Contains(blocked.Diagnostics, diagnostic =>
            diagnostic is { Code: "GEN008", Path: Schema }
        );
        Assert.Equal("unrelated\n", File.ReadAllText(Absolute(Schema)));
    }

    [Fact]
    public void SchemaAndManifestCollisionsWithOutputsAndInputsAreErrors()
    {
        static void AssertError(GenerationPlan plan, string code, string path)
        {
            Assert.False(plan.IsValid);
            Assert.Contains(plan.Diagnostics, diagnostic =>
                diagnostic.Code == code
                && diagnostic.Severity == DiagnosticSeverity.Error
                && diagnostic.Path == path
            );
        }

        AssertError(
            SchemaEngine(() => "{}\n")
                .RegisterTransformation("t", (_, o) => o.Emit(Schema, "x"))
                .Plan(workspace),
            "GEN011",
            Schema
        );
        AssertError(
            SchemaEngine(() => "{}\n")
                .RegisterTransformation("t", (_, o) => o.Emit(Manifest, "x"))
                .Plan(workspace),
            "GEN011",
            Manifest
        );
        AssertError(
            SchemaEngine(() => "{}\n")
                .RegisterTransformation("t", (_, o) => o.Emit("schemas", "x"))
                .Plan(workspace),
            "GEN011",
            "schemas"
        );

        var input = CreateEngine(
                new GenerationPathOptions(Manifest)
                {
                    SchemaPaths = [Schema],
                    ModelPatterns = ["schemas/*.json"],
                }
            )
            .RegisterSchema(Schema, "{}\n");
        AssertError(input.Plan(workspace), "GEN011", Schema);

        var duplicate = SchemaEngine(() => "{}\n").RegisterSchema(Schema, "{}\n");
        AssertError(duplicate.Plan(workspace), "GEN007", Schema);

        var unregistered = new GenerationEngine(
            new GenerationPathOptions(Manifest),
            root
        ).RegisterSchema("other.json", "{}\n");
        AssertError(unregistered.Plan(workspace), "GEN011", "other.json");
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact]
    public void ConcurrentEditsToOwnedFilesBetweenPlanAndApplyAreDetected()
    {
        var text = "one";
        var engine = CreateEngine(new GenerationPathOptions(Manifest))
            .RegisterTransformation("models", (_, output) => output.Emit("out.txt", () => text));
        Assert.Empty(engine.Plan(workspace).Apply());
        var manifest = File.ReadAllBytes(Absolute(Manifest));
        text = "two";
        var plan = engine.Plan(workspace);
        File.WriteAllText(Absolute("out.txt"), "concurrent edit");

        Assert.Contains(plan.Apply(), diagnostic =>
            diagnostic is { Code: "GEN015", Severity: DiagnosticSeverity.Error, Path: "out.txt" }
        );
        Assert.Equal("concurrent edit", File.ReadAllText(Absolute("out.txt")));
        Assert.Equal(manifest, File.ReadAllBytes(Absolute(Manifest)));
    }

    [Fact]
    public void ConcurrentSchemaEditBetweenPlanAndApplyIsDetected()
    {
        var schema = "{}\n";
        var engine = SchemaEngine(() => schema);
        Assert.Empty(engine.Plan(workspace).Apply());
        schema = "{ }\n";
        var plan = engine.Plan(workspace);
        File.WriteAllText(Absolute(Schema), "concurrent");

        Assert.Contains(plan.Apply(), diagnostic => diagnostic is { Code: "GEN015", Path: Schema });
        Assert.Equal("concurrent", File.ReadAllText(Absolute(Schema)));
    }

    [SkippableOnPlatformFact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void InjectedIoFailureIsNotSuccessAndDoesNotAdvanceTheManifest()
    {
        var text = "one";
        var engine = CreateEngine(new GenerationPathOptions(Manifest))
            .RegisterTransformation("models", (_, output) =>
            {
                output.Emit("a/out.txt", () => text);
                output.Emit("b/out.txt", () => text);
            });
        Assert.Empty(engine.Plan(workspace).Apply());
        var manifest = File.ReadAllBytes(Absolute(Manifest));
        text = "two";
        var plan = engine.Plan(workspace);
        var directory = Absolute("b");
        var mode = File.GetUnixFileMode(directory);
        File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var result = plan.Apply();
            Assert.Contains(result, diagnostic =>
                diagnostic
                    is { Code: "GEN013", Severity: DiagnosticSeverity.Error, Path: "b/out.txt" }
            );
        }
        finally
        {
            File.SetUnixFileMode(directory, mode);
        }

        Assert.Equal("two", File.ReadAllText(Absolute("a/out.txt")));
        Assert.Equal("one", File.ReadAllText(Absolute("b/out.txt")));
        Assert.Equal(manifest, File.ReadAllBytes(Absolute(Manifest)));
        Assert.Empty(Directory.EnumerateFiles(Absolute("b"), ".modelwright-*"));
    }

    [Fact]
    public void FailureLeavesCompletedWritesInPlaceAndSkipsRemainingWrites()
    {
        var engine = CreateEngine(
                new GenerationPathOptions(Manifest) { ProtectedPaths = ["b/.modelwright-*.tmp"] }
            )
            .RegisterTransformation("models", (_, output) =>
            {
                output.Emit("a/deep/out.txt", "one");
                output.Emit("b/out.txt", "one");
                output.Emit("c/out.txt", "one");
            });
        var plan = engine.Plan(workspace);
        Assert.True(plan.IsValid);

        var failure = Assert.Single(plan.Apply());

        Assert.Equal(("GEN011", DiagnosticSeverity.Error), (failure.Code, failure.Severity));
        Assert.StartsWith("b/.modelwright-", failure.Path);
        Assert.Equal("one", File.ReadAllText(Absolute("a/deep/out.txt")));
        Assert.False(File.Exists(Absolute("b/out.txt")));
        Assert.False(File.Exists(Absolute("c/out.txt")));
        Assert.False(File.Exists(Absolute(Manifest)));
    }

    [Fact]
    public void LoadedSnapshotDocumentsAreProtectedWithoutExplicitModelDocuments()
    {
        var builder = new YamlWorkspaceBuilder().RegisterModel<Doc>(
            "models/*.yaml",
            "schemas/doc.json"
        );
        var loaded = builder.Build("models/a.yaml", "name: a");
        Assert.True(loaded.IsValid);
        var emit = new GenerationEngine(
            new GenerationPathOptions(Manifest),
            root
        ).RegisterTransformation("t", (_, output) => output.Emit("models/a.yaml", "overwritten"));

        var plan = emit.Plan(loaded);
        Assert.False(plan.IsValid);
        Assert.Contains(plan.Diagnostics, diagnostic =>
            diagnostic is { Code: "GEN011", Path: "models/a.yaml" }
        );

        var owner = new GenerationEngine(
            new GenerationPathOptions(Manifest),
            root
        ).RegisterTransformation("t", (_, output) =>
            output.Emit("models/a.yaml", "generated earlier")
        );
        Assert.Empty(owner.Plan(new WorkspaceBuilder().Build()).Apply());
        var cleanup = new GenerationEngine(new GenerationPathOptions(Manifest), root).Plan(loaded);
        Assert.False(cleanup.IsValid);
        Assert.Contains(cleanup.Diagnostics, diagnostic =>
            diagnostic is { Code: "GEN011", Path: "models/a.yaml" }
        );
        Assert.Equal("generated earlier", File.ReadAllText(Absolute("models/a.yaml")));
    }

    private sealed class Doc
    {
        public string? Name { get; set; }
    }

    private GenerationEngine RegionEngine() =>
        CreateEngine(new GenerationPathOptions(Manifest))
            .RegisterTransformation("regions", (_, output) =>
                output.Emit("regions.txt", Region("default"), GenerationMode.PreserveRegions)
            );

    private GenerationEngine SchemaEngine(Func<string> schema) =>
        CreateEngine(new GenerationPathOptions(Manifest) { SchemaPaths = [Schema] })
            .RegisterSchema(Schema, schema);

    private GenerationEngine CreateEngine(GenerationPathOptions options) => new(options, root);

    private static string Region(string body) =>
        $"// <protected id=\"body\" enabled=\"false\">\n// {body}\n// </protected id=\"body\">\n";

    private void Enable(string path, string? body = null)
    {
        var text = File.ReadAllText(Absolute(path))
            .Replace("enabled=\"false\"", "enabled=\"true\"");
        if (body is not null)
            text = text.Replace("// default", body).Replace("// body", body);
        File.WriteAllText(Absolute(path), text);
    }

    [Fact]
    public void SchemaOnlyPlanChangesOnlySchemasAndPreservesOtherManifestEntries()
    {
        var engine = SchemaEngine(() => "{ \"v\": 1 }\n")
            .RegisterTransformation("models", (_, output) => output.Emit("out.txt", "x"));
        Assert.Empty(engine.Plan(workspace).Apply());
        File.WriteAllText(Absolute("out.txt"), "edited structure");
        File.Delete(Absolute(Schema));
        var manifest = File.ReadAllText(Absolute(Manifest));

        var plan = engine.PlanSchemas();

        Assert.True(plan.IsValid);
        Assert.Equal(
            [
                new(Schema, GenerationChangeKind.Create),
                new GenerationChange(Manifest, GenerationChangeKind.Unchanged),
            ],
            plan.Changes
        );
        Assert.Empty(plan.Apply());
        Assert.Equal("edited structure", File.ReadAllText(Absolute("out.txt")));
        Assert.Equal(manifest, File.ReadAllText(Absolute(Manifest)));
        Assert.Equal("{ \"v\": 1 }\n", File.ReadAllText(Absolute(Schema)));

        File.Delete(Absolute(Manifest));
        Assert.Empty(engine.PlanSchemas().Apply());
        using var json = JsonDocument.Parse(File.ReadAllText(Absolute(Manifest)));
        Assert.Equal(
            [Schema],
            json.RootElement.GetProperty("entries")
                .EnumerateArray()
                .Select(entry => entry.GetProperty("path").GetString())
        );
    }

    private void AssertStale(GenerationEngine engine, params string[] paths)
    {
        var plan = engine.Plan(workspace);
        Assert.True(plan.IsValid);
        var check = plan.Check();
        Assert.Equal(
            paths.Order(StringComparer.Ordinal),
            check
                .Where(diagnostic =>
                    diagnostic.Code == "GEN009" && diagnostic.Severity == DiagnosticSeverity.Error
                )
                .Select(diagnostic => diagnostic.Path)
                .Order(StringComparer.Ordinal)
        );
    }

    private Dictionary<string, (string Content, DateTime Modified)> Snapshot() =>
        Directory
            .EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(
                path => Path.GetRelativePath(root, path),
                path =>
                    (
                        Convert.ToBase64String(File.ReadAllBytes(path)),
                        File.GetLastWriteTimeUtc(path)
                    )
            );

    private string Absolute(string path) => Path.Combine(root, path);

    public void Dispose() => Directory.Delete(root, recursive: true);
}

public sealed class SkippableOnPlatformFactAttribute : FactAttribute
{
    public SkippableOnPlatformFactAttribute()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
            Skip = "Needs POSIX directory permissions and a non-root user.";
    }
}
