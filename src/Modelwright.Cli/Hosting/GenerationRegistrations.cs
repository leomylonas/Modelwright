using Modelwright.Core;
using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>The generation configuration shared by the builder and the commands it hosts.</summary>
internal sealed class GenerationRegistrations
{
    internal List<(string Name, Action<WorkspaceSnapshot, GenerationEmissionContext> Run)> Transformations { get; } = [];
    internal List<(Func<IServiceProvider, IGenerationFormatter> Resolve, FormatterStage Stage)> Formatters { get; } = [];

    /// <summary>Creates an engine that renders registered schemas only when planning needs them.</summary>
    internal GenerationEngine CreateEngine(YamlWorkspaceBuilder yaml, GenerationPathOptions options, string root, GenerationLineEnding lineEnding)
    {
        var schemas = ModelSchemaExporter.Destinations(yaml);
        var engine = new GenerationEngine(options.WithYamlInputs(yaml, schemas.Select(schema => schema.SchemaPath)), root) { LineEnding = lineEnding };
        foreach (var (path, rootType) in schemas)
            engine.RegisterSchema(path, () => ModelSchemaExporter.Export(rootType));
        return engine;
    }

    /// <summary>Registers full-workspace generation extensions using the invocation's service scope.</summary>
    internal void RegisterExtensions(GenerationEngine engine, IServiceProvider services)
    {
        foreach (var (name, run) in Transformations)
            engine.RegisterTransformation(name, run);
        foreach (var (resolve, stage) in Formatters)
            engine.RegisterFormatter(resolve(services), stage);
    }
}

/// <summary>Configures generation paths for a YAML workspace without running a CLI command.</summary>
public static class YamlGenerationPaths
{
    /// <summary>
    /// Adds YAML model discovery patterns and the root configuration file to input protection, and reserves the registered schema destinations.
    /// </summary>
    /// <remarks>Preserves existing path settings and does not read model documents or render schemas.</remarks>
    /// <exception cref="InvalidOperationException">Different root types share one schema destination.</exception>
    public static GenerationPathOptions WithYamlInputs(this GenerationPathOptions options, YamlWorkspaceBuilder yaml) =>
        options.WithYamlInputs(yaml, ModelSchemaExporter.Paths(yaml));

    internal static GenerationPathOptions WithYamlInputs(this GenerationPathOptions options, YamlWorkspaceBuilder yaml, IEnumerable<string> schemaPaths) =>
        options with
        {
            ModelPatterns = [.. options.ModelPatterns, .. yaml.Registrations.Select(registration => registration.Pattern)],
            SchemaPaths = [.. options.SchemaPaths, .. schemaPaths],
            ProtectedPaths = [.. options.ProtectedPaths, RootConfiguration.FileName],
        };
}
