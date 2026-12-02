namespace Modelwright.Generation;

/// <summary>Emits protected-region markers for a template's default comment style.</summary>
public sealed class ProtectedRegionMarkers
{
    private readonly ProtectedRegionStyle defaultStyle;

    /// <summary>Creates helpers using line comments unless another default is specified.</summary>
    public ProtectedRegionMarkers(ProtectedRegionStyle defaultStyle = ProtectedRegionStyle.Line)
    {
        GetDelimiters(defaultStyle);
        this.defaultStyle = defaultStyle;
    }

    /// <summary>Emits an opening marker without indentation or a line ending. The region is disabled unless enabled explicitly.</summary>
    /// <exception cref="ArgumentException">The ID is not a valid protected-region ID.</exception>
    public string Open(string id, bool enabled = false, ProtectedRegionStyle? style = null)
    {
        ValidateId(id);
        var (prefix, suffix) = GetDelimiters(style ?? defaultStyle);
        return $"{prefix} <protected id=\"{id}\" enabled=\"{(enabled ? "true" : "false")}\">{suffix}";
    }

    /// <summary>Emits an ID-carrying closing marker without indentation or a line ending.</summary>
    /// <exception cref="ArgumentException">The ID is not a valid protected-region ID.</exception>
    public string Close(string id, ProtectedRegionStyle? style = null)
    {
        ValidateId(id);
        var (prefix, suffix) = GetDelimiters(style ?? defaultStyle);
        return $"{prefix} </protected id=\"{id}\">{suffix}";
    }

    private static (string Prefix, string Suffix) GetDelimiters(ProtectedRegionStyle style) =>
        style switch
        {
            ProtectedRegionStyle.Line => ("//", ""),
            ProtectedRegionStyle.Jsx => ("{/*", " */}"),
            ProtectedRegionStyle.Xml => ("<!--", " -->"),
            ProtectedRegionStyle.Hash => ("#", ""),
            _ => throw new ArgumentOutOfRangeException(nameof(style)),
        };

    private static void ValidateId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (!IsValidId(id))
        {
            throw new ArgumentException(
                "A region ID must contain only ASCII letters, digits, '_', '.', ':', or '-', and must not contain '--'.",
                nameof(id)
            );
        }
    }

    internal static bool IsValidId(ReadOnlySpan<char> id)
    {
        if (id.IsEmpty || id.Contains("--", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var character in id)
        {
            if (
                !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '.' or ':' or '-')
            )
            {
                return false;
            }
        }

        return true;
    }
}
