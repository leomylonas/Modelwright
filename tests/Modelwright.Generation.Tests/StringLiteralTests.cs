using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class StringLiteralTests
{
    [Theory]
    [InlineData("", "\"\"")]
    [InlineData("she's \"here\" at C:\\temp", "\"she's \\\"here\\\" at C:\\\\temp\"")]
    [InlineData("line\r\nnext\rlast\n", "\"line\\r\\nnext\\rlast\\n\"")]
    [InlineData("\b\t\v\f\u001B\u007F\u0085\u2028\u2029", "\"\\b\\t\\v\\f\\u001B\\u007F\\u0085\\u2028\\u2029\"")]
    [InlineData("café 東京", "\"café 東京\"")]
    [InlineData("hello 😀", "\"hello \\uD83D\\uDE00\"")]
    public void BothLanguagesQuoteAndEscapeText(string value, string expected)
    {
        Assert.Equal(expected, StringLiteral.CSharp(value));
        Assert.Equal(expected, StringLiteral.TypeScript(value));
    }

    [Fact]
    public void NulBeforeADigitAndBellUseLanguageSpecificEscapes()
    {
        const string value = "\u00007\a";

        Assert.Equal("\"\\07\\a\"", StringLiteral.CSharp(value));
        Assert.Equal("\"\\u00007\\u0007\"", StringLiteral.TypeScript(value));
    }

    [Fact]
    public void LoneSurrogatesKeepTheirCodeUnitsWithoutRawInvalidUnicode()
    {
        const string value = "\uD800a\uDFFF";
        const string expected = "\"\\uD800a\\uDFFF\"";

        Assert.Equal(expected, StringLiteral.CSharp(value));
        Assert.Equal(expected, StringLiteral.TypeScript(value));
    }

    [Fact]
    public void NullIsNotAStringLiteral()
    {
        Assert.Throws<ArgumentNullException>("value", () => StringLiteral.CSharp(null!));
        Assert.Throws<ArgumentNullException>("value", () => StringLiteral.TypeScript(null!));
    }
}
