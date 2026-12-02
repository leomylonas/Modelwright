namespace Modelwright.Generation;

/// <summary>Controls ownership and updating of a generated file.</summary>
public enum GenerationMode
{
    /// <summary>Replaces the complete owned file after validating its integrity.</summary>
    Overwrite,

    /// <summary>Replaces generated structure and disabled bodies while retaining enabled region bodies.</summary>
    PreserveRegions,

    /// <summary>Creates a file only if absent and does not retain ownership.</summary>
    CreateOnly,
}

/// <summary>Collects a transformation's text outputs without writing to disk.</summary>
public sealed class GenerationEmissionContext
{
    private readonly List<GenerationEmission> emissions;
    private readonly string transformation;

    internal GenerationEmissionContext(
        List<GenerationEmission> emissions,
        string transformation,
        IServiceProvider? services
    ) => (this.emissions, this.transformation, Services) = (emissions, transformation, services);

    /// <summary>The scoped services shared with CLI validators, or the provider supplied to the generation engine.</summary>
    /// <remarks>Available during planning, including deferred rendering. Null when no provider was supplied.</remarks>
    public IServiceProvider? Services { get; }

    /// <summary>Emits already-rendered text for a root-relative destination.</summary>
    /// <param name="path">Root-relative destination.</param>
    /// <param name="text">Generated text.</param>
    /// <param name="mode">How the output is owned and updated.</param>
    /// <param name="template">Optional template provenance.</param>
    /// <param name="stableId">Optional case-sensitive identity used to track managed output moves. Ignored for create-only outputs.</param>
    public void Emit(
        string path,
        string text,
        GenerationMode mode = GenerationMode.Overwrite,
        string? template = null,
        string? stableId = null
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        Emit(path, () => text, mode, template, stableId);
    }

    /// <summary>Emits a render delegate to evaluate during planning, after destinations have been collected.</summary>
    /// <param name="path">Root-relative destination.</param>
    /// <param name="render">Delegate that returns the generated text.</param>
    /// <param name="mode">How the output is owned and updated.</param>
    /// <param name="template">Optional template provenance.</param>
    /// <param name="stableId">Optional case-sensitive identity used to track managed output moves. Ignored for create-only outputs.</param>
    public void Emit(
        string path,
        Func<string> render,
        GenerationMode mode = GenerationMode.Overwrite,
        string? template = null,
        string? stableId = null
    )
    {
        ArgumentNullException.ThrowIfNull(render);
        if (
            mode
            is not (
                GenerationMode.Overwrite
                or GenerationMode.PreserveRegions
                or GenerationMode.CreateOnly
            )
        )
            throw new ArgumentOutOfRangeException(nameof(mode));

        emissions.Add(
            new(
                path,
                render,
                mode,
                transformation,
                template,
                mode == GenerationMode.CreateOnly ? null : stableId
            )
        );
    }
}

internal sealed record GenerationEmission(
    string Path,
    Func<string> Render,
    GenerationMode Mode,
    string Transformation,
    string? Template,
    string? StableId
);
