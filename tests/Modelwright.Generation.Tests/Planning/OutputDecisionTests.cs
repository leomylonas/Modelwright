using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class OutputDecisionTests
{
    private static readonly byte[] Bytes = [1, 2, 3];

    [Theory]
    [InlineData(OutputMode.Overwrite)]
    [InlineData(OutputMode.PreserveRegions)]
    public void ManagedOutputOverAnUnownedFileIsRejected(OutputMode mode)
    {
        var decision = OutputDecision.Decide("a.txt", Emit("a.txt", mode), null, null, unownedFileAtDestination: true);

        Assert.Equal(OutputAction.Reject, decision.Action);
        Assert.Equal("GEN008", decision.Error!.Code);
    }

    [Fact]
    public void CreateOnlyOutputOverAnUnownedFileIsSkipped() =>
        Assert.Equal(
            OutputAction.SkipUnowned,
            OutputDecision.Decide("a.txt", Emit("a.txt", OutputMode.CreateOnly), null, null, unownedFileAtDestination: true).Action
        );

    [Fact]
    public void CreateOnlyOutputOverAnOwnedFileReleasesItButOverAMissingOwnedFileScaffolds()
    {
        var emission = Emit("a.txt", OutputMode.CreateOnly);

        Assert.Equal(OutputAction.Release, OutputDecision.Decide("a.txt", emission, null, Owned("a.txt", Bytes), false).Action);
        Assert.Equal(OutputAction.Scaffold, OutputDecision.Decide("a.txt", emission, null, Owned("a.txt", null), false).Action);
        Assert.Equal(OutputAction.Scaffold, OutputDecision.Decide("a.txt", emission, null, null, false).Action);
    }

    [Fact]
    public void ManagedOutputWithNoPredecessorIsANewWrite()
    {
        var decision = OutputDecision.Decide("a.txt", Emit("a.txt", OutputMode.Overwrite), null, null, false);

        Assert.Equal(new OutputDecision(OutputAction.Write), decision);
    }

    [Fact]
    public void ManagedOutputContinuingItsOwnedFileAtTheSamePathIsAPlainWrite()
    {
        var owned = Owned("a.txt", Bytes);
        var decision = OutputDecision.Decide("a.txt", Emit("a.txt", OutputMode.Overwrite), owned, owned, false);

        Assert.Equal(new OutputDecision(OutputAction.Write), decision);
    }

    [Fact]
    public void ManagedOutputWhoseIdentityWasOwnedElsewhereIsAMoveFromThatPath()
    {
        var decision = OutputDecision.Decide("new.txt", Emit("new.txt", OutputMode.Overwrite), Owned("old.txt", Bytes), null, false);

        Assert.Equal(new OutputDecision(OutputAction.Write, MoveFrom: "old.txt"), decision);
    }

    [Fact]
    public void ManagedOutputOverAFileOwnedWithoutAPredecessorReplacesItInPlace()
    {
        var decision = OutputDecision.Decide("a.txt", Emit("a.txt", OutputMode.Overwrite), null, Owned("a.txt", Bytes), false);

        Assert.Equal(new OutputDecision(OutputAction.Write, OverwritesMovedSource: true), decision);
    }

    private static GenerationEmission Emit(string path, OutputMode mode) => new(path, () => "text", mode, "generator", null, null);

    private static OwnedOutput Owned(string path, byte[]? content) =>
        new(new(path, path, "/root/" + path), content, new(path, ManifestMode.Overwrite, "generator", null, "hash"), null);
}
