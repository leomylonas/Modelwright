using System.Globalization;
using Modelwright.Core;
using Xunit;

namespace Modelwright.Workspace.Tests;

public class CaseConversionTests
{
    [Theory]
    [InlineData(" user__profile-id.\t", "UserProfileId", "userProfileId")]
    [InlineData("HTTPServer", "HTTPServer", "httpServer")]
    [InlineData("parseHTMLText", "ParseHTMLText", "parseHTMLText")]
    [InlineData("URL_value", "URLValue", "urlValue")]
    [InlineData("v2API", "V2API", "v2API")]
    [InlineData("2fa", "2fa", "2fa")]
    [InlineData("HTTP2Server", "HTTP2Server", "http2Server")]
    [InlineData("", "", "")]
    [InlineData(" _-.\t", "", "")]
    [InlineData("billingAddress", "BillingAddress", "billingAddress")]
    [InlineData("unitPrice", "UnitPrice", "unitPrice")]
    [InlineData("sku", "Sku", "sku")]
    [InlineData("istanbul-İzmir", "Istanbulİzmir", "istanbulİzmir")]
    [InlineData("\U00010428-name", "\U00010400Name", "\U00010428Name")]
    public void ConvertsToPascalAndCamelCase(string value, string pascalCase, string camelCase)
    {
        Assert.Equal(pascalCase, CaseConversion.ToPascalCase(value));
        Assert.Equal(camelCase, CaseConversion.ToCamelCase(value));
    }

    [Theory]
    [InlineData("billingAddress", "Billing address", "billing", "Address")]
    [InlineData("HTTPServer", "Http server", "HTTP", "Server")]
    [InlineData("parseHTMLText", "Parse html text", "parse", "HTML", "Text")]
    [InlineData("HTTP2Server", "Http2 server", "HTTP2", "Server")]
    [InlineData("2FA", "2 fa", "2", "FA")]
    [InlineData("2fa", "2fa", "2fa")]
    [InlineData(" user__profile-id.\t", "User profile id", "user", "profile", "id")]
    [InlineData("User profile id", "User profile id", "User", "profile", "id")]
    [InlineData(" \U00010428\U00010401é—ÉCOLE\u0301déjà", "\U00010400 \U00010429é école déjà", "\U00010428", "\U00010401é", "ÉCOLE", "déjà")]
    [InlineData("", "")]
    [InlineData(" _-.\t", "")]
    public void SplitsWordsAndProducesSentenceCaseLabels(string value, string label, params string[] words)
    {
        Assert.Equal(words, CaseConversion.SplitWords(value));
        Assert.Equal(label, CaseConversion.ToSentenceCase(value));
    }

    [Theory]
    [InlineData(" user__profile-id.\t", "user-profile-id", "user_profile_id", "User Profile Id")]
    [InlineData("HTTPServer", "http-server", "http_server", "HTTP Server")]
    [InlineData("parseHTMLText", "parse-html-text", "parse_html_text", "Parse HTML Text")]
    [InlineData("HTTP2Server", "http2-server", "http2_server", "HTTP2 Server")]
    [InlineData("2FA", "2-fa", "2_fa", "2 FA")]
    [InlineData("2fa", "2fa", "2fa", "2fa")]
    [InlineData("billingAddress", "billing-address", "billing_address", "Billing Address")]
    [InlineData("war_and_peace", "war-and-peace", "war_and_peace", "War and Peace")]
    [InlineData("the_lord_of_the_rings", "the-lord-of-the-rings", "the_lord_of_the_rings", "The Lord of the Rings")]
    [InlineData("what_to_do_in", "what-to-do-in", "what_to_do_in", "What to Do In")]
    [InlineData("a", "a", "a", "A")]
    [InlineData("and", "and", "and", "And")]
    [InlineData("rock_AND_roll", "rock-and-roll", "rock_and_roll", "Rock AND Roll")]
    [InlineData("ALREADY-LOUD", "already-loud", "already_loud", "ALREADY LOUD")]
    [InlineData("\U00010428-name", "\U00010428-name", "\U00010428_name", "\U00010400 Name")]
    [InlineData("", "", "", "")]
    [InlineData(" _-.\t", "", "", "")]
    public void ConvertsToKebabSnakeAndTitleCase(string value, string kebabCase, string snakeCase, string titleCase)
    {
        Assert.Equal(kebabCase, CaseConversion.ToKebabCase(value));
        Assert.Equal(snakeCase, CaseConversion.ToSnakeCase(value));
        Assert.Equal(titleCase, CaseConversion.ToTitleCase(value));
    }

    [Fact]
    public void KebabSnakeAndTitleCaseUseInvariantCasing()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Equal("izmir-istanbul", CaseConversion.ToKebabCase("IZMIR ISTANBUL"));
            Assert.Equal("izmir_istanbul", CaseConversion.ToSnakeCase("IZMIR ISTANBUL"));
            Assert.Equal("Istanbul in Izmir", CaseConversion.ToTitleCase("istanbul in izmir"));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData("istanbul", "Istanbul", "istanbul", "Istanbul")]
    [InlineData("IZMIR", "IZMIR", "izmir", "Izmir")]
    public void UsesInvariantCasing(string value, string pascalCase, string camelCase, string sentenceCase)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Equal(pascalCase, CaseConversion.ToPascalCase(value));
            Assert.Equal(camelCase, CaseConversion.ToCamelCase(value));
            Assert.Equal(sentenceCase, CaseConversion.ToSentenceCase(value));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RejectsNull(bool camelCase)
    {
        Assert.Throws<ArgumentNullException>(() => camelCase ? CaseConversion.ToCamelCase(null!) : CaseConversion.ToPascalCase(null!));
    }

    [Fact]
    public void WordSplittingAndSentenceCaseRejectNull()
    {
        Assert.Throws<ArgumentNullException>(() => CaseConversion.SplitWords(null!));
        Assert.Throws<ArgumentNullException>(() => CaseConversion.ToSentenceCase(null!));
        Assert.Throws<ArgumentNullException>(() => CaseConversion.ToKebabCase(null!));
        Assert.Throws<ArgumentNullException>(() => CaseConversion.ToSnakeCase(null!));
        Assert.Throws<ArgumentNullException>(() => CaseConversion.ToTitleCase(null!));
    }
}
