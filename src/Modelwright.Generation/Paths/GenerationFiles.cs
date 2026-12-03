using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Modelwright.Core;

namespace Modelwright.Generation;

internal static class GenerationFiles
{
    /// <summary>Reads a file snapshot, returning null if the file or a parent is absent.</summary>
    internal static byte[]? Read(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Checks a destination against its planned bytes or expected absence.</summary>
    internal static bool Matches(string path, byte[]? expected)
    {
        if (expected is null)
            return GenerationFileSystem.GetAttributesIfPresent(path) is null;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
            if (stream.Length != expected.Length)
                return false;

            // Compare in bounded chunks instead of allocating a second full snapshot.
            Span<byte> buffer = stackalloc byte[4096];
            for (var remaining = expected.AsSpan(); !remaining.IsEmpty; )
            {
                var block = buffer[..Math.Min(buffer.Length, remaining.Length)];
                if (stream.ReadAtLeast(block, block.Length, false) != block.Length || !block.SequenceEqual(remaining[..block.Length]))
                    return false;
                remaining = remaining[block.Length..];
            }

            return stream.ReadByte() == -1;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Checks the staged sibling of a destination against protected and reserved paths, returning a diagnostic if staging is forbidden.</summary>
    /// <remarks>Staged names are random and never reused, so omitting <paramref name="name"/> checks a representative one.</remarks>
    internal static Diagnostic? CheckStaging(GenerationPathPolicy policy, ValidatedGenerationPath path, string? name = null)
    {
        name ??= $".modelwright-{Guid.NewGuid():N}.tmp";
        var relativeDirectory = path.RelativePath.AsSpan(0, path.RelativePath.LastIndexOf('/') + 1);
        return policy.CheckTemporaryPath(string.Concat(relativeDirectory, name));
    }

    /// <summary>Writes a temporary sibling and moves it into place, returning a diagnostic if staging is forbidden.</summary>
    internal static Diagnostic? Replace(GenerationPathPolicy policy, ValidatedGenerationPath path, byte[] bytes, bool overwrite)
    {
        var name = $".modelwright-{Guid.NewGuid():N}.tmp";
        if (CheckStaging(policy, path, name) is { } blocked)
            return blocked;

        var parent = Path.GetDirectoryName(path.FullPath)!;
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent, name);
        // Complete the write on the same filesystem before exposing the final path to readers.
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
                stream.Write(bytes);
            MoveIntoPlace(temporary, path.FullPath, overwrite);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }

        return null;
    }

    /// <summary>Moves a staged file to its destination, trying Windows replacement semantics when needed.</summary>
    private static void MoveIntoPlace(string source, string destination, bool overwrite)
    {
        try
        {
            File.Move(source, destination, overwrite);
        }
        catch (UnauthorizedAccessException) when (overwrite && OperatingSystem.IsWindows())
        {
            // MoveFileEx refuses an open destination even when readers share delete access.
            // A POSIX rename swaps the directory entry without changing what those readers see.
            if (!TryReplaceWindowsFile(source, destination))
                throw;
        }
    }

    /// <summary>Attempts a Windows rename with POSIX replacement semantics, returning false if that operation is unsupported.</summary>
    private static bool TryReplaceWindowsFile(string source, string destination)
    {
        const uint deleteAccess = 0x00010000;
        const uint openReparsePoint = 0x00200000;
        const int fileRenameInfoEx = 22;
        const int replaceIfExists = 0x1;
        const int posixSemantics = 0x2;
        const int errorInvalidParameter = 87;

        using var handle = CreateFile(
            WindowsLongPath(source),
            deleteAccess,
            FileShare.ReadWrite | FileShare.Delete,
            IntPtr.Zero,
            FileMode.Open,
            openReparsePoint,
            IntPtr.Zero
        );
        if (handle.IsInvalid)
            throw WindowsIoError(Marshal.GetLastPInvokeError());

        // FILE_RENAME_INFO: DWORD flags, aligned null HANDLE, DWORD byte count, inline UTF-16 name.
        var nameLengthOffset = 2 * IntPtr.Size;
        var nameOffset = nameLengthOffset + sizeof(int);
        var name = MemoryMarshal.AsBytes(WindowsLongPath(destination).AsSpan());
        var info = new byte[nameOffset + name.Length + sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(info, replaceIfExists | posixSemantics);
        BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(nameLengthOffset), name.Length);
        name.CopyTo(info.AsSpan(nameOffset));

        if (SetFileInformationByHandle(handle, fileRenameInfoEx, info, info.Length))
            return true;

        var error = Marshal.GetLastPInvokeError();
        // Filesystems without FileRenameInfoEx support can reject it with ERROR_INVALID_PARAMETER.
        if (error == errorInvalidParameter)
            return false;

        throw WindowsIoError(error);
    }

    /// <summary>Adds extended-length Windows syntax to long paths that do not already use a device prefix.</summary>
    private static string WindowsLongPath(string path)
    {
        if (
            path.Length < 260
            || path.StartsWith(@"\\?\", StringComparison.Ordinal)
            || path.StartsWith(@"\\.\", StringComparison.Ordinal)
            || path.StartsWith(@"\??\", StringComparison.Ordinal)
        )
            return path;

        return path.StartsWith(@"\\", StringComparison.Ordinal) ? string.Concat(@"\\?\UNC\", path.AsSpan(2)) : @"\\?\" + path;
    }

    /// <summary>Wraps a Win32 failure as an I/O exception while retaining the native error details.</summary>
    private static IOException WindowsIoError(int errorCode)
    {
        var error = new Win32Exception(errorCode);
        return new IOException(error.Message, error);
    }

    /// <summary>Opens the file handle used for a native Windows rename.</summary>
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string path,
        uint desiredAccess,
        FileShare shareMode,
        IntPtr securityAttributes,
        FileMode creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile
    );

    /// <summary>Applies a file-information buffer to an open Windows handle.</summary>
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, byte[] information, int bufferSize);

    /// <summary>Identifies filesystem exceptions that can be reported as generation diagnostics.</summary>
    internal static bool IsIoFailure(Exception exception) => exception is IOException or UnauthorizedAccessException;
}
