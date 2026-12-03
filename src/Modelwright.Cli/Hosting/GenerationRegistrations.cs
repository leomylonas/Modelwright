using Modelwright.Core;
using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>The generation configuration shared by the builder and the commands it hosts.</summary>
internal sealed class GenerationRegistrations
{
    internal List<(string Name, Action<WorkspaceSnapshot, GenerationEmissionContext> Run)> Transformations { get; } = [];
    internal List<(Func<IServiceProvider, IGenerationFormatter> Resolve, FormatterStage Stage)> Formatters { get; } = [];

    /// <summary>Registered model patterns and schema destinations are protected or reserved without being repeated.</summary>
    private static GenerationPathOptions Expand(GenerationPathOptions options, YamlWorkspaceBuilder yaml, IEnumerable<string> schemaPaths) =>
        options with
        {
            ModelPatterns = [.. options.ModelPatterns, .. yaml.Registrations.Select(registration => registration.Pattern)],
            SchemaPaths = [.. options.SchemaPaths, .. schemaPaths],
            ProtectedPaths = [.. options.ProtectedPaths, RootConfiguration.FileName],
        };

    /// <summary>
    /// The expansion for commands that only need paths: schema destinations come from the registrations without rendering any schema text.
    /// Shared destinations fail exactly as the schema export does.
    /// </summary>
    /// <exception cref="InvalidOperationException">Different root types share one schema destination.</exception>
    internal static GenerationPathOptions ExpandPaths(GenerationPathOptions options, YamlWorkspaceBuilder yaml) =>
        Expand(options, yaml, ModelSchemaExporter.Paths(yaml));

    /// <summary>Creates an engine whose schema candidates are the registered models' exported schemas.</summary>
    internal GenerationEngine CreateEngine(YamlWorkspaceBuilder yaml, GenerationPathOptions options, string root, GenerationLineEnding lineEnding)
    {
        var schemas = ModelSchemaExporter.Export(yaml);
        var engine = new GenerationEngine(Expand(options, yaml, schemas.Select(schema => schema.Path)), root) { LineEnding = lineEnding };
        foreach (var schema in schemas)
            engine.RegisterSchema(schema.Path, schema.Text);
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
