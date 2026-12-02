using Modelwright.Core;
using Xunit;

namespace Modelwright.Generation.Tests;

public class ProtectedRegionTests
{
    [Fact]
    public void HelpersUseLineStyleByDefaultAndAllowContextualAndExplicitStyles()
    {
        var line = new ProtectedRegionMarkers();
        Assert.Equal("// <protected id=\"section-1\" enabled=\"false\">", line.Open("section-1"));
        Assert.Equal("// </protected id=\"section-1\">", line.Close("section-1"));

        var xml = new ProtectedRegionMarkers(ProtectedRegionStyle.Xml);
        Assert.Equal(
            "<!-- <protected id=\"section-1\" enabled=\"true\"> -->",
            xml.Open("section-1", enabled: true)
        );
        Assert.Equal("<!-- </protected id=\"section-1\"> -->", xml.Close("section-1"));
        Assert.Equal(
            "{/* <protected id=\"section-1\" enabled=\"false\"> */}",
            xml.Open("section-1", style: ProtectedRegionStyle.Jsx)
        );
        Assert.Equal(
            "{/* </protected id=\"section-1\"> */}",
            xml.Close("section-1", style: ProtectedRegionStyle.Jsx)
        );
        Assert.Equal(
            "# <protected id=\"section-1\" enabled=\"false\">",
            xml.Open("section-1", style: ProtectedRegionStyle.Hash)
        );
        Assert.Equal(
            "# </protected id=\"section-1\">",
            xml.Close("section-1", style: ProtectedRegionStyle.Hash)
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("one--two")]
    [InlineData("break-->")]
    [InlineData("break*/}")]
    [InlineData("break\n//")]
    [InlineData("break\r#")]
    [InlineData("another\"attribute")]
    [InlineData("local id")]
    [InlineData("café")]
    public void HelpersRejectIdsOutsideTheSharedSafeGrammar(string id)
    {
        var markers = new ProtectedRegionMarkers();

        Assert.Throws<ArgumentException>("id", () => markers.Open(id));
        Assert.Throws<ArgumentException>("id", () => markers.Close(id, ProtectedRegionStyle.Xml));
    }

    [Fact]
    public void ParserReturnsOrderedOriginalSpansForMixedCommentStyles()
    {
        const string firstOpening =
            "  //\t<protected id = \"Region_1.a:b\" enabled = \"true\"  >\r\n";
        const string firstBody = " \twork(); \r\n\r  another();\n";
        const string firstClosing = "    // </protected id=\"Region_1.a:b\">\t\r";
        const string secondOpening =
            "\t{ /* <protected id=\"region_1.a:b\" enabled=\"false\"> */ }\n";
        const string secondClosing = "{/* </protected id=\"region_1.a:b\"> */}\n";
        const string thirdOpening = "<!--<protected id=\"xml\" enabled=\"true\">-->\r\n";
        const string thirdClosing = "<!-- </protected id=\"xml\"> -->\r\n";
        const string fourthOpening = "# <protected id=\"hash\" enabled=\"true\">\n";
        const string fourthClosing = "# </protected id=\"hash\">";
        const string text =
            "// A comment about <protected id=\"example\" enabled=\"true\">\n"
            + "// <protectedValue> is an ordinary comment\n"
            + "var x = 0; // <protected id=\"inline\" enabled=\"false\">\r\n"
            + firstOpening
            + firstBody
            + firstClosing
            + secondOpening
            + secondClosing
            + thirdOpening
            + thirdClosing
            + fourthOpening
            + fourthClosing;

        var result = ProtectedRegionParser.Parse(text);

        Assert.Empty(result.Diagnostics);
        Assert.Collection(
            result.Regions,
            region =>
                AssertRegion(
                    region,
                    "Region_1.a:b",
                    true,
                    ProtectedRegionStyle.Line,
                    firstOpening,
                    firstBody,
                    firstClosing
                ),
            region =>
                AssertRegion(
                    region,
                    "region_1.a:b",
                    false,
                    ProtectedRegionStyle.Jsx,
                    secondOpening,
                    "",
                    secondClosing
                ),
            region =>
                AssertRegion(
                    region,
                    "xml",
                    true,
                    ProtectedRegionStyle.Xml,
                    thirdOpening,
                    "",
                    thirdClosing
                ),
            region =>
                AssertRegion(
                    region,
                    "hash",
                    true,
                    ProtectedRegionStyle.Hash,
                    fourthOpening,
                    "",
                    fourthClosing
                )
        );

        void AssertRegion(
            ProtectedRegion region,
            string id,
            bool enabled,
            ProtectedRegionStyle style,
            string opening,
            string body,
            string closing
        )
        {
            Assert.Equal(id, region.Id);
            Assert.Equal(enabled, region.Enabled);
            Assert.Equal(style, region.Style);
            Assert.Equal(opening, text[region.Opening]);
            Assert.Equal(body, text[region.Body]);
            Assert.Equal(closing, text[region.Closing]);
            Assert.Equal(enabled ? "true" : "false", text[region.EnabledToken]);
            Assert.Equal(region.Opening.End, region.Body.Start);
            Assert.Equal(region.Body.End, region.Closing.Start);
        }
    }

    [Theory]
    [InlineData("// <protected id=\"x\" enabled=\"false\">", "GEN003", 1, "x")]
    [InlineData("// </protected id=\"x\">", "GEN003", 1, "x")]
    [InlineData(
        "// <protected id=\"x\" enabled=\"false\">\n// </protected id=\"X\">",
        "GEN003",
        2,
        "X"
    )]
    [InlineData(
        "// <protected id=\"x\" enabled=\"false\">\n# </protected id=\"x\">",
        "GEN003",
        2,
        "x"
    )]
    [InlineData(
        "// <protected id=\"x\" enabled=\"false\">\n// <protected id=\"inner\" enabled=\"true\">",
        "GEN003",
        2,
        "inner"
    )]
    [InlineData(
        "// <protected id=\"x\" enabled=\"false\">\n// </protected id=\"x\">\n# <protected id=\"x\" enabled=\"true\">",
        "GEN004",
        3,
        "x"
    )]
    [InlineData("// <protected id=\"x\" enabled=\"yes\">", "GEN003", 1, null)]
    [InlineData(
        "// <protected id=\"x\"\u2028enabled=\"true\">\n// </protected id=\"x\">",
        "GEN003",
        1,
        null
    )]
    [InlineData("// <protected id=\"\" enabled=\"true\">", "GEN003", 1, null)]
    [InlineData("# <protected id=\"one--two\" enabled=\"true\">", "GEN003", 1, null)]
    [InlineData("// <protected id=\"x\">", "GEN003", 1, null)]
    [InlineData("// </protected>", "GEN003", 1, null)]
    [InlineData("<!-- <protected id=\"x\" enabled=\"false\">", "GEN003", 1, null)]
    [InlineData("{/* <protected id=\"x\" enabled=\"false\"> */", "GEN003", 1, null)]
    [InlineData(
        "/* plain block comment */\n// <protected id=\"x\" enabled=\"true\"> trailing 🙂",
        "GEN003",
        2,
        null
    )]
    public void ParserRejectsUnsafeOrAmbiguousRegionOwnership(
        string markers,
        string code,
        int line,
        string? identifier
    )
    {
        const string path = "generated.tsx";
        var result = ProtectedRegionParser.Parse("ordinary line\r\n" + markers, path);

        Assert.Empty(result.Regions);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(path, diagnostic.Path);
        Assert.Equal(identifier, diagnostic.Identifier);
        Assert.Equal(
            new SourceRange(
                new SourcePosition(line, 0),
                new SourcePosition(line, markers.Split('\n')[line - 1].Length)
            ),
            diagnostic.Range
        );
    }
}
