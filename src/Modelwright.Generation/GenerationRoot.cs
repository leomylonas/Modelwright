namespace Modelwright.Generation;

/// <summary>Resolves the repository root once, before discovery and planning.</summary>
public static class GenerationRoot
{
    /// <summary>Chooses the command-line root, configured default, or working directory, then resolves directory links.</summary>
    public static string Resolve(string? commandLineRoot = null, string? defaultRoot = null)
    {
        var workingDirectory = Directory.GetCurrentDirectory();
        var root = Path.GetFullPath(
            commandLineRoot ?? defaultRoot ?? workingDirectory,
            workingDirectory
        );
        return ResolveDirectories(root, remainingLinks: 40);
    }

    private static string ResolveDirectories(string path, int remainingLinks)
    {
        var current = Path.GetPathRoot(path)!;
        var rest = path[current.Length..];
        foreach (
            var segment in rest.Split(
                Path.DirectorySeparatorChar,
                StringSplitOptions.RemoveEmptyEntries
            )
        )
        {
            current = Path.Combine(current, segment);
            var attributes = GenerationFileSystem.GetAttributesIfPresent(current);
            if (attributes is null)
                continue;

            if (attributes.Value.HasFlag(FileAttributes.ReparsePoint))
            {
                var target =
                    remainingLinks > 0
                        ? Directory.ResolveLinkTarget(current, returnFinalTarget: false)
                        : null;
                if (target is null)
                    throw new IOException($"Cannot resolve generation root link '{current}'.");
                current = ResolveDirectories(target.FullName, --remainingLinks);
            }
            else if (!attributes.Value.HasFlag(FileAttributes.Directory))
            {
                throw new IOException($"Generation root component '{current}' is not a directory.");
            }
        }

        return current;
    }
}

internal static class GenerationFileSystem
{
    internal static FileAttributes? GetAttributesIfPresent(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
