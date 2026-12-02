using System.Text.Json;
using Modelwright.Core;
using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class StableOutputIdentityTests : IDisposable
{
    private const string Manifest = ".modelwright/manifest.json";
    private const string OldPath = "article.txt";
    private const string NewPath = "posts/article.txt";
    private const string StableId = "Article:17 / main";
    private static readonly ProtectedRegionMarkers Markers = new();
    private readonly string root = Directory
        .CreateTempSubdirectory("modelwright-identity-")
        .FullName;
    private readonly WorkspaceSnapshot workspace = new WorkspaceBuilder().Build();

    [Fact]
    public void AStableMovePreservesEnabledContentAndRecordsBothPathsInThePlan()
    {
        Assert.Empty(Plan(output => EmitArticle(output, OldPath, StableId)).Apply());
        var custom = Region("  user content\r\n", enabled: true);
        File.WriteAllText(Absolute(OldPath), custom);
        var manifestBefore = File.ReadAllText(Absolute(Manifest));

        var plan = Plan(output => EmitArticle(output, NewPath, StableId, "new header\n"));

        Assert.True(plan.IsValid);
        Assert.Equal(
            new GenerationChange(NewPath, GenerationChangeKind.Move) { PreviousPath = OldPath },
            plan.Changes[0]
        );
        Assert.Contains(new GenerationChange(OldPath, GenerationChangeKind.Delete), plan.Changes);
        var deletion = Assert.Single(plan.Check(), diagnostic => diagnostic.Path == OldPath);
        Assert.Contains("would be deleted", deletion.Message);
        Assert.DoesNotContain("stale", deletion.Message);
        Assert.Equal(custom, File.ReadAllText(Absolute(OldPath)));
        Assert.False(File.Exists(Absolute(NewPath)));
        Assert.Equal(manifestBefore, File.ReadAllText(Absolute(Manifest)));
        Assert.Empty(plan.Apply());
        Assert.False(File.Exists(Absolute(OldPath)));
        Assert.Equal("new header\n" + custom, File.ReadAllText(Absolute(NewPath)));
        using var manifest = JsonDocument.Parse(File.ReadAllText(Absolute(Manifest)));
        var entry = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal(NewPath, entry.GetProperty("path").GetString());
        Assert.Equal(StableId, entry.GetProperty("stableId").GetString());
    }

    [Fact]
    public void APathOnlyRenameStartsFreshAndWarnsAboutTheStaleEnabledRegion()
    {
        Assert.Empty(Plan(output => EmitArticle(output, OldPath, null)).Apply());
        File.WriteAllText(Absolute(OldPath), Region("custom\n", enabled: true));

        var plan = Plan(output => EmitArticle(output, NewPath, null));

        Assert.Contains(new GenerationChange(NewPath, GenerationChangeKind.Create), plan.Changes);
        Assert.Contains(new GenerationChange(OldPath, GenerationChangeKind.Delete), plan.Changes);
        var warning = Assert.Single(plan.Apply());
        Assert.Equal(
            ("GEN010", DiagnosticSeverity.Warning, OldPath),
            (warning.Code, warning.Severity, warning.Path)
        );
        Assert.Contains("body", warning.Message);
        Assert.False(File.Exists(Absolute(OldPath)));
        Assert.Equal(Region("default\n"), File.ReadAllText(Absolute(NewPath)));
    }

    [Theory]
    [InlineData(null, StableId)]
    [InlineData(StableId, null)]
    public void AddingOrRemovingAnIdAtTheSamePathDoesNotRewriteCustomContent(
        string? previousId,
        string? nextId
    )
    {
        Assert.Empty(Plan(output => EmitArticle(output, OldPath, previousId)).Apply());
        var custom = Region("custom\n", enabled: true);
        File.WriteAllText(Absolute(OldPath), custom);

        var plan = Plan(output => EmitArticle(output, OldPath, nextId));

        Assert.Equal(
            [
                new(OldPath, GenerationChangeKind.Unchanged),
                new(Manifest, GenerationChangeKind.Update),
            ],
            plan.Changes
        );
        Assert.Empty(plan.Apply());
        Assert.Equal(custom, File.ReadAllText(Absolute(OldPath)));
        using var manifest = JsonDocument.Parse(File.ReadAllText(Absolute(Manifest)));
        var entry = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal(nextId is not null, entry.TryGetProperty("stableId", out var property));
        if (nextId is not null)
            Assert.Equal(nextId, property.GetString());
    }

    [Fact]
    public void ReusingTheMoveSourceAsAPathOnlyDestinationDoesNotStealTheMovedContentOrDeleteThatPath()
    {
        Assert.Empty(Plan(output => EmitArticle(output, OldPath, StableId)).Apply());
        var custom = Region("custom\n", enabled: true);
        File.WriteAllText(Absolute(OldPath), custom);

        var plan = Plan(output =>
        {
            EmitArticle(output, OldPath, null, "different article\n");
            EmitArticle(output, NewPath, StableId);
        });

        Assert.Equal(
            [
                new(NewPath, GenerationChangeKind.Move) { PreviousPath = OldPath },
                new(OldPath, GenerationChangeKind.Update),
                new(Manifest, GenerationChangeKind.Update),
            ],
            plan.Changes
        );
        Assert.Empty(plan.Apply());
        Assert.Equal(
            "different article\n" + Region("default\n"),
            File.ReadAllText(Absolute(OldPath))
        );
        Assert.Equal(custom, File.ReadAllText(Absolute(NewPath)));
    }

    [Fact]
    public void AStableMoveRecreatesAMissingSourceWithoutWarning()
    {
        Assert.Empty(Plan(output => EmitArticle(output, OldPath, StableId)).Apply());
        File.Delete(Absolute(OldPath));

        var plan = Plan(output => EmitArticle(output, NewPath, StableId));

        Assert.Equal(
            [
                new(NewPath, GenerationChangeKind.Move) { PreviousPath = OldPath },
                new(Manifest, GenerationChangeKind.Update),
            ],
            plan.Changes
        );
        Assert.Empty(plan.Apply());
        Assert.False(File.Exists(Absolute(OldPath)));
        Assert.Equal(Region("default\n"), File.ReadAllText(Absolute(NewPath)));
    }

    [Fact]
    public void ASourceEditAfterPlanningBlocksTheMoveBeforeWritingItsDestination()
    {
        Assert.Empty(Plan(output => EmitArticle(output, OldPath, StableId)).Apply());
        var manifest = File.ReadAllText(Absolute(Manifest));
        var plan = Plan(output => EmitArticle(output, NewPath, StableId));
        var custom = Region("late edit\n", enabled: true);
        File.WriteAllText(Absolute(OldPath), custom);

        var diagnostic = Assert.Single(plan.Apply());

        Assert.Equal(("GEN015", OldPath), (diagnostic.Code, diagnostic.Path));
        Assert.Equal(custom, File.ReadAllText(Absolute(OldPath)));
        Assert.Equal(manifest, File.ReadAllText(Absolute(Manifest)));
        Assert.False(File.Exists(Absolute(NewPath)));
    }

    [Fact]
    public void AnUnownedDestinationBlocksAMoveAndLeavesBothFilesAlone()
    {
        Assert.Empty(Plan(output => EmitArticle(output, OldPath, StableId)).Apply());
        Directory.CreateDirectory(Path.GetDirectoryName(Absolute(NewPath))!);
        File.WriteAllText(Absolute(NewPath), "handwritten");
        var manifest = File.ReadAllText(Absolute(Manifest));

        var plan = Plan(output => EmitArticle(output, NewPath, StableId));

        AssertBlocked(plan, "GEN008", NewPath);
        Assert.Equal("handwritten", File.ReadAllText(Absolute(NewPath)));
        Assert.Equal(Region("default\n"), File.ReadAllText(Absolute(OldPath)));
        Assert.Equal(manifest, File.ReadAllText(Absolute(Manifest)));
    }

    [Theory]
    [InlineData(null, false, false)]
    [InlineData("other", false, true)]
    [InlineData("other", true, false)]
    public void AStableMoveCannotTakeAnotherPriorOutputsPath(
        string? otherId,
        bool swap,
        bool otherMissing
    )
    {
        Assert.Empty(
            Plan(output =>
                {
                    output.Emit(OldPath, "article", stableId: StableId);
                    output.Emit(NewPath, "other", stableId: otherId);
                })
                .Apply()
        );
        if (otherMissing)
            File.Delete(Absolute(NewPath));
        var manifest = File.ReadAllText(Absolute(Manifest));

        var plan = Plan(output =>
        {
            output.Emit(NewPath, "moved article", stableId: StableId);
            if (swap)
                output.Emit(OldPath, "moved other", stableId: otherId);
        });

        AssertBlocked(plan, "GEN007", swap ? OldPath : NewPath);
        Assert.Equal("article", File.ReadAllText(Absolute(OldPath)));
        if (otherMissing)
            Assert.False(File.Exists(Absolute(NewPath)));
        else
            Assert.Equal("other", File.ReadAllText(Absolute(NewPath)));
        Assert.Equal(manifest, File.ReadAllText(Absolute(Manifest)));
    }

    [Fact]
    public void DifferentExplicitIdsAtTheSamePathAreNotAnOwnershipTransition()
    {
        Assert.Empty(Plan(output => EmitArticle(output, OldPath, StableId)).Apply());
        var custom = Region("custom\n", enabled: true);
        File.WriteAllText(Absolute(OldPath), custom);
        var manifest = File.ReadAllText(Absolute(Manifest));

        var plan = Plan(output => EmitArticle(output, OldPath, StableId.ToLowerInvariant()));

        AssertBlocked(plan, "GEN007", OldPath);
        Assert.Equal(custom, File.ReadAllText(Absolute(OldPath)));
        Assert.Equal(manifest, File.ReadAllText(Absolute(Manifest)));
    }

    [Fact]
    public void DuplicateNewIdsAreRejectedBeforeRendering()
    {
        var plan = Plan(output =>
        {
            output.Emit(
                OldPath,
                () => throw new InvalidOperationException("Should not render."),
                stableId: StableId
            );
            output.Emit(NewPath, "new", stableId: StableId);
        });

        Assert.Equal(StableId, AssertBlocked(plan, "GEN016", NewPath).Identifier);
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact]
    public void IdsDifferingOnlyByCaseMoveIndependentlyButDuplicateManifestIdsAreRejected()
    {
        var lower = StableId.ToLowerInvariant();
        Assert.Empty(
            Plan(output =>
                {
                    output.Emit(OldPath, "first", stableId: StableId);
                    output.Emit(NewPath, "second", stableId: lower);
                })
                .Apply()
        );
        Assert.Empty(
            Plan(output =>
                {
                    output.Emit("moved.txt", "first", stableId: StableId);
                    output.Emit(NewPath, "second", stableId: lower);
                })
                .Apply()
        );
        Assert.False(File.Exists(Absolute(OldPath)));
        Assert.Equal("first", File.ReadAllText(Absolute("moved.txt")));
        Assert.Equal("second", File.ReadAllText(Absolute(NewPath)));
        var corrupt = File.ReadAllText(Absolute(Manifest))
            .Replace(lower, StableId, StringComparison.Ordinal);
        File.WriteAllText(Absolute(Manifest), corrupt);

        var plan = Plan(output => output.Emit("untouched.txt", "new"));

        Assert.Equal(StableId, AssertBlocked(plan, "GEN016", Manifest).Identifier);
        Assert.Equal(corrupt, File.ReadAllText(Absolute(Manifest)));
        Assert.False(File.Exists(Absolute("untouched.txt")));
        Assert.Equal("first", File.ReadAllText(Absolute("moved.txt")));
        Assert.Equal("second", File.ReadAllText(Absolute(NewPath)));
    }

    [Fact]
    public void CreateOnlyIdsDoNotCompeteWithManagedIdsOrFollowTheirMoves()
    {
        Assert.Empty(Plan(output => output.Emit(OldPath, "before", stableId: StableId)).Apply());

        var plan = Plan(output =>
        {
            output.Emit(NewPath, "after", stableId: StableId);
            output.Emit(
                "scaffold.txt",
                "independent",
                GenerationMode.CreateOnly,
                stableId: StableId
            );
        });

        Assert.Contains(
            new GenerationChange("scaffold.txt", GenerationChangeKind.Create),
            plan.Changes
        );
        Assert.Empty(plan.Apply());
        Assert.False(File.Exists(Absolute(OldPath)));
        Assert.Equal("after", File.ReadAllText(Absolute(NewPath)));
        Assert.Equal("independent", File.ReadAllText(Absolute("scaffold.txt")));
        using var manifest = JsonDocument.Parse(File.ReadAllText(Absolute(Manifest)));
        var entry = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal(NewPath, entry.GetProperty("path").GetString());
    }

    [Fact]
    public void CreateOnlyCanKeepTheMoveSourceAsAnIndependentFile()
    {
        Assert.Empty(Plan(output => EmitArticle(output, OldPath, StableId)).Apply());
        var custom = Region("custom\n", enabled: true);
        File.WriteAllText(Absolute(OldPath), custom);

        var plan = Plan(output =>
        {
            output.Emit(OldPath, "scaffold", GenerationMode.CreateOnly);
            EmitArticle(output, NewPath, StableId);
        });

        Assert.Contains(
            new GenerationChange(OldPath, GenerationChangeKind.Unchanged),
            plan.Changes
        );
        var warning = Assert.Single(plan.Apply());
        Assert.Equal(
            ("GEN005", DiagnosticSeverity.Warning, OldPath),
            (warning.Code, warning.Severity, warning.Path)
        );
        Assert.Equal(custom, File.ReadAllText(Absolute(OldPath)));
        Assert.Equal(custom, File.ReadAllText(Absolute(NewPath)));
        Assert.Equal("GEN010", Assert.Single(Plan(_ => { }).Apply()).Code);
        Assert.Equal(custom, File.ReadAllText(Absolute(OldPath)));
        Assert.False(File.Exists(Absolute(NewPath)));
    }

    private static Diagnostic AssertBlocked(GenerationPlan plan, string code, string path)
    {
        Assert.False(plan.IsValid);
        Assert.Empty(plan.Changes);
        var diagnostic = Assert.Single(plan.Apply());
        Assert.Equal(
            (code, DiagnosticSeverity.Error, path),
            (diagnostic.Code, diagnostic.Severity, diagnostic.Path)
        );
        return diagnostic;
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private GenerationPlan Plan(Action<GenerationEmissionContext> emit) =>
        new GenerationEngine(new(Manifest), root)
            .RegisterTransformation("models", (_, output) => emit(output))
            .Plan(workspace);

    private static void EmitArticle(
        GenerationEmissionContext output,
        string path,
        string? id,
        string header = ""
    ) =>
        output.Emit(
            path,
            () => header + Region("default\n"),
            GenerationMode.PreserveRegions,
            stableId: id
        );

    private static string Region(string body, bool enabled = false) =>
        $"{Markers.Open("body", enabled)}\n{body}{Markers.Close("body")}\n";

    private string Absolute(string path) => Path.Combine(root, path);
}
