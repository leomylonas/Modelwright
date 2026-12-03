namespace Modelwright.Core;

/// <summary>Tests ASCII naming conventions, not target-language identifier validity.</summary>
/// <remarks>Each check matches the whole input; an empty span (including a null string converted to a span) does not match.</remarks>
public static class NamingConventions
{
    /// <summary>Checks for an uppercase ASCII letter followed by zero or more ASCII letters or digits.</summary>
    public static bool IsAsciiPascalCase(ReadOnlySpan<char> value) => !value.IsEmpty && char.IsAsciiLetterUpper(value[0]) && IsAsciiAlphanumeric(value[1..]);

    /// <summary>Checks for a lowercase ASCII letter followed by zero or more ASCII letters or digits.</summary>
    public static bool IsAsciiCamelCase(ReadOnlySpan<char> value) => !value.IsEmpty && char.IsAsciiLetterLower(value[0]) && IsAsciiAlphanumeric(value[1..]);

    /// <summary>Checks for nonempty segments of lowercase ASCII letters or digits separated by single hyphens.</summary>
    /// <remarks>The first segment must start with a lowercase ASCII letter; later segments may start with digits.</remarks>
    public static bool IsAsciiKebabCase(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty || !char.IsAsciiLetterLower(value[0]))
            return false;

        var needsSegment = false;
        foreach (var character in value[1..])
        {
            if (char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character))
                needsSegment = false;
            else if (character == '-' && !needsSegment)
                needsSegment = true;
            else
                return false;
        }

        return !needsSegment;
    }

    private static bool IsAsciiAlphanumeric(ReadOnlySpan<char> value)
    {
        foreach (var character in value)
            if (!char.IsAsciiLetterOrDigit(character))
                return false;

        return true;
    }
}
