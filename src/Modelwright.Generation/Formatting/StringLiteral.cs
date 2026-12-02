namespace Modelwright.Generation;

/// <summary>Quotes text for string literals in generated source code.</summary>
public static class StringLiteral
{
    /// <summary>Returns a double-quoted, non-verbatim C# string literal representing <paramref name="value"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public static string CSharp(string value) => Quote(value, csharp: true);

    /// <summary>Returns a double-quoted TypeScript string literal representing <paramref name="value"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public static string TypeScript(string value) => Quote(value, csharp: false);

    private static string Quote(string value, bool csharp)
    {
        ArgumentNullException.ThrowIfNull(value);

        var length = 2;
        foreach (var character in value)
            length +=
                ShortEscape(character, csharp) is not null ? 2
                : RequiresUnicodeEscape(character) ? 6
                : 1;

        return string.Create(length, (value, csharp), static (destination, state) =>
        {
            var offset = 0;
            destination[offset++] = '"';
            foreach (var character in state.value)
            {
                if (ShortEscape(character, state.csharp) is { } escape)
                {
                    destination[offset++] = '\\';
                    destination[offset++] = escape;
                }
                else if (RequiresUnicodeEscape(character))
                {
                    destination[offset++] = '\\';
                    destination[offset++] = 'u';
                    ((ushort)character).TryFormat(destination.Slice(offset, 4), out _, "X4");
                    offset += 4;
                }
                else
                {
                    destination[offset++] = character;
                }
            }
            destination[offset] = '"';
        });
    }

    private static char? ShortEscape(char character, bool csharp) =>
        character switch
        {
            '"' => '"',
            '\\' => '\\',
            '\0' when csharp => '0', // TypeScript's \0 cannot precede a decimal digit.
            '\a' when csharp => 'a',
            '\b' => 'b',
            '\f' => 'f',
            '\n' => 'n',
            '\r' => 'r',
            '\t' => 't',
            '\v' => 'v',
            _ => null,
        };

    // Escaping surrogate code units also preserves lone surrogates when the source is written as UTF-8.
    private static bool RequiresUnicodeEscape(char character) => char.IsControl(character) || char.IsSurrogate(character) || character is '\u2028' or '\u2029';
}
