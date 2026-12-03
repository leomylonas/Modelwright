using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class PlannedFileTests
{
    private static PlannedFile File(string name, GenerationDestinationKind kind, byte[]? existing, byte[]? desired) =>
        new(new(name, name, "/root/" + name), kind, existing, desired);

    private static GenerationPlan Ready(params PlannedFile[] files)
    {
        var root = GenerationRoot.Resolve(Path.GetTempPath());
        Assert.True(GenerationPathPolicy.TryCreate(root, new(".modelwright/manifest.json"), out var policy, out _));
        return GenerationPlan.Ready([], policy, files);
    }

    [Fact]
    public void ChangesListOutputsThenSchemasThenDeletionsThenTheManifestWhateverTheInputOrder()
    {
        var manifest = File("m.json", GenerationDestinationKind.Manifest, null, [3]);
        var deleted = File("old.txt", GenerationDestinationKind.Output, [9], null);
        var schema = File("s.json", GenerationDestinationKind.Schema, null, [2]);
        var written = File("new.txt", GenerationDestinationKind.Output, null, [1]);

        var plan = Ready(manifest, deleted, schema, written);

        Assert.Equal(["new.txt", "s.json", "old.txt", "m.json"], plan.Changes.Select(change => change.Path));
    }

    [Fact]
    public void OwnedFileAlreadyMissingOnDiskIsNotAChange()
    {
        // Planning records an unclaimed owned file that is already gone as (existing: null, desired: null).
        var plan = Ready(File("gone.txt", GenerationDestinationKind.Output, null, null), File("new.txt", GenerationDestinationKind.Output, null, [1]));

        Assert.Equal(["new.txt"], plan.Changes.Select(change => change.Path));
    }

    [Fact]
    public void SkippedUnownedFileIsListedAsUnchangedNotDeleted()
    {
        var plan = Ready(PlannedFile.SkipUnowned(new("a", "a", "/root/a")));

        var change = Assert.Single(plan.Changes);
        Assert.Equal(GenerationChangeKind.Unchanged, change.Kind);
    }
}
