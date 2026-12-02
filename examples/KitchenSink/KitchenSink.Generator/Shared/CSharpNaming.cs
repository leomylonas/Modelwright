using System.Text.RegularExpressions;

namespace KitchenSink.Generator.Shared;

/// <summary>Naming conventions shared by validators (through DI) and templates (as static helpers).</summary>
public sealed partial class CSharpNaming
{
    /// <summary>Whether the name is a PascalCase C# identifier.</summary>
    public bool IsPascal(string? name) => name is not null && PascalPattern().IsMatch(name);

    /// <summary>Whether the name is a camelCase identifier that converts to a valid PascalCase C# identifier.</summary>
    public bool IsCamel(string? name) => name is not null && CamelPattern().IsMatch(name);

    /// <summary>Whether the text is a dot-separated list of PascalCase identifiers.</summary>
    public bool IsNamespace(string? text) => text is not null && NamespacePattern().IsMatch(text);

    /// <summary>Converts a camelCase name to PascalCase.</summary>
    public static string ToPascal(string name) =>
        name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

    [GeneratedRegex("^[A-Z][A-Za-z0-9]*$")]
    private static partial Regex PascalPattern();

    [GeneratedRegex("^[a-z][A-Za-z0-9]*$")]
    private static partial Regex CamelPattern();

    [GeneratedRegex("^[A-Z][A-Za-z0-9]*(\\.[A-Z][A-Za-z0-9]*)*$")]
    private static partial Regex NamespacePattern();
}
