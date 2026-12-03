using System.Security.Cryptography;
using System.Text;
using Modelwright.Core;

namespace Modelwright.Generation;

internal sealed partial record GenerationManifest
{
    private const string HashPrefix = "sha256:";

    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Hashes text as canonical UTF-8 so different line endings produce the same hash.</summary>
    internal static string HashText(ReadOnlySpan<char> text)
    {
        if (text.Contains('\r'))
            text = TextLines.NormalizeLf(text.ToString());
        var byteCount = Utf8.GetByteCount(text);
        Span<byte> bytes = byteCount <= 512 ? stackalloc byte[byteCount] : new byte[byteCount];
        Utf8.GetBytes(text, bytes);
        return Hash(bytes);
    }

    /// <summary>Encodes the SHA-256 digest of canonical UTF-8 bytes in the manifest's prefixed hex format.</summary>
    internal static string Hash(ReadOnlySpan<byte> normalizedUtf8)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(normalizedUtf8, digest);
        return HashPrefix + Convert.ToHexStringLower(digest);
    }

    /// <summary>Checks whether a string has the exact spelling of a manifest SHA-256 hash.</summary>
    private static bool IsHash(string? hash) =>
        hash is { Length: 71 }
        && hash.StartsWith(HashPrefix, StringComparison.Ordinal)
        && hash.AsSpan(HashPrefix.Length).IndexOfAnyExcept("0123456789abcdef") < 0;
}
