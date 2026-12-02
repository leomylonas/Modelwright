using System.Text;
using Modelwright.Core;

namespace Modelwright.Generation;

internal static class OwnedFileIntegrity
{
    /// <summary>Reads an owned file and checks its structure if present, leaving missing-file handling to the caller.</summary>
    internal static Diagnostic? ReadAndCheck(
        ManifestEntry entry,
        ValidatedGenerationPath manifestPath,
        ValidatedGenerationPath path,
        out byte[]? content,
        out RegionOutput? regions
    )
    {
        content = GenerationFiles.Read(path.FullPath);
        if (content is not null)
            return Check(entry, manifestPath, content, out regions);
        regions = null;
        return null;
    }

    /// <summary>Verifies the content against its manifest entry and returns parsed regions for preserved-region outputs.</summary>
    private static Diagnostic? Check(ManifestEntry entry, ValidatedGenerationPath manifestPath, byte[] content, out RegionOutput? regions)
    {
        regions = null;
        string text;
        try
        {
            text = GenerationManifest.Utf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return GenerationDiagnostics.OwnedStructureChanged(entry);
        }

        string hash;
        if (entry.Mode == ManifestMode.PreserveRegions)
        {
            text = TextLines.NormalizeLf(text);
            var parsed = ProtectedRegionParser.Parse(text, entry.Path);
            if (parsed.Diagnostics.Count != 0)
                return parsed.Diagnostics[0] with { Transformation = entry.Transformation };
            regions = new(text, parsed.Regions);
            hash = regions.StructuralHash();
        }
        else
        {
            hash = text.Contains('\r') ? GenerationManifest.HashText(text) : GenerationManifest.Hash(content);
            // For changed overwrite outputs, report malformed markers before the generic hash mismatch.
            if (
                hash != entry.StructuralHash
                && entry.Mode != ManifestMode.Schema
                && ProtectedRegionParser.Parse(TextLines.NormalizeLf(text), entry.Path).Diagnostics is [var error, ..]
            )
                return error with { Transformation = entry.Transformation };
        }

        if (hash != entry.StructuralHash)
            return GenerationDiagnostics.OwnedStructureChanged(entry);
        // Once the hash confirms the structure, a mismatch in region IDs means the manifest is inconsistent.
        if (
            regions is not null
            && (regions.Regions.Count != entry.RegionBaselines!.Count || regions.Regions.Any(region => !entry.RegionBaselines.ContainsKey(region.Id)))
        )
            return GenerationDiagnostics.InvalidOwnershipManifest(manifestPath, GenerationDiagnostics.ManifestReasons.MismatchedRegionBaselines(entry.Path));
        return null;
    }
}
