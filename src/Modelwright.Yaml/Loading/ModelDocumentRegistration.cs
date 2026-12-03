using System.Text;
using System.Text.RegularExpressions;
using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>How many documents may match a root registration.</summary>
public enum DocumentCardinality
{
    /// <summary>Zero or more documents.</summary>
    Collection,

    /// <summary>Exactly one document.</summary>
    Singleton,
}

/// <summary>A root type and its discovery and schema configuration.</summary>
public sealed class ModelDocumentRegistration
{
    private readonly Regex matcher;

    /// <summary>Creates a registration with a reusable matcher for its discovery glob.</summary>
    internal ModelDocumentRegistration(Type rootType, string pattern, string schemaPath, DocumentCardinality cardinality)
    {
        RootType = rootType;
        Pattern = pattern;
        SchemaPath = schemaPath;
        Cardinality = cardinality;
        matcher = CompilePattern(pattern);
    }

    /// <summary>The CLR type to load for a matching document.</summary>
    public Type RootType { get; }

    /// <summary>A case-sensitive, slash-separated glob. Use '*', '?' and a whole-segment '**' for recursive discovery.</summary>
    public string Pattern { get; }

    /// <summary>The repository-relative schema destination.</summary>
    public string SchemaPath { get; }

    /// <summary>The required number of matching documents.</summary>
    public DocumentCardinality Cardinality { get; }

    /// <summary>Tests a slash-separated document identity against the registration's case-sensitive glob.</summary>
    internal bool Matches(string identity) => matcher.IsMatch(identity);

    /// <summary>Reports duplicate root registrations and schema destinations reused by different root types.</summary>
    internal static IEnumerable<Diagnostic> Conflicts(IReadOnlyList<ModelDocumentRegistration> registrations)
    {
        foreach (var group in registrations.GroupBy(registration => registration.RootType))
            if (group.Skip(1).Any())
                yield return YamlDiagnostics.RepeatedRegistration(group.Key);

        foreach (var (path, message) in SchemaDestinationConflicts(registrations))
            yield return YamlDiagnostics.SharedSchemaDestination(path, message);
    }

    /// <summary>Finds schema destinations shared by different types, ignoring case to keep generated paths portable.</summary>
    internal static IEnumerable<(string Path, string Message)> SchemaDestinationConflicts(IEnumerable<ModelDocumentRegistration> registrations)
    {
        foreach (
            var group in registrations
                .GroupBy(registration => registration.SchemaPath, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Min(registration => registration.SchemaPath), StringComparer.Ordinal)
        )
        {
            var types = group.Select(registration => registration.RootType).Distinct().Select(type => type.ToString()).Order(StringComparer.Ordinal).ToArray();
            if (types.Length > 1)
                yield return (
                    group.Select(registration => registration.SchemaPath).Min(StringComparer.Ordinal)!,
                    YamlDiagnostics.SharedSchemaDestinationMessage(types)
                );
        }
    }

    /// <summary>Requires repository-relative path segments without traversal or platform-specific separators.</summary>
    internal static void ValidatePath(string path, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, parameter);
        if (path.Contains('\\') || path.Contains(':') || path.Split('/').Any(segment => segment is "" or "." or ".."))
            throw new ArgumentException("Expected a repository-relative path using '/' between segments.", parameter);
    }

    /// <summary>Compiles an anchored glob in which only a whole-segment recursive wildcard can cross directories.</summary>
    private static Regex CompilePattern(string pattern)
    {
        var expression = new StringBuilder(@"\A");
        var segments = pattern.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (segment == "**")
            {
                // A middle recursive segment can consume no directories; a trailing one must match a nonempty suffix.
                expression.Append(i == segments.Length - 1 ? ".+" : "(?:[^/]+/)*");
                continue;
            }
            if (segment.Contains("**", StringComparison.Ordinal))
                throw new ArgumentException("The recursive '**' wildcard must occupy a whole path segment.", nameof(pattern));
            foreach (var character in segment)
                expression.Append(
                    character switch
                    {
                        '*' => "[^/]*",
                        '?' => "[^/]",
                        _ => Regex.Escape(character.ToString()),
                    }
                );
            if (i != segments.Length - 1)
                expression.Append('/');
        }
        return new(expression.Append(@"\z").ToString(), RegexOptions.NonBacktracking | RegexOptions.Singleline | RegexOptions.CultureInvariant);
    }
}
