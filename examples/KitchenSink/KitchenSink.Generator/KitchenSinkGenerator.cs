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

    public static CliBuilder CreateBuilder()
    {
        var builder = new CliBuilder()
            .UseDefaultRoot(FindRoot())
            .RegisterModel<Application>("models/application.yaml", "schemas/application.schema.json", DocumentCardinality.Singleton)
            .RegisterModel<Entity>("models/entities/**/*.yaml", "schemas/entity.schema.json")
            .RegisterModel<Enumeration>("models/enums/*.yaml", "schemas/enumeration.schema.json")
            .AddValidator<Application, ApplicationValidator>()
            .AddValidator<Entity, EntityValidator>()
            .AddValidator<Enumeration, EnumerationValidator>()
            .AddTransformation("csharp", CSharpTransformation.Emit)
            .UsePaths(new GenerationPathOptions(CliBuilder.DefaultManifestPath)
            {
                // The generator's own sources, templates and project files are inputs: no output may overwrite them.
                GeneratorSourceDirectories = [GeneratorDirectory],
                ProtectedPaths = ["Directory.Build.props", "Directory.Packages.props"],
                AllowedOutputs = [$"{OutputDirectory}/**"],
            });

        builder.Services.AddSingleton<CSharpNaming>();
        RegisterBuiltInTypes(builder.Yaml.Workspace);
        return builder;
    }

    private static void RegisterBuiltInTypes(Modelwright.Core.WorkspaceBuilder workspace)
    {
        workspace.RegisterModel<PrimitiveType>();
        foreach (var (name, csharp, isValueType) in new (string, string, bool)[]
        {
            ("string", "string", false), ("int", "int", true), ("long", "long", true), ("decimal", "decimal", true),
            ("bool", "bool", true), ("datetime", "DateTime", true), ("guid", "Guid", true),
        })
            workspace.AddProgrammaticModel(() => new PrimitiveType { Name = name, CSharpType = csharp, IsValueType = isValueType });
    }

    /// <summary>The directory above the generator's build output that contains the generator project, if any.</summary>
    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, GeneratorDirectory, $"{GeneratorDirectory}.csproj")))
                return directory.FullName;
        return Directory.GetCurrentDirectory();
    }
}
