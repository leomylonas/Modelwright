using KitchenSink.Generator.Formatting;
using KitchenSink.Generator.Metamodel;
using KitchenSink.Generator.Shared;
using KitchenSink.Generator.Transformations;
using KitchenSink.Generator.Validation;
using Microsoft.Extensions.DependencyInjection;
using Modelwright.Cli;
using Modelwright.Generation;
using Modelwright.Yaml;

namespace KitchenSink.Generator;

/// <summary>Composes the kitchen-sink generator: the metamodel, validators, transformations and protected paths.</summary>
public static class KitchenSinkGenerator
{
    /// <summary>The directory that holds this generator's own source, relative to the repository root.</summary>
    public const string GeneratorDirectory = "KitchenSink.Generator";

    /// <summary>Where generated C# is written, relative to the repository root.</summary>
    public const string OutputDirectory = "app/KitchenSink.App/Generated";

    /// <summary>The web project, relative to the repository root: its sources and its Node tooling.</summary>
    public const string WebDirectory = "web";

    /// <summary>Where generated TypeScript and React code is written, relative to the repository root.</summary>
    public const string WebOutputDirectory = $"{WebDirectory}/src/generated";

    /// <summary>Where page scaffolds are created once, relative to the repository root. They are hand-owned after creation.</summary>
    public const string WebPagesDirectory = $"{WebDirectory}/src/pages";

    /// <param name="formatting">The formatters to run; null reads them from the environment, where unset means none.</param>
    public static CliBuilder CreateBuilder(FormattingOptions? formatting = null)
    {
        var builder = new CliBuilder()
            .UseDefaultRoot(FindRoot())
            .RegisterModel<Application>(
                "models/application.yaml",
                "schemas/application.schema.json",
                DocumentCardinality.Singleton
            )
            .RegisterModel<Entity>("models/entities/**/*.yaml", "schemas/entity.schema.json")
            .RegisterModel<Enumeration>("models/enums/*.yaml", "schemas/enumeration.schema.json")
            .AddValidator<Application, ApplicationValidator>()
            .AddValidator<Entity, EntityValidator>()
            .AddValidator<Enumeration, EnumerationValidator>()
            .AddTransformation("csharp", CSharpTransformation.Emit)
            .AddTransformation("web", WebTransformation.Emit)
            .UsePaths(
                new GenerationPathOptions(CliBuilder.DefaultManifestPath)
                {
                    // The generator's own sources, templates and project files are inputs: no output may overwrite them.
                    GeneratorSourceDirectories = [GeneratorDirectory],
                    ProtectedPaths = ["Directory.Build.props", "Directory.Packages.props"],
                    AllowedOutputs =
                    [
                        $"{OutputDirectory}/**",
                        $"{WebOutputDirectory}/**",
                        $"{WebPagesDirectory}/**",
                    ],
                }
            );

        builder.Services.AddSingleton<CSharpNaming>();
        RegisterBuiltInTypes(builder.Yaml.Workspace);
        return builder.AddFormatters(formatting ?? FormattingOptions.FromEnvironment());
    }

    private static void RegisterBuiltInTypes(Modelwright.Core.WorkspaceBuilder workspace)
    {
        foreach (
            var (name, csharp, isValueType, typeScript) in new (string, string, bool, string)[]
            {
                ("string", "string", false, "string"),
                ("int", "int", true, "number"),
                ("long", "long", true, "number"),
                ("decimal", "decimal", true, "number"),
                ("bool", "bool", true, "boolean"),
                ("datetime", "DateTime", true, "string"),
                ("guid", "Guid", true, "string"),
            }
        )
            workspace.AddProgrammaticModel(() =>
                new PrimitiveType
                {
                    Name = name,
                    CSharpType = csharp,
                    IsValueType = isValueType,
                    TypeScriptType = typeScript,
                }
            );
    }

    /// <summary>The directory above the generator's build output that contains the generator project, if any.</summary>
    private static string FindRoot()
    {
        for (
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent
        )
            if (
                File.Exists(
                    Path.Combine(
                        directory.FullName,
                        GeneratorDirectory,
                        $"{GeneratorDirectory}.csproj"
                    )
                )
            )
                return directory.FullName;
        return Directory.GetCurrentDirectory();
    }
}
