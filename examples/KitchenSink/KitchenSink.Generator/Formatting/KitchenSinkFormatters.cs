using Modelwright.Cli;
using Modelwright.Generation;

namespace KitchenSink.Generator.Formatting;

/// <summary>Registers the enabled formatters. Prettier runs before ESLint, so ESLint fixes see Prettier's layout.</summary>
public static class KitchenSinkFormatters
{
    public static CliBuilder AddFormatters(this CliBuilder builder, FormattingOptions options)
    {
        if (options.CSharpier)
            // CSharpier skips files with an auto-generated header unless told otherwise, and every output of this example has one.
            builder.AddFormatter(
                new ExternalProcessFormatter(
                    "dotnet",
                    [
                        "csharpier",
                        "format",
                        "--no-cache",
                        "--include-generated",
                        "--config-path",
                        ".csharpierrc.json",
                        ExternalProcessFormatter.CandidatePlaceholder,
                    ],
                    "**/*.cs"
                )
            );

        if (options.Prettier)
        {
            var prettier = Path.Combine(
                options.ToolsDirectory,
                "node_modules",
                "prettier",
                "bin",
                "prettier.cjs"
            );
            var config = Path.Combine(options.ToolsDirectory, ".prettierrc.json");
            foreach (var pattern in new[] { "**/*.ts", "**/*.tsx" })
                builder.AddFormatter(
                    new ExternalProcessFormatter(
                        "node",
                        [
                            prettier,
                            "--config",
                            config,
                            "--write",
                            ExternalProcessFormatter.CandidatePlaceholder,
                        ],
                        pattern
                    ),
                    options.PrettierStage
                );
        }

        if (options.Eslint)
            builder.AddFormatter(
                new EslintFormatter(KitchenSinkGenerator.WebDirectory, options.ToolsDirectory),
                FormatterStage.AfterMerge
            );

        return builder;
    }
}
