using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Modelwright.Core;

namespace Modelwright.Generation;

internal sealed record GenerationManifest([property: JsonRequired] int Version, [property: JsonRequired] ManifestEntry[] Entries)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        WriteIndented = true,
        NewLine = "\n",
        Converters = { new ManifestModeConverter() },
    };
    private const int CurrentVersion = 1;
    private const string HashPrefix = "sha256:";

    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static bool TryLoad(
        GenerationPathPolicy policy,
        ValidatedGenerationPath manifestPath,
        bool inspectOwnedPaths,
        CancellationToken cancellationToken,
        out LoadedManifest manifest,
        [NotNullWhen(false)] out Diagnostic? error
    )
    {
        manifest = default;
        byte[]? content;
        ManifestEntry[] entries;
        try
        {
            content = GenerationFiles.Read(manifestPath.FullPath);
            entries = Parse(content);
        }
        catch (DuplicateStableOutputIdException exception)
        {
            error = exception.ToDiagnostic(manifestPath.RelativePath);
            return false;
        }
        catch (JsonException exception)
        {
            error = Error(manifestPath, exception.Message);
            return false;
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            error = GenerationFiles.IoError(manifestPath.OriginalPath, exception);
            return false;
        }

        ValidatedGenerationPath[] ownedPaths = entries.Length == 0 ? [] : new ValidatedGenerationPath[entries.Length];
        for (var index = 0; index < entries.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[index];
            ValidatedGenerationPath? path;
            if (inspectOwnedPaths)
            {
                if (!policy.TryValidate(entry.Path, policy.OwnedKind(entry), out path, out error))
                {
                    if (!GenerationPathPolicy.TryNormalizeFilePath(entry.Path, out _))
                        error = InvalidOwnedPath(manifestPath, entry.Path, error);
                    return false;
                }
            }
            // Standalone validation inspects only the files it selects after checking the whole manifest.
            else if (!policy.TryDescribeOwnershipPath(entry, out path, out error))
            {
                error = InvalidOwnedPath(manifestPath, entry.Path, error);
                return false;
            }

            if (path.RelativePath != entry.Path)
            {
                error = Error(manifestPath, $"Owned path '{entry.Path}' is not canonical.");
                return false;
            }
            ownedPaths[index] = path;
        }

        if (GenerationPathPolicy.ValidateDistinct(ownedPaths) is { } collision)
        {
            error = Error(manifestPath, $"Inconsistent ownership at '{collision.Path}': {collision.Message}");
            return false;
        }

        manifest = new(content, entries, ownedPaths);
        error = null;
        return true;
    }

    private static Diagnostic InvalidOwnedPath(ValidatedGenerationPath manifestPath, string path, Diagnostic error) =>
        Error(manifestPath, $"Invalid owned path '{path}': {error.Message}");

    internal static Diagnostic Error(ValidatedGenerationPath path, string message) =>
        new("GEN012", DiagnosticSeverity.Error, $"Invalid ownership manifest: {message}", Path: path.RelativePath);

    internal readonly record struct LoadedManifest(byte[]? Content, ManifestEntry[] Entries, ValidatedGenerationPath[] OwnedPaths);

    private static ManifestEntry[] Parse(byte[]? content)
    {
        if (content is null)
            return [];

        var manifest = JsonSerializer.Deserialize<GenerationManifest>(content, Json) ?? throw new JsonException("The manifest must be a JSON object.");
        if (manifest.Version != CurrentVersion)
            throw new JsonException($"Unsupported manifest version {manifest.Version}; expected {CurrentVersion}.");
        if (manifest.Entries is null)
            throw new JsonException("The manifest entries must be an array.");
        HashSet<string>? stableIds = null;
        foreach (var entry in manifest.Entries)
        {
            if (
                entry is null
                || entry.Path is null
                || string.IsNullOrWhiteSpace(entry.Transformation)
                || !IsHash(entry.StructuralHash)
                || (
                    entry.Mode switch
                    {
                        ManifestMode.Overwrite or ManifestMode.Schema => entry.RegionBaselines is not null,
                        ManifestMode.PreserveRegions => entry.RegionBaselines is null
                            || entry.RegionBaselines.Any(pair => !ProtectedRegionMarkers.IsValidId(pair.Key) || !IsHash(pair.Value)),
                        _ => true,
                    }
                )
            )
                throw new JsonException($"Invalid manifest entry for '{entry?.Path}'.");
            if (entry.StableId is { } id && !(stableIds ??= new(StringComparer.Ordinal)).Add(id))
                throw new DuplicateStableOutputIdException(id);
        }

        return manifest.Entries;
    }

    internal static byte[] Write(IEnumerable<ManifestEntry> entries) =>
        Utf8.GetBytes(JsonSerializer.Serialize(new GenerationManifest(CurrentVersion, entries.ToArray()), Json) + "\n");

    internal static ManifestEntry Overwrite(string path, GenerationEmission emission, ReadOnlySpan<byte> canonical) =>
        new(path, ManifestMode.Overwrite, emission.Transformation, emission.Template, Hash(canonical), StableId: emission.StableId);

    internal static ManifestEntry Schema(string path, ReadOnlySpan<byte> canonical) => new(path, ManifestMode.Schema, "schema", null, Hash(canonical));

    internal static ManifestEntry PreserveRegions(
        string path,
        GenerationEmission emission,
        string structuralHash,
        SortedDictionary<string, string> regionBaselines
    ) => new(path, ManifestMode.PreserveRegions, emission.Transformation, emission.Template, structuralHash, regionBaselines, emission.StableId);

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

    private static bool IsHash(string? hash) =>
        hash is { Length: 71 }
        && hash.StartsWith(HashPrefix, StringComparison.Ordinal)
        && hash.AsSpan(HashPrefix.Length).IndexOfAnyExcept("0123456789abcdef") < 0;
}

internal sealed record ManifestEntry(
    [property: JsonRequired] string Path,
    [property: JsonRequired] ManifestMode Mode,
    [property: JsonRequired] string Transformation,
    string? Template,
    [property: JsonRequired] string StructuralHash,
    IReadOnlyDictionary<string, string>? RegionBaselines = null,
    string? StableId = null
);

internal enum ManifestMode
{
    Overwrite,
    PreserveRegions,
    Schema,
}

internal sealed class ManifestModeConverter : JsonConverter<ManifestMode>
{
    public override ManifestMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            if (reader.ValueTextEquals("overwrite"u8))
                return ManifestMode.Overwrite;
            if (reader.ValueTextEquals("preserveRegions"u8))
                return ManifestMode.PreserveRegions;
            if (reader.ValueTextEquals("schema"u8))
                return ManifestMode.Schema;
        }

        throw new JsonException("Invalid manifest entry mode.");
    }

    public override void Write(Utf8JsonWriter writer, ManifestMode value, JsonSerializerOptions options) =>
        writer.WriteStringValue(
            value switch
            {
                ManifestMode.Overwrite => "overwrite",
                ManifestMode.PreserveRegions => "preserveRegions",
                ManifestMode.Schema => "schema",
                _ => throw new JsonException("Invalid manifest entry mode."),
            }
        );
}

internal sealed class DuplicateStableOutputIdException(string stableId) : JsonException($"Duplicate stable output ID '{stableId}'.")
{
    internal Diagnostic ToDiagnostic(string path) => CreateDiagnostic(stableId, path);

    internal static Diagnostic CreateDiagnostic(string stableId, string path, string? transformation = null) =>
        new("GEN016", DiagnosticSeverity.Error, $"Duplicate stable output ID '{stableId}'.", Path: path, Identifier: stableId, Transformation: transformation);
}
