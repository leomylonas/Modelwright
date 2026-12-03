namespace Modelwright.Generation;

/// <summary>A destination with its portable manifest spelling and native absolute path.</summary>
public sealed class ValidatedGenerationPath
{
    /// <summary>Retains the supplied spelling for diagnostics alongside the normalized relative and absolute paths.</summary>
    internal ValidatedGenerationPath(string originalPath, string relativePath, string fullPath) =>
        (OriginalPath, RelativePath, FullPath) = (originalPath, relativePath, fullPath);

    internal string OriginalPath { get; }

    /// <summary>The root-relative path with forward slashes, for persistence.</summary>
    public string RelativePath { get; }

    /// <summary>The native absolute path, for filesystem access after revalidation.</summary>
    public string FullPath { get; }
}
