using System.Text.Json;
using System.Text.Json.Serialization;
using Modelwright.Core;
using ManifestReasons = Modelwright.Generation.GenerationDiagnostics.ManifestReasons;

namespace Modelwright.Generation;

/// <summary>The versioned on-disk record of managed destinations and their generated baselines.</summary>
internal sealed partial record GenerationManifest([property: JsonRequired] int Version, [property: JsonRequired] ManifestEntry[] Entries)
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
}
