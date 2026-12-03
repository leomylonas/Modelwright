using System.Xml.Linq;
using Xunit;

namespace Modelwright.Generation.Tests;

public class CSharpDocCommentsTests
{
    [Fact]
    public void Emits_xml_text_not_markup_and_keeps_each_line_inside_the_comment()
    {
        var comment = CSharpDocComments.FormatSummary("  <tag> &amp; \"' ]]>  \r\n\nfrom NEL\u0085#endif\u2028after LS\u2029last\r\n \t");

        Assert.Equal(
            "/// <summary>\n///   &lt;tag&gt; &amp;amp; &quot;&apos; ]]&gt;\n///\n/// from NEL\n/// #endif\n/// after LS\n/// last\n/// </summary>\n",
            comment
        );
    }

    [Fact]
    public void Replaces_invalid_xml_characters_without_losing_supplementary_characters()
    {
        var comment = CSharpDocComments.FormatSummary("😀\t\0\u0001\uFFFE\uD800<\uDC00 end");
        var xml = string.Join('\n', comment.TrimEnd('\n').Split('\n').Select(line => line[4..]));
        var summary = XElement.Parse(xml, LoadOptions.PreserveWhitespace);

        Assert.Equal("\n😀\t\uFFFD\uFFFD\uFFFD\uFFFD<\uFFFD end\n", summary.Value);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "/// <summary>\n/// </summary>\n")]
    [InlineData(" \t\r\n\n", "/// <summary>\n/// </summary>\n")]
    public void Distinguishes_missing_descriptions_from_empty_summaries(string? text, string expected) =>
        Assert.Equal(expected, CSharpDocComments.FormatSummary(text));
}
