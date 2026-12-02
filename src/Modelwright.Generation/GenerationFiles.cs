using Modelwright.Core;

namespace Modelwright.Generation;

internal static class GenerationFiles
{
    internal static byte[]? Read(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception exception)
            when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal static bool Matches(string path, byte[]? expected)
    {
        if (expected is null)
            return GenerationFileSystem.GetAttributesIfPresent(path) is null;

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 1
            );
            if (stream.Length != expected.Length)
                return false;

            Span<byte> buffer = stackalloc byte[4096];
            for (var remaining = expected.AsSpan(); !remaining.IsEmpty; )
            {
                var block = buffer[..Math.Min(buffer.Length, remaining.Length)];
                if (
                    stream.ReadAtLeast(block, block.Length, false) != block.Length
                    || !block.SequenceEqual(remaining[..block.Length])
                )
                    return false;
                remaining = remaining[block.Length..];
            }

            return stream.ReadByte() == -1;
        }
        catch (Exception exception)
            when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    internal static Diagnostic? Replace(
        GenerationPathPolicy policy,
        ValidatedGenerationPath path,
        byte[] bytes,
        bool overwrite
    )
    {
        var name = $".modelwright-{Guid.NewGuid():N}.tmp";
        var relativeDirectory = path.RelativePath.AsSpan(0, path.RelativePath.LastIndexOf('/') + 1);
        if (policy.CheckTemporaryPath(string.Concat(relativeDirectory, name)) is { } blocked)
            return blocked;

        var parent = Path.GetDirectoryName(path.FullPath)!;
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent, name);
        var stream = new FileStream(
            temporary,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None
        );
        try
        {
            using (stream)
                stream.Write(bytes);
            File.Move(temporary, path.FullPath, overwrite);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }

        return null;
    }

    internal static bool IsIoFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException;

    internal static Diagnostic IoError(string? path, Exception exception) =>
        new(
            "GEN013",
            DiagnosticSeverity.Error,
            $"Generation filesystem operation failed: {exception.Message}",
            Path: path
        );
}
