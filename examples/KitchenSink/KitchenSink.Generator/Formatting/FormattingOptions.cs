using Modelwright.Generation;

namespace KitchenSink.Generator.Formatting;

/// <summary>Which real formatters the example runs. Everything is off by default, so generation needs no tools installed.</summary>
public sealed record FormattingOptions
{
    /// <summary>The environment variable listing enabled formatters: <c>csharpier</c>, <c>prettier</c>, <c>eslint</c>, or <c>all</c>.</summary>
    public const string FormattersVariable = "KITCHENSINK_FORMATTERS";

    /// <summary>The environment variable that moves Prettier before the region merge: <c>before-merge</c> or <c>after-merge</c>.</summary>
    public const string PrettierStageVariable = "KITCHENSINK_PRETTIER_STAGE";

    /// <summary>Generate unformatted output and run no external tool.</summary>
    public static FormattingOptions None { get; } = new();

    /// <summary>Format generated C# with CSharpier (local .NET tool, see <c>.config/dotnet-tools.json</c>).</summary>
    public bool CSharpier { get; init; }

    /// <summary>Format generated TypeScript and TSX with Prettier (npm, see <c>web/package.json</c>).</summary>
    public bool Prettier { get; init; }

    /// <summary>Apply ESLint fixes to generated TypeScript and TSX after Prettier (npm, see <c>web/package.json</c>).</summary>
    public bool Eslint { get; init; }

    /// <summary>
    /// When Prettier runs. After the merge it also formats enabled protected-region bodies written by hand;
    /// before the merge it formats only template output and leaves those bodies verbatim.
    /// </summary>
    public FormatterStage PrettierStage { get; init; } = FormatterStage.AfterMerge;

    /// <summary>The directory holding <c>node_modules</c>, <c>.prettierrc.json</c> and <c>eslint.config.mjs</c>, absolute or relative to the root.</summary>
    public string ToolsDirectory { get; init; } = KitchenSinkGenerator.WebDirectory;

    /// <summary>Reads <see cref="FormattersVariable"/> and <see cref="PrettierStageVariable"/>; unset means no formatting.</summary>
    public static FormattingOptions FromEnvironment() =>
        Parse(
            Environment.GetEnvironmentVariable(FormattersVariable),
            Environment.GetEnvironmentVariable(PrettierStageVariable)
        );

    /// <summary>Parses the values of <see cref="FormattersVariable"/> and <see cref="PrettierStageVariable"/>.</summary>
    public static FormattingOptions Parse(string? formatters, string? prettierStage)
    {
        var names = (formatters ?? "")
            .Split(
                [',', ' '],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
            .Select(name => name.ToLowerInvariant())
            .ToHashSet();
        var all = names.Contains("all");
        var unknown = names.Except(["all", "csharpier", "prettier", "eslint"]).ToList();
        if (unknown.Count > 0)
            throw new InvalidOperationException(
                $"{FormattersVariable} lists unknown formatters: {string.Join(", ", unknown)}. Use csharpier, prettier, eslint or all."
            );

        var stage = prettierStage?.Trim().ToLowerInvariant() switch
        {
            null or "" or "after-merge" => FormatterStage.AfterMerge,
            "before-merge" => FormatterStage.BeforeMerge,
            var other => throw new InvalidOperationException(
                $"{PrettierStageVariable} must be before-merge or after-merge, not '{other}'."
            ),
        };
        return new()
        {
            CSharpier = all || names.Contains("csharpier"),
            Prettier = all || names.Contains("prettier"),
            Eslint = all || names.Contains("eslint"),
            PrettierStage = stage,
        };
    }
}
