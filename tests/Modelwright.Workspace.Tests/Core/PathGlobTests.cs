using Modelwright.Core;
using Xunit;

namespace Modelwright.Workspace.Tests;

public sealed class PathGlobTests
{
    [Theory]
    [InlineData("models/**", "models/a.yaml", true)]
    [InlineData("models/**", "models/x/y/a.yaml", true)]
    [InlineData("models/**", "models", false)]
    [InlineData("models/**/*.yaml", "models/a.yaml", true)]
    [InlineData("models/**/*.yaml", "models/x/y/a.yaml", true)]
    [InlineData("models/*.yaml", "models/x/a.yaml", false)]
    [InlineData("a?.txt", "ab.txt", true)]
    [InlineData("a?.txt", "a.txt", false)]
    public void MatchesSegmentsAndRecursiveWildcards(string pattern, string path, bool expected) =>
        Assert.Equal(expected, new PathGlob(pattern, ignoreCase: false).IsMatch(path));

    [Fact]
    public void CaseRuleIsTheCallersChoice()
    {
        Assert.False(new PathGlob("models/*.yaml", ignoreCase: false).IsMatch("Models/A.YAML"));
        Assert.True(new PathGlob("models/*.yaml", ignoreCase: true).IsMatch("Models/A.YAML"));
    }

    [Fact]
    public void RecursiveWildcardMustBeAWholeSegment() => Assert.Throws<ArgumentException>(() => new PathGlob("models/a**.yaml", ignoreCase: false));
}
