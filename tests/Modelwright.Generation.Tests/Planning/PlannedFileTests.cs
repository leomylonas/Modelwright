using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class PlannedFileTests
{
    private static PlannedFile File(string name, byte[]? existing, byte[]? desired) =>
        new(new(name, name, "/root/" + name), GenerationDestinationKind.Output, existing, desired);

    [Fact]
    public void OwnedFileMissingOnDiskStaysInTheDeleteStageAfterOutputsAndSchemas()
    {
        // Planning records an unclaimed owned file that is already gone as (existing: null, desired: null), which has no change.
        var missing = File("gone.txt", null, null);
        var written = File("new.txt", null, [1]);
        var schema = new PlannedFile(new("s.json", "s.json", "/root/s.json"), GenerationDestinationKind.Schema, null, [2]);

        Assert.Null(missing.Change);
        Assert.Equal(PlannedFile.ApplyStages.Delete, missing.ApplyStage);
        Assert.Equal([written, schema, missing], new[] { missing, schema, written }.OrderBy(file => file.ApplyStage));
    }

    [Fact]
    public void SkippedUnownedFileIsNotADeletion() =>
        Assert.Equal(PlannedFile.ApplyStages.NewOrMoved, PlannedFile.SkipUnowned(new("a", "a", "/root/a")).ApplyStage);
}
