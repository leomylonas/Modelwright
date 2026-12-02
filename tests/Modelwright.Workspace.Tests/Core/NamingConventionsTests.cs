using Modelwright.Core;
using Xunit;

namespace Modelwright.Workspace.Tests;

public class NamingConventionsTests
{
    [Theory]
    [InlineData("A", true)]
    [InlineData("Z9", true)]
    [InlineData("HTTP2Server", true)]
    [InlineData("aTitle", false)]
    [InlineData("2Title", false)]
    [InlineData("Éclair", false)]
    [InlineData("Model_1", false)]
    [InlineData("Model\n", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ChecksAsciiPascalCase(string? value, bool expected)
    {
        Assert.Equal(expected, NamingConventions.IsAsciiPascalCase(value));
    }

    [Theory]
    [InlineData("z", true)]
    [InlineData("a9", true)]
    [InlineData("parseHTTP2", true)]
    [InlineData("class", true)]
    [InlineData("ATitle", false)]
    [InlineData("2title", false)]
    [InlineData("café", false)]
    [InlineData("model_1", false)]
    [InlineData("name\n", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ChecksAsciiCamelCase(string? value, bool expected)
    {
        Assert.Equal(expected, NamingConventions.IsAsciiCamelCase(value));
    }

    [Theory]
    [InlineData("z", true)]
    [InlineData("a9", true)]
    [InlineData("order2-404-id", true)]
    [InlineData("2fa-key", false)]
    [InlineData("Order-id", false)]
    [InlineData("order-ID", false)]
    [InlineData("order-é", false)]
    [InlineData("order-١", false)]
    [InlineData("order_id", false)]
    [InlineData("-order", false)]
    [InlineData("order-", false)]
    [InlineData("order--id", false)]
    [InlineData("order-id\n", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ChecksAsciiKebabCase(string? value, bool expected)
    {
        Assert.Equal(expected, NamingConventions.IsAsciiKebabCase(value));
    }
}
