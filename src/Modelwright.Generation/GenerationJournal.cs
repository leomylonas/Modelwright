using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>
/// Remembers how to undo each file operation of an apply so a failed apply can restore the files it had already written.
/// Restoration is best effort: it rewrites the previous bytes, so it does not restore file attributes or timestamps.
/// </summary>
internal sealed class GenerationJournal(GenerationPathPolicy policy)
{
    private readonly List<(string Path, Action Undo)> entries = [];

    /// <summary>The highest directory above <paramref name="fullPath"/>'s parent that does not exist yet, or null when the parent exists.</summary>
    internal static string? FirstMissingDirectory(string fullPath)
    {
        string? missing = null;
        for (var directory = Path.GetDirectoryName(fullPath); directory is not null && !Directory.Exists(directory); directory = Path.GetDirectoryName(directory))
            missing = directory;
        return missing;
    }

    /// <summary>Records a completed write of a file that did not exist.</summary>
    internal void Created(ValidatedGenerationPath path, string? createdDirectory) => entries.Add((path.RelativePath, () =>
    {
        File.Delete(path.FullPath);
        RemoveEmptyDirectories(Path.GetDirectoryName(path.FullPath)!, createdDirectory);
    }));

    /// <summary>Records a completed replacement of a file's previous bytes.</summary>
    internal void Replaced(ValidatedGenerationPath path, byte[] previous) => entries.Add((path.RelativePath, () => Restore(path, previous, overwrite: true)));

    /// <summary>Records a completed deletion of a file's previous bytes.</summary>
    internal void Deleted(ValidatedGenerationPath path, byte[] previous) => entries.Add((path.RelativePath, () => Restore(path, previous, overwrite: false)));

    /// <summary>Removes directories an operation created, deepest first, while they are empty.</summary>
    internal static void RemoveEmptyDirectories(string leaf, string? topCreated)
    {
        if (topCreated is null)
            return;
        for (var directory = leaf; directory.Length >= topCreated.Length; directory = Path.GetDirectoryName(directory)!)
        {
            if (!Directory.Exists(directory) || Directory.EnumerateFileSystemEntries(directory).Any())
                return;
            Directory.Delete(directory);
            if (directory == topCreated)
                return;
        }
    }

    /// <summary>Undoes the recorded operations newest first and reports each one that could not be undone.</summary>
    internal List<Diagnostic> Rollback()
    {
        List<Diagnostic> failures = [];
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var (path, undo) = entries[i];
            try
            {
                undo();
            }
            catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
            {
                failures.Add(GenerationFiles.IoError(path, new IOException($"Rolling back failed; the file may be left changed. {exception.Message}", exception)));
            }
        }
        entries.Clear();
        return failures;
    }

    private void Restore(ValidatedGenerationPath path, byte[] previous, bool overwrite)
    {
        if (GenerationFiles.Replace(policy, path, previous, overwrite) is { } blocked)
            throw new IOException(blocked.Message);
    }
}
