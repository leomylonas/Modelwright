using Modelwright.Core;
using PathReasons = Modelwright.Generation.GenerationDiagnostics.PathReasons;

namespace Modelwright.Generation;

/// <summary>Validates planned mutations and rechecks destinations immediately before application.</summary>
public sealed partial class GenerationPathPolicy
{
    private static readonly EnumerationOptions ExactName = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        MatchCasing = MatchCasing.CaseSensitive,
    };

    /// <summary>Checks that the root and destination still satisfy filesystem constraints.</summary>
    internal Diagnostic? Inspect(ValidatedGenerationPath destination) => Inspect(destination, destination.OriginalPath);

    /// <summary>Checks the destination, reporting any violation against <paramref name="reportedPath"/>.</summary>
    internal Diagnostic? Inspect(ValidatedGenerationPath destination, string reportedPath)
    {
        try
        {
            return (CheckRoot(Root) ?? CheckDestination(destination.RelativePath)) is { } violation
                ? GenerationDiagnostics.InvalidPath(reportedPath, violation)
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return GenerationDiagnostics.InvalidPath(reportedPath, PathReasons.CannotInspectDestination(exception));
        }
    }

    /// <summary>Rejects root components that have become links or non-directories since root resolution.</summary>
    private static string? CheckRoot(string root)
    {
        var current = Path.GetPathRoot(root)!;
        var rest = root.AsSpan(current.Length);
        if (rest.IsEmpty)
            return null;

        foreach (var range in rest.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Join(current, rest[range]);
            var attributes = GenerationFileSystem.GetAttributesIfPresent(current);
            if (attributes is null)
                return null;
            if ((attributes.Value & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                return PathReasons.InvalidRootComponent(current);
        }

        return null;
    }

    /// <summary>Checks that existing destination components have the right spelling and filesystem type without following links.</summary>
    private string? CheckDestination(string relativePath)
    {
        var parent = Root;
        var remaining = relativePath.AsSpan();
        while (true)
        {
            var separator = remaining.IndexOf('/');
            var name = (separator < 0 ? remaining : remaining[..separator]).ToString();
            var current = Path.Combine(parent, name);
            var attributes = GenerationFileSystem.GetAttributesIfPresent(current);
            if (attributes is null)
                return null; // Descendants of a missing component cannot exist.
            if ((attributes.Value & FileAttributes.ReparsePoint) != 0)
                return PathReasons.LinkedDestinationComponent(name);
            // An attribute lookup may succeed for a case alias; enumeration also requires the exact name.
            if (!Directory.EnumerateFileSystemEntries(parent, name, ExactName).Any())
                return PathReasons.AliasedDestinationComponent(name);

            var isDirectory = (attributes.Value & FileAttributes.Directory) != 0;
            if (separator < 0)
                return isDirectory ? PathReasons.FileDestinationIsDirectory : null;
            if (!isDirectory)
                return PathReasons.InvalidDestinationParent(name);

            parent = current;
            remaining = remaining[(separator + 1)..];
        }
    }
}
