using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Modelwright.Core;
using ManifestReasons = Modelwright.Generation.GenerationDiagnostics.ManifestReasons;

namespace Modelwright.Generation;

/// <summary>The versioned on-disk record of managed destinations and their generated baselines.</summary>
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

    /// <summary>Loads and validates manifest entries, optionally inspecting all of their destinations on disk.</summary>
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
            error = GenerationDiagnostics.DuplicateStableOutputId(exception.StableId, manifestPath.RelativePath);
            return false;
        }
        catch (JsonException exception)
        {
            error = GenerationDiagnostics.InvalidOwnershipManifest(manifestPath, exception.Message);
            return false;
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            error = GenerationDiagnostics.IoError(manifestPath.OriginalPath, exception);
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
                error = GenerationDiagnostics.InvalidOwnershipManifest(manifestPath, ManifestReasons.NonCanonicalOwnedPath(entry.Path));
                return false;
            }
            ownedPaths[index] = path;
        }

        if (GenerationPathPolicy.ValidateDistinct(ownedPaths) is { } collision)
        {
            error = GenerationDiagnostics.InvalidOwnershipManifest(manifestPath, ManifestReasons.InconsistentOwnership(collision));
            return false;
        }

        manifest = new(content, entries, ownedPaths);
        error = null;
        return true;
    }

    /// <summary>Reports an invalid owned path as an error in the manifest that declared it.</summary>
    private static Diagnostic InvalidOwnedPath(ValidatedGenerationPath manifestPath, string path, Diagnostic error) =>
        GenerationDiagnostics.InvalidOwnershipManifest(manifestPath, ManifestReasons.InvalidOwnedPath(path, error));

    internal readonly record struct LoadedManifest(byte[]? Content, ManifestEntry[] Entries, ValidatedGenerationPath[] OwnedPaths);

    /// <summary>Reads entries from the supported manifest version, treating an absent manifest as empty ownership.</summary>
    private static ManifestEntry[] Parse(byte[]? content)
    {
        if (content is null)
            return [];

        var manifest = JsonSerializer.Deserialize<GenerationManifest>(content, Json) ?? throw new JsonException(ManifestReasons.ManifestIsNotObject);
        if (manifest.Version != CurrentVersion)
            throw new JsonException(ManifestReasons.UnsupportedVersion(manifest.Version, CurrentVersion));
        if (manifest.Entries is null)
            throw new JsonException(ManifestReasons.EntriesAreNotArray);
        HashSet<string>? stableIds = null;
        foreach (var entry in manifest.Entries)
        {
            // Only region-preserving entries carry body baselines, including an empty map when there are no regions.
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
                throw new JsonException(ManifestReasons.InvalidEntry(entry?.Path));
            if (entry.StableId is { } id && !(stableIds ??= new(StringComparer.Ordinal)).Add(id))
                throw new DuplicateStableOutputIdException(id);
        }

        return manifest.Entries;
    }

    /// <summary>Serializes entries in the supplied order as UTF-8 JSON with a final LF.</summary>
    internal static byte[] Write(IEnumerable<ManifestEntry> entries) =>
        Utf8.GetBytes(JsonSerializer.Serialize(new GenerationManifest(CurrentVersion, entries.ToArray()), Json) + "\n");

    /// <summary>Records an overwrite output using a hash of its entire canonical content.</summary>
    internal static ManifestEntry Overwrite(string path, GenerationEmission emission, ReadOnlySpan<byte> canonical) =>
        new(path, ManifestMode.Overwrite, emission.Transformation, emission.Template, Hash(canonical), StableId: emission.StableId);

    /// <summary>Records a derived schema using a hash of its entire canonical content.</summary>
    internal static ManifestEntry Schema(string path, ReadOnlySpan<byte> canonical) => new(path, ManifestMode.Schema, "schema", null, Hash(canonical));

    /// <summary>Records a region-preserving output using separate hashes for its structure and generated bodies.</summary>
    internal static ManifestEntry PreserveRegions(
        string path,
        GenerationEmission emission,
        string structuralHash,
        SortedDictionary<string, string> regionBaselines
    ) => new(path, ManifestMode.PreserveRegions, emission.Transformation, emission.Template, structuralHash, regionBaselines, emission.StableId);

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
    /// <summary>Reads a manifest mode using its exact serialized name.</summary>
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

        throw new JsonException(ManifestReasons.InvalidEntryMode);
    }

    /// <summary>Writes a manifest mode using its stable on-disk name.</summary>
    public override void Write(Utf8JsonWriter writer, ManifestMode value, JsonSerializerOptions options) =>
        writer.WriteStringValue(
            value switch
            {
                ManifestMode.Overwrite => "overwrite",
                ManifestMode.PreserveRegions => "preserveRegions",
                ManifestMode.Schema => "schema",
                _ => throw new JsonException(ManifestReasons.InvalidEntryMode),
            }
        );
}

/// <summary>Signals a duplicate stable ID while reading ownership so it can be diagnosed separately from other manifest errors.</summary>
internal sealed class DuplicateStableOutputIdException(string stableId) : JsonException(GenerationDiagnostics.DuplicateStableOutputIdMessage(stableId))
{
    internal string StableId { get; } = stableId;
}
