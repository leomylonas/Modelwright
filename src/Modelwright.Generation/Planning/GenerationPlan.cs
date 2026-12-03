using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>The planned filesystem effect at a destination.</summary>
public enum GenerationChangeKind
{
    /// <summary>Create a new file.</summary>
    Create,

    /// <summary>Replace an existing file.</summary>
    Update,

    /// <summary>Remove a stale or moved owned file from its old path.</summary>
    Delete,

    /// <summary>Leave an existing file as is.</summary>
    Unchanged,

    /// <summary>Write the new destination of a stable output identity.</summary>
    Move,
}

/// <summary>A planned file operation and its root-relative path.</summary>
/// <param name="Path">The root-relative destination.</param>
/// <param name="Kind">The filesystem effect at that destination.</param>
public sealed record GenerationChange(string Path, GenerationChangeKind Kind)
{
    /// <summary>The previous root-relative path of a moved output, otherwise absent.</summary>
    public string? PreviousPath { get; init; }
}

/// <summary>A read-only plan for the complete workspace, including its manifest.</summary>
/// <remarks>
/// Files are applied, listed and checked in one fixed order, whatever order planning produced them in:
/// outputs that are new or moved, then outputs that replace a file the manifest already owns in place, then schemas,
/// then deletions, and the manifest last. A move's old path is never touched before its new path is written, and a replaced file
/// that a move vacates is rewritten only after every move has landed. The manifest is last so a failure never advances it.
/// </remarks>
public sealed class GenerationPlan
{
    private readonly GenerationPathPolicy? policy;
    private readonly IReadOnlyList<PlannedFile> files;

    /// <summary>Captures planning diagnostics and projects the internal file snapshots into public changes.</summary>
    internal GenerationPlan(IEnumerable<Diagnostic> diagnostics, GenerationPathPolicy? policy = null, IReadOnlyList<PlannedFile>? files = null)
    {
        this.policy = policy;
        this.files = files is null ? [] : files.OrderBy(file => file.ApplyStage).ToArray();
        Diagnostics = Diagnostic.Sorted(diagnostics);
        IsValid = !Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Changes = ChangesOf(file => true);
        SchemaChanges = ChangesOf(file => file.Kind == GenerationDestinationKind.Schema);
    }

    /// <summary>Planned changes, with the manifest last.</summary>
    public IReadOnlyList<GenerationChange> Changes { get; }

    /// <summary>The planned changes at registered schema destinations, including those left unchanged.</summary>
    public IReadOnlyList<GenerationChange> SchemaChanges { get; }

    /// <summary>Projects the files that have a planned change and match the filter into public changes.</summary>
    private IReadOnlyList<GenerationChange> ChangesOf(Func<PlannedFile, bool> filter) =>
        Array.AsReadOnly(
            files
                .Where(file => file.Change.HasValue && filter(file))
                .Select(file => new GenerationChange(file.Path.RelativePath, file.Change.GetValueOrDefault()) { PreviousPath = file.PreviousPath })
                .ToArray()
        );

    /// <summary>Counts of the changes by what they affect: emitted outputs, schemas, the manifest and deletions.</summary>
    public GenerationPlanSummary Summary => GenerationPlanSummary.Create(files);

    /// <summary>Model and generation diagnostics collected during planning.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Whether planning succeeded without a blocking diagnostic.</summary>
    public bool IsValid { get; }

    /// <summary>Tests freshness without writing: the plan's diagnostics plus a GEN009 error for every file the plan would write, move or delete.</summary>
    /// <remarks>The check succeeds only if the result contains no error. An invalid plan returns its own diagnostics.</remarks>
    public IReadOnlyList<Diagnostic> Check()
    {
        if (!IsValid)
            return Diagnostics;

        var result = new List<Diagnostic>(Diagnostics);
        foreach (var file in files)
            if (GenerationDiagnostics.OutOfDateFile(file) is { } diagnostic)
                result.Add(diagnostic);

        return Diagnostic.Sorted(result);
    }

    /// <summary>
    /// Applies a valid plan and returns diagnostics. Stops at the first failure without advancing the manifest.
    /// Completed filesystem changes are not undone after a failure or cancellation.
    /// </summary>
    public IReadOnlyList<Diagnostic> Apply(CancellationToken cancellationToken = default)
    {
        if (!IsValid)
            return Diagnostics;

        // Preflight the complete snapshot before making any writes, including the manifest and unchanged files.
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = file.Path;
            if (policy!.Inspect(path, path.RelativePath) is { } diagnostic)
                return Failure(diagnostic);

            try
            {
                if (
                    file.SkipsUnowned
                        ? GenerationFileSystem.GetAttributesIfPresent(path.FullPath) is null
                        : !GenerationFiles.Matches(path.FullPath, file.Existing)
                )
                    return Failure(GenerationDiagnostics.FileChangedAfterPlanning(path.RelativePath));
            }
            catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
            {
                return Failure(GenerationDiagnostics.IoError(path.RelativePath, exception));
            }
        }

        foreach (var file in files)
        {
            if (file.Change is null or GenerationChangeKind.Unchanged)
                continue;

            try
            {
                // Recheck path safety immediately before each operation, even after preflight.
                cancellationToken.ThrowIfCancellationRequested();
                var path = file.Path;
                if (policy!.Inspect(path, path.RelativePath) is { } diagnostic)
                    return Failure(diagnostic);

                if (file.Change == GenerationChangeKind.Delete)
                    File.Delete(path.FullPath);
                else if (GenerationFiles.Replace(policy, path, file.Desired!, overwrite: file.Existing is not null) is { } blocked)
                    return Failure(blocked);
            }
            catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
            {
                return Failure(GenerationDiagnostics.IoError(file.Path.RelativePath, exception));
            }
        }

        return Diagnostics;
    }

    /// <summary>Returns the planning diagnostics and the first application error in deterministic order.</summary>
    private IReadOnlyList<Diagnostic> Failure(Diagnostic diagnostic) => Diagnostic.Sorted(Diagnostics.Append(diagnostic));
}

/// <summary>Pairs the planned destination with the bytes expected before and after application.</summary>
internal sealed record PlannedFile(ValidatedGenerationPath Path, GenerationDestinationKind Kind, byte[]? Existing, byte[]? Desired, string? PreviousPath = null)
{
    internal GenerationChangeKind? Change { get; private init; } =
        Desired is null
            ? Existing is null
                ? null
                : GenerationChangeKind.Delete
            : PreviousPath is not null
                ? GenerationChangeKind.Move
                : Existing is null
                    ? GenerationChangeKind.Create
                    : Existing.AsSpan().SequenceEqual(Desired)
                        ? GenerationChangeKind.Unchanged
                        : GenerationChangeKind.Update;

    internal bool SkipsUnowned { get; private init; }

    /// <summary>Whether this write replaces the file the manifest already owns at its destination, which a move may be vacating.</summary>
    internal bool OverwritesMovedSource { get; init; }

    /// <summary>The position in the fixed application order documented on <see cref="GenerationPlan"/>; equal stages keep planning order.</summary>
    internal ApplyStages ApplyStage =>
        Kind == GenerationDestinationKind.Manifest ? ApplyStages.Manifest
        : Desired is null && !SkipsUnowned ? ApplyStages.Delete
        : Kind == GenerationDestinationKind.Schema ? ApplyStages.Schema
        : OverwritesMovedSource ? ApplyStages.OverwritesMovedSource
        : ApplyStages.NewOrMoved;

    /// <summary>The stages of the application order documented on <see cref="GenerationPlan"/>, in that order.</summary>
    internal enum ApplyStages
    {
        NewOrMoved,
        OverwritesMovedSource,
        Schema,
        Delete,
        Manifest,
    }

    /// <summary>Records an existing unowned create-only destination without reading or claiming its content.</summary>
    internal static PlannedFile SkipUnowned(ValidatedGenerationPath path) =>
        new(path, GenerationDestinationKind.Output, null, null) { Change = GenerationChangeKind.Unchanged, SkipsUnowned = true };
}
