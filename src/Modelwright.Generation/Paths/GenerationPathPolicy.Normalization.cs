using System.Diagnostics.CodeAnalysis;

namespace Modelwright.Generation;

/// <summary>Validates planned mutations and rechecks destinations immediately before application.</summary>
public sealed partial class GenerationPathPolicy
{
    /// <summary>Validates a portable root-relative file path and converts its separators to forward slashes.</summary>
    internal static bool TryNormalizeFilePath(string path, [NotNullWhen(true)] out string? normalized) =>
        TryNormalize(path, allowWildcards: false, out normalized);

    /// <summary>Checks root-relative path syntax and portable segment names, allowing wildcard characters only for patterns.</summary>
    private static bool TryNormalize([NotNullWhen(true)] string? path, bool allowWildcards, [NotNullWhen(true)] out string? normalized)
    {
        normalized = null;
        if (path is null)
            return false;

        try
        {
            if (!path.IsNormalized())
                return false;
        }
        catch (ArgumentException)
        {
            return false;
        }

        // Apply the same segment checks on all platforms so an accepted path is portable.
        var portable = path.Replace('\\', '/');
        foreach (var segment in portable.AsSpan().Split('/'))
        {
            var name = portable.AsSpan()[segment];
            if (name.IsEmpty || name[0] == ' ' || name[^1] is '.' or ' ' || IsDeviceName(name))
                return false;

            // A recursive wildcard is meaningful only as a whole segment, matching the discovery glob rules.
            if (name.Length > 2 && name.Contains("**", StringComparison.Ordinal))
                return false;

            foreach (var character in name)
            {
                if (char.IsControl(character) || character is ':' or '<' or '>' or '"' or '|' || (!allowWildcards && character is '*' or '?'))
                    return false;
            }
        }

        normalized = portable;
        return true;
    }

    /// <summary>Recognizes reserved DOS device names even when followed by an extension.</summary>
    private static bool IsDeviceName(ReadOnlySpan<char> name)
    {
        var dot = name.IndexOf('.');
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd(' ');
        if (
            stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("CONIN$", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
        )
            return true;

        // Windows also recognizes superscript digits in COM and LPT device names.
        return stem.Length == 4
            && (stem[..3].Equals("COM", StringComparison.OrdinalIgnoreCase) || stem[..3].Equals("LPT", StringComparison.OrdinalIgnoreCase))
            && (stem[3] is >= '0' and <= '9' or '¹' or '²' or '³');
    }
}
