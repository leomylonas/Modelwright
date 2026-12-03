namespace Modelwright.Generation;

/// <summary>Collects a transformation's text outputs without writing to disk.</summary>
public sealed class GenerationEmissionContext
{
    private readonly List<GenerationEmission> emissions;
    private readonly string transformation;

    /// <summary>Associates a transformation with the shared emission list and its planning services.</summary>
    internal GenerationEmissionContext(List<GenerationEmission> emissions, string transformation, IServiceProvider? services) =>
        (this.emissions, this.transformation, Services) = (emissions, transformation, services);

    /// <summary>The scoped services shared with CLI validators, or the provider supplied to the generation engine.</summary>
    /// <remarks>Available during planning, including deferred rendering. Null when no provider was supplied.</remarks>
    public IServiceProvider? Services { get; }

    /// <summary>Emits already-rendered text for a root-relative destination.</summary>
    /// <param name="path">Root-relative destination.</param>
    /// <param name="text">Generated text.</param>
    /// <param name="mode">How the output is owned and updated.</param>
    /// <param name="template">Optional template provenance.</param>
    /// <param name="stableId">Optional case-sensitive identity used to track managed output moves. Ignored for create-only outputs.</param>
    public void Emit(string path, string text, OutputMode mode = OutputMode.Overwrite, string? template = null, string? stableId = null)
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
    public void Emit(string path, Func<string> render, OutputMode mode = OutputMode.Overwrite, string? template = null, string? stableId = null)
    {
        ArgumentNullException.ThrowIfNull(render);
        if (mode is not (OutputMode.Overwrite or OutputMode.PreserveRegions or OutputMode.CreateOnly))
            throw new ArgumentOutOfRangeException(nameof(mode));

        emissions.Add(new(path, render, mode, transformation, template, mode == OutputMode.CreateOnly ? null : stableId));
    }
}

internal sealed record GenerationEmission(string Path, Func<string> Render, OutputMode Mode, string Transformation, string? Template, string? StableId);
