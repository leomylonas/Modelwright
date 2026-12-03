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
/// Files are applied, listed and checked in one fixed order: outputs other than those reassigning an owned path,
/// then outputs reassigning an owned path, schemas, deletions, and the manifest. An output reassigns an owned path
/// when a prior manifest entry owns its destination but does not match the output's identity. This keeps any move's
/// source intact until its new destination is written. The manifest is last so a failure never advances it.
/// </remarks>
public sealed class GenerationPlan
{
    private sealed record ReadyState(GenerationPathPolicy Policy, IReadOnlyList<PlannedFile> Files);

    private readonly ReadyState? ready;

    /// <summary>Captures planning diagnostics and projects the internal file snapshots into public changes.</summary>
    private GenerationPlan(IEnumerable<Diagnostic> diagnostics, ReadyState? ready)
    {
        this.ready = ready;
        Diagnostics = Diagnostic.Sorted(diagnostics);
        Changes = ready is null ? [] : ChangesOf(ready.Files, file => true);
        SchemaChanges = ready is null ? [] : ChangesOf(ready.Files, file => file.Kind == GenerationDestinationKind.Schema);
    }

    /// <summary>Captures diagnostics without exposing partially planned writes.</summary>
    internal static GenerationPlan Blocked(IEnumerable<Diagnostic> diagnostics) => new(diagnostics, null);

    /// <summary>Captures the policy and complete file snapshots in application order.</summary>
    internal static GenerationPlan Ready(IEnumerable<Diagnostic> diagnostics, GenerationPathPolicy policy, IReadOnlyList<PlannedFile> files) =>
        new(diagnostics, new(policy, files.OrderBy(file => file.Stage).ToArray()));

    /// <summary>Planned changes, with the manifest last.</summary>
    public IReadOnlyList<GenerationChange> Changes { get; }

    /// <summary>The planned changes at registered schema destinations, including those left unchanged.</summary>
    public IReadOnlyList<GenerationChange> SchemaChanges { get; }

    /// <summary>Projects the files that have a planned change and match the filter into public changes.</summary>
    private static IReadOnlyList<GenerationChange> ChangesOf(IReadOnlyList<PlannedFile> files, Func<PlannedFile, bool> filter) =>
        Array.AsReadOnly(
            files
                .Where(file => file.Change.HasValue && filter(file))
                .Select(file => new GenerationChange(file.Path.RelativePath, file.Change.GetValueOrDefault()) { PreviousPath = file.PreviousPath })
                .ToArray()
        );

    /// <summary>Counts of the changes by what they affect: emitted outputs, schemas, the manifest and deletions.</summary>
    public GenerationPlanSummary Summary => GenerationPlanSummary.Create(ready?.Files ?? []);

    /// <summary>Model and generation diagnostics collected during planning.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Whether planning succeeded without a blocking diagnostic.</summary>
    public bool IsValid => ready is not null;

    /// <summary>Tests freshness without writing: the plan's diagnostics plus a GEN009 error for every file the plan would write, move or delete.</summary>
    /// <remarks>The check succeeds only if the result contains no error. An invalid plan returns its own diagnostics.</remarks>
    public IReadOnlyList<Diagnostic> Check()
    {
        if (ready is not { } plan)
            return Diagnostics;

        var result = new List<Diagnostic>(Diagnostics);
        foreach (var file in plan.Files)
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
        if (ready is not { } plan)
            return Diagnostics;
        var (policy, files) = plan;

        // Preflight the complete snapshot before making any writes, including the manifest and unchanged files.
        // Each staged name is chosen here so the name that passes the policy is the name that is written.
        var stagingNames = new string?[files.Count];
        for (var index = 0; index < files.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = files[index];
            var path = file.Path;
            if (policy.Inspect(path, path.RelativePath) is { } diagnostic)
                return Failure(diagnostic);

            if (file.WritesBytes)
            {
                stagingNames[index] = GenerationFiles.NewStagingName();
                if (GenerationFiles.CheckStaging(policy, path, stagingNames[index]!) is { } staging)
                    return Failure(staging);
            }

            if (RecheckState(file) is { } changed)
                return Failure(changed);
        }

        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index];
            if (file.Change is null or GenerationChangeKind.Unchanged)
                continue;

            try
            {
                // Recheck path safety immediately before each operation, even after preflight.
                cancellationToken.ThrowIfCancellationRequested();
                var path = file.Path;
                if (policy.Inspect(path, path.RelativePath) is { } diagnostic)
                    return Failure(diagnostic);

                // Recheck content too, so an edit made after preflight is reported instead of overwritten or deleted.
                if (RecheckState(file) is { } changed)
                    return Failure(changed);

                if (file.Change == GenerationChangeKind.Delete)
                    File.Delete(path.FullPath);
                else
                    GenerationFiles.Replace(path, stagingNames[index]!, file.Desired!, overwrite: file.Existing is not null);
            }
            catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
            {
                return Failure(GenerationDiagnostics.IoError(file.Path.RelativePath, exception));
            }
        }

        return Diagnostics;
    }

    /// <summary>Compares the destination with its planned state, returning a diagnostic if it changed or cannot be read.</summary>
    private static Diagnostic? RecheckState(PlannedFile file)
    {
        var path = file.Path;
        try
        {
            var unchanged = file.SkipsUnowned
                ? GenerationFileSystem.GetAttributesIfPresent(path.FullPath) is not null
                : GenerationFiles.Matches(path.FullPath, file.Existing);
            return unchanged ? null : GenerationDiagnostics.FileChangedAfterPlanning(path.RelativePath);
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            return GenerationDiagnostics.IoError(path.RelativePath, exception);
        }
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

    /// <summary>Whether applying this file writes its desired bytes through a staged sibling.</summary>
    internal bool WritesBytes => Change is not (null or GenerationChangeKind.Unchanged or GenerationChangeKind.Delete);

    /// <summary>Whether this output writes to a manifest-owned path without continuing that path's recorded output.</summary>
    internal bool ReassignsOwnedPath { get; init; }

    /// <summary>The position in the fixed application order documented on <see cref="GenerationPlan"/>; equal stages keep planning order.</summary>
    internal ApplyStage Stage =>
        Kind == GenerationDestinationKind.Manifest ? ApplyStage.Manifest
        : Desired is null && !SkipsUnowned ? ApplyStage.Delete
        : Kind == GenerationDestinationKind.Schema ? ApplyStage.Schema
        : ReassignsOwnedPath ? ApplyStage.ReassignOutputPath
        : ApplyStage.Output;

    /// <summary>The stages of the application order documented on <see cref="GenerationPlan"/>, in that order.</summary>
    internal enum ApplyStage
    {
        Output,
        ReassignOutputPath,
        Schema,
        Delete,
        Manifest,
    }

    /// <summary>Records an existing unowned create-only destination without reading or claiming its content.</summary>
    internal static PlannedFile SkipUnowned(ValidatedGenerationPath path) =>
        new(path, GenerationDestinationKind.Output, null, null) { Change = GenerationChangeKind.Unchanged, SkipsUnowned = true };
}
