using Xunit;

namespace Modelwright.Generation.Tests;

public class TypeScriptDocCommentsTests
{
    [Fact]
    public void Neutralizes_every_embedded_terminator_without_escaping_markup()
    {
        var comment = TypeScriptDocComments.Format("*/<em> & ' 😀</em>*/*/\n*/");

        Assert.Equal("/**\n * * /<em> & ' 😀</em>* /* /\n * * /\n */\n", comment);
    }

    [Fact]
    public void Normalizes_mixed_breaks_and_preserves_interior_blank_lines_and_indentation()
    {
        var comment = TypeScriptDocComments.Format("\r\n  first  \r \t\nsecond\u0085third\u2028fourth\u2029last\r\n\t");

        Assert.Equal("/**\n *\n *   first\n *\n * second\n * third\n * fourth\n * last\n */\n", comment);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "/**\n */\n")]
    [InlineData(" \t\r\n\n", "/**\n */\n")]
    public void Distinguishes_missing_descriptions_from_empty_comments(string? text, string expected) =>
        Assert.Equal(expected, TypeScriptDocComments.Format(text));
}
