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
    Move
}

/// <summary>A planned file operation and its root-relative path.</summary>
public sealed record GenerationChange(string Path, GenerationChangeKind Kind)
{
    /// <summary>The previous root-relative path of a moved output, otherwise absent.</summary>
    public string? PreviousPath { get; init; }
}

/// <summary>A read-only plan for the complete workspace, including its manifest.</summary>
public sealed class GenerationPlan
{
    private readonly GenerationPathPolicy? policy;
    private readonly IReadOnlyList<PlannedFile> files;

    internal GenerationPlan(IEnumerable<Diagnostic> diagnostics, GenerationPathPolicy? policy = null, IReadOnlyList<PlannedFile>? files = null)
    {
        this.policy = policy;
        this.files = files ?? [];
        Diagnostics = Diagnostic.Sorted(diagnostics);
        IsValid = !Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Changes = Array.AsReadOnly(this.files.Where(file => file.Change.HasValue)
            .Select(file => new GenerationChange(file.Path.RelativePath, file.Change.GetValueOrDefault()) { PreviousPath = file.PreviousPath })
            .ToArray());
    }

    /// <summary>Planned changes, with the manifest last.</summary>
    public IReadOnlyList<GenerationChange> Changes { get; }
    /// <summary>Counts of the changes by what they affect: emitted artefacts, schemas, the manifest and deletions.</summary>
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
        {
            var message = file.Change switch
            {
                GenerationChangeKind.Create => file.Kind == GenerationDestinationKind.Manifest ? "The ownership manifest is missing." : "The expected file is missing.",
                GenerationChangeKind.Update => file.Kind == GenerationDestinationKind.Manifest ? "The ownership manifest is out of date." : "The file is out of date.",
                GenerationChangeKind.Move => $"The file has moved from '{file.PreviousPath}' and is out of date.",
                GenerationChangeKind.Delete => "The file is stale and would be deleted.",
                _ => null
            };
            if (message is not null)
                result.Add(new("GEN009", DiagnosticSeverity.Error, message, Path: file.Path.RelativePath));
        }

        return Diagnostic.Sorted(result);
    }

    /// <summary>
    /// Applies a valid plan and returns diagnostics. If a write fails or is cancelled part way, the operations already completed are
    /// undone best effort: files are rewritten with their previous bytes, created files and empty created directories are removed,
    /// and each operation that cannot be undone is reported as an extra <c>GEN013</c>. A failed manifest write therefore leaves
    /// the previous manifest and outputs. Limits: attributes and timestamps of restored files and directories are not preserved,
    /// concurrent edits by other processes are not detected during the rollback, and a crash or kill mid-apply cannot be undone.
    /// </summary>
    public IReadOnlyList<Diagnostic> Apply(CancellationToken cancellationToken = default)
    {
        if (!IsValid)
            return Diagnostics;

        // Preflight the complete snapshot before making any writes, including the manifest and unchanged files.
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!policy!.TryValidate(file.Path.RelativePath, file.Kind, out var path, out var diagnostic))
                return Failure(diagnostic);

            try
            {
                if (file.SkipsUnowned
                    ? GenerationFileSystem.GetAttributesIfPresent(path.FullPath) is null
                    : !GenerationFiles.Matches(path.FullPath, file.Existing))
                    return Failure(new("GEN015", DiagnosticSeverity.Error, "The file changed after planning; generate a new plan.",
                        Path: path.RelativePath));
            }
            catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
            {
                return Failure(GenerationFiles.IoError(path.RelativePath, exception));
            }
        }

        // A failure after the first write restores what was written, so the tree is never left half-applied.
        var journal = new GenerationJournal(policy!);
        IReadOnlyList<Diagnostic> Abort(Diagnostic diagnostic) => Diagnostic.Sorted(Diagnostics.Append(diagnostic).Concat(journal.Rollback()));

        foreach (var file in files)
        {
            if (file.Change is null or GenerationChangeKind.Unchanged)
                continue;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!policy!.TryValidate(file.Path.RelativePath, file.Kind, out var path, out var diagnostic))
                    return Abort(diagnostic);

                if (file.Change == GenerationChangeKind.Delete)
                {
                    File.Delete(path.FullPath);
                    journal.Deleted(path, file.Existing!);
                    continue;
                }

                var created = GenerationJournal.FirstMissingDirectory(path.FullPath);
                try
                {
                    if (GenerationFiles.Replace(policy, path, file.Desired!, overwrite: file.Existing is not null) is { } blocked)
                    {
                        GenerationJournal.RemoveEmptyDirectories(Path.GetDirectoryName(path.FullPath)!, created);
                        return Abort(blocked);
                    }
                }
                catch
                {
                    TryRemoveDirectories(path.FullPath, created);
                    throw;
                }

                if (file.Existing is null)
                    journal.Created(path, created);
                else
                    journal.Replaced(path, file.Existing);
            }
            catch (OperationCanceledException)
            {
                journal.Rollback();
                throw;
            }
            catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
            {
                return Abort(GenerationFiles.IoError(file.Path.RelativePath, exception));
            }
        }

        return Diagnostics;
    }

    private static void TryRemoveDirectories(string fullPath, string? created)
    {
        try
        {
            GenerationJournal.RemoveEmptyDirectories(Path.GetDirectoryName(fullPath)!, created);
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            // The caller is already reporting the original failure; an empty leftover directory is harmless.
        }
    }

    private IReadOnlyList<Diagnostic> Failure(Diagnostic diagnostic) => Diagnostic.Sorted(Diagnostics.Append(diagnostic));
}

internal sealed record PlannedFile(ValidatedGenerationPath Path, GenerationDestinationKind Kind, byte[]? Existing, byte[]? Desired,
    string? PreviousPath = null)
{
    internal GenerationChangeKind? Change { get; private init; } = Desired is null
        ? Existing is null ? null : GenerationChangeKind.Delete
        : PreviousPath is not null ? GenerationChangeKind.Move
        : Existing is null ? GenerationChangeKind.Create
        : Existing.AsSpan().SequenceEqual(Desired) ? GenerationChangeKind.Unchanged : GenerationChangeKind.Update;

    internal bool SkipsUnowned { get; private init; }

    internal static PlannedFile SkipUnowned(ValidatedGenerationPath path) =>
        new(path, GenerationDestinationKind.Output, null, null)
        {
            Change = GenerationChangeKind.Unchanged,
            SkipsUnowned = true
        };
}