using Microsoft.Extensions.DependencyInjection;
using Modelwright.Core;
using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>Registers models, validators and configuration for a consumer's generator executable.</summary>
/// <example>
/// <code>
/// return new CliBuilder()
///     .RegisterModel&lt;Library&gt;("models/**/*.yaml", "schemas/library.schema.json")
///     .AddValidator&lt;Book, BookValidator&gt;()
///     .Build()
///     .Run(args);
/// </code>
/// </example>
public sealed class CliBuilder
{
    /// <summary>The default manifest destination, relative to the root.</summary>
    public const string DefaultManifestPath = ".modelwright/manifest.json";

    private string? defaultRoot;
    private readonly GenerationRegistrations generation = new();
    private GenerationPathOptions paths = new(DefaultManifestPath);

    /// <summary>Configures YAML model registration, programmatic models and workspace behaviour.</summary>
    public YamlWorkspaceBuilder Yaml { get; } = new();

    /// <summary>Registers services shared by validators and transformations within each CLI planning scope.</summary>
    public IServiceCollection Services => Yaml.Workspace.Services;

    /// <summary>Registers a root type with a document discovery pattern and schema destination.</summary>
    public CliBuilder RegisterModel<T>(
        string pattern,
        string schemaPath,
        DocumentCardinality cardinality = DocumentCardinality.Collection
    )
        where T : class
    {
        Yaml.RegisterModel<T>(pattern, schemaPath, cardinality);
        return this;
    }

    /// <summary>Runs a DI-resolved validator on every element assignable to <typeparamref name="T"/>.</summary>
    public CliBuilder AddValidator<T, TValidator>()
        where T : class
        where TValidator : class, IModelValidator<T>
    {
        Yaml.Workspace.AddValidator<T, TValidator>();
        return this;
    }

    /// <summary>Runs a DI-resolved validator once per workspace build.</summary>
    public CliBuilder AddWorkspaceValidator<TValidator>()
        where TValidator : class, IWorkspaceValidator
    {
        Yaml.Workspace.AddWorkspaceValidator<TValidator>();
        return this;
    }

    /// <summary>Registers a transformation that emits text outputs from the validated workspace, run in registration order.</summary>
    public CliBuilder AddTransformation(
        string name,
        Action<WorkspaceSnapshot, GenerationEmissionContext> transformation
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(transformation);
        generation.Transformations.Add((name, transformation));
        return this;
    }

    /// <summary>Registers a formatter applied while planning, in registration order within its stage.</summary>
    public CliBuilder AddFormatter(
        IGenerationFormatter formatter,
        FormatterStage stage = FormatterStage.AfterMerge
    )
    {
        ArgumentNullException.ThrowIfNull(formatter);
        generation.Formatters.Add((formatter, stage));
        return this;
    }

    /// <summary>Sets the root used when <c>--root</c> is not given. Without either, the working directory is the root.</summary>
    public CliBuilder UseDefaultRoot(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        defaultRoot = root;
        return this;
    }

    /// <summary>
    /// Sets the manifest, protected and allowed paths. Registered model patterns and schema destinations are
    /// protected or reserved automatically, so they need not be repeated.
    /// </summary>
    public CliBuilder UsePaths(GenerationPathOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        paths = options;
        return this;
    }

    /// <summary>Creates the host. Registrations made afterwards are still visible to it.</summary>
    public CliHost Build() => new(Yaml, defaultRoot, () => paths, generation);
}
