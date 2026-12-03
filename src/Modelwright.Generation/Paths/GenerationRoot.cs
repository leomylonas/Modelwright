namespace Modelwright.Generation;

/// <summary>Resolves the repository root once, before discovery and planning.</summary>
public static class GenerationRoot
{
    /// <summary>Chooses the command-line root, configured default, or working directory, then resolves directory links.</summary>
    public static string Resolve(string? commandLineRoot = null, string? defaultRoot = null)
    {
        var workingDirectory = Directory.GetCurrentDirectory();
        var root = Path.GetFullPath(commandLineRoot ?? defaultRoot ?? workingDirectory, workingDirectory);
        return ResolveDirectories(root, remainingLinks: 40);
    }

    /// <summary>Resolves links in an absolute root path with a hop limit, leaving missing components in place.</summary>
    private static string ResolveDirectories(string path, int remainingLinks)
    {
        var current = Path.GetPathRoot(path)!;
        var rest = path[current.Length..];
        foreach (var segment in rest.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            var attributes = GenerationFileSystem.GetAttributesIfPresent(current);
            if (attributes is null)
                continue;

            if (attributes.Value.HasFlag(FileAttributes.ReparsePoint))
            {
                var target = remainingLinks > 0 ? Directory.ResolveLinkTarget(current, returnFinalTarget: false) : null;
                if (target is null)
                    throw new IOException($"Cannot resolve generation root link '{current}'.");
                // Resolve the target's own parents before walking the rest of the original path.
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
    /// <summary>Reads filesystem attributes, returning null only when the path or a parent is missing.</summary>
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
