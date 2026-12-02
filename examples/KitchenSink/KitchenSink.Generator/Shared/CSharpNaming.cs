using System.Text.RegularExpressions;

namespace KitchenSink.Generator.Shared;

/// <summary>Checks the example's naming conventions, not C# identifier validity.</summary>
public sealed partial class CSharpNaming
{
    /// <summary>Whether the name matches the example's ASCII PascalCase pattern.</summary>
    public bool IsPascal(string? name) => name is not null && PascalPattern().IsMatch(name);

    /// <summary>Whether the name matches the example's ASCII camelCase pattern.</summary>
    public bool IsCamel(string? name) => name is not null && CamelPattern().IsMatch(name);

    /// <summary>Whether the text matches the example's dot-separated ASCII PascalCase pattern.</summary>
    public bool IsNamespace(string? text) => text is not null && NamespacePattern().IsMatch(text);

    /// <summary>Matches an ASCII name starting with an uppercase letter.</summary>
    [GeneratedRegex("^[A-Z][A-Za-z0-9]*$")]
    private static partial Regex PascalPattern();

    /// <summary>Matches an ASCII name starting with a lowercase letter.</summary>
    [GeneratedRegex("^[a-z][A-Za-z0-9]*$")]
    private static partial Regex CamelPattern();

    /// <summary>Matches one or more ASCII PascalCase names separated by dots.</summary>
    [GeneratedRegex("^[A-Z][A-Za-z0-9]*(\\.[A-Z][A-Za-z0-9]*)*$")]
    private static partial Regex NamespacePattern();
}
