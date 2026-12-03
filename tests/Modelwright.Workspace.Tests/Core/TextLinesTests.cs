using Modelwright.Core;
using Xunit;

namespace Modelwright.Workspace.Tests;

public class TextLinesTests
{
    [Theory]
    [InlineData("first\r\nsecond\r\n", "first\nsecond\n")]
    [InlineData("first\rsecond\r", "first\nsecond\n")]
    [InlineData("\r\r\n\nlast", "\n\n\nlast")]
    [InlineData("a\u0085b\u2028c\u2029d\ve\ff\r\ng", "a\u0085b\u2028c\u2029d\ve\ff\ng")]
    public void NormalizesOnlyCrAndCrLf(string input, string expected) => Assert.Equal(expected, TextLines.NormalizeLf(input));

    [Theory]
    [InlineData("")]
    [InlineData("plain text")]
    [InlineData("first\nsecond\n")]
    [InlineData("a\u0085b\u2028c\u2029d")]
    public void ReturnsOriginalStringWhenNoNormalizationIsNeeded(string input) => Assert.Same(input, TextLines.NormalizeLf(input));
}
