using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Modelwright.Generation;

internal sealed record GenerationManifest([property: JsonRequired] int Version, [property: JsonRequired] ManifestEntry[] Entries)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        WriteIndented = true
    };
    private const int CurrentVersion = 1;
    private const string HashPrefix = "sha256:";
    private const string OverwriteMode = "overwrite";
    internal const string PreserveRegionsMode = "preserveRegions";

    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static ManifestEntry[] Read(byte[]? content)
    {
        if (content is null)
            return [];

        var manifest = JsonSerializer.Deserialize<GenerationManifest>(content, Json)
            ?? throw new JsonException("The manifest must be a JSON object.");
        if (manifest.Version != CurrentVersion)
            throw new JsonException($"Unsupported manifest version {manifest.Version}; expected {CurrentVersion}.");
        if (manifest.Entries is null)
            throw new JsonException("The manifest entries must be an array.");
        foreach (var entry in manifest.Entries)
        {
            if (entry is null || entry.Path is null || string.IsNullOrWhiteSpace(entry.Transformation) ||
                !IsHash(entry.StructuralHash) || (entry.Mode switch
                {
                    OverwriteMode => entry.RegionBaselines is not null,
                    PreserveRegionsMode => entry.RegionBaselines is null ||
                        entry.RegionBaselines.Any(pair => !ProtectedRegionMarkers.IsValidId(pair.Key) || !IsHash(pair.Value)),
                    _ => true
                }))
                throw new JsonException($"Invalid manifest entry for '{entry?.Path}'.");
        }

        return manifest.Entries;
    }

    internal static byte[] Write(IEnumerable<ManifestEntry> entries) =>
        Utf8.GetBytes(JsonSerializer.Serialize(new GenerationManifest(CurrentVersion, entries.ToArray()), Json) + "\n");

    internal static ManifestEntry Overwrite(string path, GenerationEmission emission, byte[] content) =>
        new(path, OverwriteMode, emission.Transformation, emission.Template, Hash(content));

    internal static ManifestEntry PreserveRegions(string path, GenerationEmission emission, string structuralHash,
        SortedDictionary<string, string> regionBaselines) =>
        new(path, PreserveRegionsMode, emission.Transformation, emission.Template, structuralHash, regionBaselines);

    internal static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    internal static string HashText(ReadOnlySpan<char> text)
    {
        if (text.Contains('\r'))
            text = Normalize(text.ToString());
        var byteCount = Utf8.GetByteCount(text);
        Span<byte> bytes = byteCount <= 512 ? stackalloc byte[byteCount] : new byte[byteCount];
        Utf8.GetBytes(text, bytes);
        return Hash(bytes);
    }

    internal static string Hash(ReadOnlySpan<byte> normalizedUtf8)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(normalizedUtf8, digest);
        return HashPrefix + Convert.ToHexStringLower(digest);
    }

    private static bool IsHash(string? hash) => hash is { Length: 71 } && hash.StartsWith(HashPrefix, StringComparison.Ordinal) &&
        hash.AsSpan(HashPrefix.Length).IndexOfAnyExcept("0123456789abcdef") < 0;
}

internal sealed record ManifestEntry(
    [property: JsonRequired] string Path,
    [property: JsonRequired] string Mode,
    [property: JsonRequired] string Transformation,
    string? Template,
    [property: JsonRequired] string StructuralHash,
    IReadOnlyDictionary<string, string>? RegionBaselines = null);
