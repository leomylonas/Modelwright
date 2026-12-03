using System.Text.Json;
using System.Text.Json.Serialization;
using ManifestReasons = Modelwright.Generation.GenerationDiagnostics.ManifestReasons;

namespace Modelwright.Generation;

internal sealed record ManifestEntry(
    [property: JsonRequired] string Path,
    [property: JsonRequired] ManifestMode Mode,
    [property: JsonRequired] string Transformation,
    string? Template,
    [property: JsonRequired] string StructuralHash,
    IReadOnlyDictionary<string, string>? RegionBaselines = null,
    string? StableId = null
);

/// <summary>The recorded kind of a manifest entry: the <see cref="OutputMode"/>s that keep ownership, plus derived schemas. Create-only outputs are never recorded.</summary>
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
