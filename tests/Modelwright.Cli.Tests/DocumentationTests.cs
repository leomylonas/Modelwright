using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using Modelwright.Cli;
using Modelwright.Core;
using Modelwright.Generation;
using Modelwright.Yaml;
using Xunit;

namespace Modelwright.Cli.Tests;

/// <summary>Keeps the human documentation in step with the compiled framework and the compiled kitchen-sink example.</summary>
public sealed partial class DocumentationTests
{
    private static readonly string Root = FindRoot();
    private static readonly string Docs = Path.Combine(Root, "docs");

    private static readonly string[] CommandColumns =
    [
        "validate models",
        "schema",
        "validate files",
        "check",
        "generate --dry-run",
        "generate",
    ];

    private static readonly string[] RequiredTopics =
    [
        "Package installation",
        "GitHub Packages",
        "Local feed from release assets",
        "Build and pack from source",
        "Consumer project build and run",
        "Root configuration",
        "Metamodel attributes",
        "Registration",
        "YAML serialisation limits",
        "Static schemas",
        "Tooling-only schema metadata",
        "References and scopes",
        "DI and validators",
        "Source navigation",
        "T4 setup and composition",
        "Generation API",
        "Protected marker syntax",
        "Modes",
        "Identity and move rules",
        "Manifest ownership",
        "Path protection",
        "Formatting",
        "CLI",
        "Diagnostic reference",
        "Failure recovery",
        "Trusted extensions",
        "Git recovery",
        "Limitations and non-goals",
    ];

    [GeneratedRegex(@"\b(?:MOD|YAML|GEN|CLI)\d{3}\b")]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"^\|\s*`((?:MOD|YAML|GEN|CLI)\d{3})`\s*\|(.*)\|\s*$", RegexOptions.Multiline)]
    private static partial Regex ReferenceRow();

    [GeneratedRegex(@"\]\(([^)#\s]+)(?:#[^)]*)?\)")]
    private static partial Regex RelativeLink();

    [Fact]
    public void Diagnostic_reference_lists_exactly_the_codes_the_framework_emits()
    {
        var emitted = new[]
        {
            typeof(CliHost),
            typeof(WorkspaceSnapshot),
            typeof(YamlWorkspaceBuilder),
            typeof(GenerationEngine),
        }
            .Select(type => type.Assembly)
            .SelectMany(EmittedCodes)
            .ToHashSet(StringComparer.Ordinal);
        var documented = ReferenceRow()
            .Matches(File.ReadAllText(Path.Combine(Docs, "diagnostics.md")))
            .Select(match => match.Groups[1].Value)
            .ToList();

        Assert.Equal(
            emitted.Order(StringComparer.Ordinal),
            documented.Order(StringComparer.Ordinal)
        );
        Assert.Equal(documented.Count, documented.Distinct().Count());
    }

    [Fact]
    public void Every_diagnostic_states_a_severity_for_each_command_and_a_meaning()
    {
        var rows = ReferenceRow()
            .Matches(File.ReadAllText(Path.Combine(Docs, "diagnostics.md")))
            .ToList();
        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            var cells = row.Groups[2].Value.Split('|').Select(cell => cell.Trim()).ToArray();
            Assert.True(
                cells.Length == CommandColumns.Length + 1,
                $"{row.Groups[1].Value} needs one cell per command plus a meaning."
            );
            Assert.All(cells.Take(CommandColumns.Length), cell =>
                Assert.Contains(cell, new[] { "error", "warning", "-" })
            );
            Assert.Contains(cells.Take(CommandColumns.Length), cell => cell != "-");
            Assert.NotEmpty(cells[^1]);
        }
    }

    [Fact]
    public void Every_required_topic_has_a_heading_in_the_documentation()
    {
        var headings = Directory
            .EnumerateFiles(Docs, "*.md", SearchOption.AllDirectories)
            .SelectMany(File.ReadLines)
            .Where(line => line.StartsWith('#'))
            .Select(line => line.TrimStart('#').Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.DoesNotContain(RequiredTopics, topic => !headings.Contains(topic));
    }

    [Fact]
    public void Relative_links_resolve_and_the_readme_points_at_the_documentation()
    {
        var files = Directory
            .EnumerateFiles(Docs, "*.md", SearchOption.AllDirectories)
            .Append(Path.Combine(Root, "README.md"))
            .ToList();
        var broken = new List<string>();
        foreach (var file in files)
        foreach (Match link in RelativeLink().Matches(File.ReadAllText(file)))
        {
            var target = link.Groups[1].Value;
            if (
                target.Contains("://", StringComparison.Ordinal)
                || target.StartsWith("mailto:", StringComparison.Ordinal)
            )
                continue;
            var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, target));
            if (!File.Exists(path) && !Directory.Exists(path))
                broken.Add($"{Path.GetRelativePath(Root, file)} -> {target}");
        }

        Assert.Empty(broken);
        Assert.Contains(
            "docs/index.md",
            File.ReadAllText(Path.Combine(Root, "README.md")),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Marked_examples_are_verbatim_excerpts_of_the_kitchen_sink()
    {
        const string marker = "<!-- example: ";
        var examples = 0;
        var mismatched = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Docs, "*.md", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith(marker, StringComparison.Ordinal))
                    continue;
                examples++;
                var source = lines[i][marker.Length..].Replace(" -->", "").Trim();
                var excerpt = lines
                    .Skip(i + 2)
                    .TakeWhile(line => line != "```")
                    .Select(line => line.TrimEnd())
                    .ToArray();
                var actual = File.ReadAllLines(Path.Combine(Root, source))
                    .Select(line => line.TrimEnd())
                    .ToArray();
                if (
                    !lines[i + 1].StartsWith("```", StringComparison.Ordinal)
                    || !ContainsRun(actual, excerpt)
                )
                    mismatched.Add($"{Path.GetRelativePath(Root, file)}:{i + 1} ({source})");
            }
        }

        Assert.Empty(mismatched);
        Assert.True(
            examples >= 12,
            $"Expected the documentation to quote the kitchen-sink at least 12 times, found {examples}."
        );
    }

    private static bool ContainsRun(string[] lines, string[] run)
    {
        for (var start = 0; start + run.Length <= lines.Length && run.Length > 0; start++)
            if (lines.AsSpan(start, run.Length).SequenceEqual(run))
                return true;
        return false;
    }

    /// <summary>Every diagnostic code that appears as a string literal in the assembly's compiled code.</summary>
    private static IEnumerable<string> EmittedCodes(Assembly assembly)
    {
        using var stream = File.OpenRead(assembly.Location);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var handle = MetadataTokens.UserStringHandle(0);
        while ((handle = reader.GetNextHandle(handle)) is { IsNil: false })
            foreach (Match code in CodePattern().Matches(reader.GetUserString(handle)))
                yield return code.Value;
    }

    private static string FindRoot()
    {
        for (
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent
        )
            if (File.Exists(Path.Combine(directory.FullName, "Modelwright.slnx")))
                return directory.FullName;
        throw new InvalidOperationException("Could not find the repository root.");
    }
}
