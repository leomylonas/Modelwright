using System.Text;

namespace Modelwright.Core;

/// <summary>Splits text into words and converts it to common casing styles without applying identifier rules.</summary>
/// <remarks>
/// A word consists of Unicode letters and decimal digits. Other characters (including whitespace, punctuation,
/// and combining marks) are discarded as separators. Within a run of letters and digits, an uppercase letter
/// starts a word after a lowercase letter or digit, or after another uppercase letter if a lowercase letter follows
/// (as in <c>HTTPServer</c>). Digits never start a new word within a run and are copied unchanged.
/// String conversions return an empty string for empty or separator-only input. A casing conversion does not
/// guarantee an identifier: the result may be empty, start with a digit, or be a reserved word.
/// </remarks>
public static class CaseConversion
{
    /// <summary>Uppercases the first letter of each word if it starts with a letter, then joins the words.</summary>
    /// <remarks>Uses invariant casing and leaves the rest of each word unchanged, preserving acronyms.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static string ToPascalCase(string value) => Convert(value, Style.PascalCase);

    /// <summary>Lowercases the first word and joins it with the remaining words in PascalCase.</summary>
    /// <remarks>Uses invariant casing. For example, <c>HTTPServer</c> becomes <c>httpServer</c>.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static string ToCamelCase(string value) => Convert(value, Style.CamelCase);

    /// <summary>Splits text into words without changing their capitalization.</summary>
    /// <returns>The words in source order, or an empty array for empty or separator-only input.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static string[] SplitWords(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var count = ScanWords(value, default);
        if (count == 0)
            return [];

        var words = new string[count];
        ScanWords(value, words);
        return words;
    }

    /// <summary>Joins the words with single spaces to make a sentence-case label.</summary>
    /// <remarks>
    /// Uses invariant casing: uppercases the initial character if it is a letter and lowercases all remaining
    /// letters, including acronyms. For example, <c>HTTPServer</c> becomes <c>Http server</c>.
    /// </remarks>
    /// <returns>An empty string for empty or separator-only input; otherwise, the sentence-case label.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static string ToSentenceCase(string value) => Convert(value, Style.SentenceCase);

    /// <summary>Lowercases the words and joins them with hyphens.</summary>
    /// <remarks>Uses invariant casing, including for acronyms. For example, <c>HTTPServer</c> becomes <c>http-server</c>.</remarks>
    /// <returns>An empty string for empty or separator-only input; otherwise, the kebab-case text.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static string ToKebabCase(string value) => Convert(value, Style.KebabCase);

    /// <summary>Lowercases the words and joins them with underscores.</summary>
    /// <remarks>Uses invariant casing, including for acronyms. For example, <c>HTTPServer</c> becomes <c>http_server</c>.</remarks>
    /// <returns>An empty string for empty or separator-only input; otherwise, the snake_case text.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static string ToSnakeCase(string value) => Convert(value, Style.SnakeCase);

    /// <summary>Joins the words with single spaces and capitalizes them as a title.</summary>
    /// <remarks>
    /// Uses invariant casing. The initial character of each word is uppercased if it is a letter and the rest of the
    /// word is unchanged, so acronyms are preserved (<c>parseHTMLText</c> becomes <c>Parse HTML Text</c>). The minor
    /// words <c>a</c>, <c>an</c>, <c>and</c>, <c>as</c>, <c>at</c>, <c>but</c>, <c>by</c>, <c>for</c>, <c>in</c>,
    /// <c>nor</c>, <c>of</c>, <c>on</c>, <c>or</c>, <c>the</c>, and <c>to</c> are lowercased unless they are the first
    /// or last word or are written entirely in uppercase (an acronym). For example, <c>war_and_peace</c> becomes
    /// <c>War and Peace</c>.
    /// </remarks>
    /// <returns>An empty string for empty or separator-only input; otherwise, the title.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static string ToTitleCase(string value)
    {
        var words = SplitWords(value);
        if (words.Length == 0)
            return string.Empty;

        var builder = new StringBuilder(value.Length + words.Length);
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (i != 0)
                builder.Append(' ');

            if (i != 0 && i != words.Length - 1 && MinorWords.Contains(word) && !IsAcronym(word))
            {
                builder.Append(word.ToLowerInvariant());
                continue;
            }

            Rune.DecodeFromUtf16(word, out var first, out var consumed);
            builder.Append(Rune.ToUpperInvariant(first).ToString()).Append(word, consumed, word.Length - consumed);
        }

        return builder.ToString();
    }

    private static readonly HashSet<string> MinorWords = new(
        ["a", "an", "and", "as", "at", "but", "by", "for", "in", "nor", "of", "on", "or", "the", "to"],
        StringComparer.OrdinalIgnoreCase
    );

    private static bool IsAcronym(string word) => word.Length > 1 && !word.Any(char.IsLower);

    private enum Style
    {
        PascalCase,
        CamelCase,
        SentenceCase,
        KebabCase,
        SnakeCase,
    }

    private static int ScanWords(string value, Span<string> words)
    {
        var scanner = new WordScanner(value);
        var count = 0;
        var start = 0;
        var end = 0;
        while (scanner.MoveNext())
        {
            if (scanner.StartsWord)
            {
                if (count != 0 && !words.IsEmpty)
                    words[count - 1] = value[start..end];
                count++;
                start = scanner.Start;
            }
            end = scanner.End;
        }

        if (count != 0 && !words.IsEmpty)
            words[count - 1] = value[start..end];
        return count;
    }

    private static string Convert(string value, Style style)
    {
        ArgumentNullException.ThrowIfNull(value);

        // Measure first to reuse unchanged input or allocate exactly enough space for the result.
        var length = Scan(value, style, default, out var changed);
        if (!changed)
            return value;
        if (length == 0)
            return string.Empty;

        return string.Create(length, (value, style), static (destination, state) => Scan(state.value, state.style, destination, out _));
    }

    private static int Scan(ReadOnlySpan<char> value, Style style, Span<char> destination, out bool changed)
    {
        changed = false;
        var length = 0;
        var lowerWord = false;
        var scanner = new WordScanner(value);
        while (scanner.MoveNext())
        {
            var current = scanner.Current;
            if (scanner.StartsWord)
            {
                var separator = style switch
                {
                    Style.SentenceCase => ' ',
                    Style.KebabCase => '-',
                    Style.SnakeCase => '_',
                    _ => default,
                };
                lowerWord = style == Style.CamelCase && length == 0;
                if (separator != default && length != 0)
                {
                    if (!destination.IsEmpty)
                        destination[length] = separator;
                    changed |= scanner.Start != length + 1 || value[scanner.Start - 1] != separator;
                    length++;
                }
            }

            var mapped =
                lowerWord || style is Style.KebabCase or Style.SnakeCase || (style == Style.SentenceCase && length != 0) ? Rune.ToLowerInvariant(current)
                : scanner.StartsWord ? Rune.ToUpperInvariant(current)
                : current;
            changed |= scanner.Start != length || mapped != current;
            length += destination.IsEmpty ? mapped.Utf16SequenceLength : mapped.EncodeToUtf16(destination[length..]);
        }

        changed |= length != value.Length;
        return length;
    }

    private ref struct WordScanner
    {
        private ReadOnlySpan<char> _remaining;

        public WordScanner(ReadOnlySpan<char> remaining) => _remaining = remaining;

        public Rune Current { get; private set; }
        public bool StartsWord { get; private set; }
        public int Start { get; private set; }
        public int End { get; private set; }

        public bool MoveNext()
        {
            var previous = Current;
            while (!_remaining.IsEmpty)
            {
                Rune.DecodeFromUtf16(_remaining, out var current, out var consumed);
                _remaining = _remaining[consumed..];
                Start = End;
                End += consumed;
                if (!Rune.IsLetterOrDigit(current))
                {
                    previous = default;
                    continue;
                }

                StartsWord = previous == default;
                if (!StartsWord && Rune.IsUpper(current))
                {
                    StartsWord = Rune.IsLower(previous) || Rune.IsDigit(previous);
                    if (Rune.IsUpper(previous))
                    {
                        Rune.DecodeFromUtf16(_remaining, out var next, out _);
                        StartsWord = Rune.IsLower(next);
                    }
                }

                Current = current;
                return true;
            }

            return false;
        }
    }
}
