namespace Modelwright.Generation;

/// <summary>Controls ownership and updating of a generated file.</summary>
public enum GenerationMode
{
    /// <summary>Replaces the complete owned file after validating its integrity.</summary>
    Overwrite,
    /// <summary>Replaces generated structure and disabled bodies while retaining enabled region bodies.</summary>
    PreserveRegions,
    /// <summary>Creates a file only if absent and does not retain ownership.</summary>
    CreateOnly
}

/// <summary>Collects a transformation's text outputs without writing to disk.</summary>
public sealed class GenerationEmissionContext
{
    private readonly List<GenerationEmission> emissions;
    private readonly string transformation;

    internal GenerationEmissionContext(List<GenerationEmission> emissions, string transformation) =>
        (this.emissions, this.transformation) = (emissions, transformation);

    /// <summary>Emits already-rendered text for a root-relative destination.</summary>
    public void Emit(string path, string text, GenerationMode mode = GenerationMode.Overwrite, string? template = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        Emit(path, () => text, mode, template);
    }

    /// <summary>Emits a render delegate to evaluate during planning, after destinations have been collected.</summary>
    public void Emit(string path, Func<string> render, GenerationMode mode = GenerationMode.Overwrite, string? template = null)
    {
        ArgumentNullException.ThrowIfNull(render);
        if (mode is not (GenerationMode.Overwrite or GenerationMode.PreserveRegions or GenerationMode.CreateOnly))
            throw new ArgumentOutOfRangeException(nameof(mode));

        emissions.Add(new(path, render, mode, transformation, template));
    }
}

internal sealed record GenerationEmission(string Path, Func<string> Render, GenerationMode Mode, string Transformation, string? Template);
