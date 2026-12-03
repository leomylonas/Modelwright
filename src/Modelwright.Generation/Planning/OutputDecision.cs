using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>What planning does with one emitted output once its ownership has been matched.</summary>
internal enum OutputAction
{
    /// <summary>The destination exists unowned and the output is managed, so planning fails with <see cref="OutputDecision.Error"/>.</summary>
    Reject,

    /// <summary>A create-only output meets an existing unowned file: leave it alone, unread and unclaimed.</summary>
    SkipUnowned,

    /// <summary>A create-only output meets a file this manifest owned: keep its content as is and give up ownership.</summary>
    Release,

    /// <summary>A create-only output has no file to keep: render and write an unmanaged scaffold.</summary>
    Scaffold,

    /// <summary>A managed output: render, format, merge preserved regions and record its ownership.</summary>
    Write,
}

/// <summary>The outcome of <see cref="Decide"/>.</summary>
/// <param name="Action">The step planning takes.</param>
/// <param name="Error">The diagnostic of a <see cref="OutputAction.Reject"/>.</param>
/// <param name="MoveFrom">For a <see cref="OutputAction.Write"/>, the previous path of the same stable output identity, if it changed.</param>
/// <param name="OverwritesMovedSource">
/// For a <see cref="OutputAction.Write"/>, whether it replaces the file the manifest already owns at the destination rather than
/// following a moved identity or creating a new file. See <see cref="GenerationPlan"/> for how that orders application.
/// </param>
internal readonly record struct OutputDecision(OutputAction Action, Diagnostic? Error = null, string? MoveFrom = null, bool OverwritesMovedSource = false)
{
    /// <summary>Decides how to plan an output from what already exists, performing no rendering or I/O.</summary>
    /// <param name="path">The validated root-relative destination.</param>
    /// <param name="emission">The emitted output.</param>
    /// <param name="previous">The owned output this emission continues, by stable ID or by path, if any.</param>
    /// <param name="atDestination">The owned output currently recorded at the destination, if any.</param>
    /// <param name="unownedFileAtDestination">Whether a file exists at a destination that no manifest entry owns. Only meaningful without <paramref name="atDestination"/>.</param>
    internal static OutputDecision Decide(
        string path,
        GenerationEmission emission,
        OwnedOutput? previous,
        OwnedOutput? atDestination,
        bool unownedFileAtDestination
    )
    {
        if (atDestination is null && unownedFileAtDestination)
            return emission.Mode == OutputMode.CreateOnly
                ? new(OutputAction.SkipUnowned)
                : new(OutputAction.Reject, GenerationDiagnostics.UnownedDestination(path, emission.Transformation));

        if (emission.Mode == OutputMode.CreateOnly)
            return new(atDestination?.Content is null ? OutputAction.Scaffold : OutputAction.Release);

        var moveFrom = previous is not null && previous.Path.RelativePath != path ? previous.Path.RelativePath : null;
        return new(OutputAction.Write, MoveFrom: moveFrom, OverwritesMovedSource: previous is null && atDestination is not null);
    }
}
