using Modelwright.Core;
using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>The generation configuration shared by the builder and the commands it hosts.</summary>
internal sealed class GenerationRegistrations
{
    internal List<(string Name, Action<WorkspaceSnapshot, GenerationEmissionContext> Run)> Transformations { get; } = [];
    internal List<(IGenerationFormatter Formatter, FormatterStage Stage)> Formatters { get; } = [];

    /// <summary>Registered model patterns and schema destinations are protected or reserved without being repeated.</summary>
    internal static GenerationPathOptions Expand(GenerationPathOptions options, YamlWorkspaceBuilder yaml, IReadOnlyList<ModelSchema> schemas) =>
        options with
        {
            ModelPatterns = [.. options.ModelPatterns, .. yaml.Registrations.Select(registration => registration.Pattern)],
            SchemaPaths = [.. options.SchemaPaths, .. schemas.Select(schema => schema.Path)],
            ProtectedPaths = [.. options.ProtectedPaths, RootConfiguration.FileName],
        };

    /// <summary>Creates an engine whose schema candidates are the registered models' exported schemas.</summary>
    internal GenerationEngine CreateEngine(YamlWorkspaceBuilder yaml, GenerationPathOptions options, string root, GenerationLineEnding lineEnding)
    {
        var schemas = ModelSchemaExporter.Export(yaml);
        var engine = new GenerationEngine(Expand(options, yaml, schemas), root) { LineEnding = lineEnding };
        foreach (var schema in schemas)
            engine.RegisterSchema(schema.Path, schema.Text);
        foreach (var (name, run) in Transformations)
            engine.RegisterTransformation(name, run);
        foreach (var (formatter, stage) in Formatters)
            engine.RegisterFormatter(formatter, stage);
        return engine;
    }
}
