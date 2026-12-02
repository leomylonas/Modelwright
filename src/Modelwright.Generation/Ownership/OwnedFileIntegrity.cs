using System.Text;
using Modelwright.Core;

namespace Modelwright.Generation;

internal static class OwnedFileIntegrity
{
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
            return StructureModified(entry);
        }

        string hash;
        if (entry.Mode == ManifestMode.PreserveRegions)
        {
            text = GenerationManifest.Normalize(text);
            var parsed = ProtectedRegionParser.Parse(text, entry.Path);
            if (parsed.Diagnostics.Count != 0)
                return parsed.Diagnostics[0] with { Transformation = entry.Transformation };
            regions = new(text, parsed.Regions);
            hash = regions.StructuralHash();
        }
        else
        {
            hash = text.Contains('\r') ? GenerationManifest.HashText(text) : GenerationManifest.Hash(content);
            if (
                hash != entry.StructuralHash
                && entry.Mode != ManifestMode.Schema
                && ProtectedRegionParser.Parse(GenerationManifest.Normalize(text), entry.Path).Diagnostics is [var error, ..]
            )
                return error with { Transformation = entry.Transformation };
        }

        if (hash != entry.StructuralHash)
            return StructureModified(entry);
        if (
            regions is not null
            && (regions.Regions.Count != entry.RegionBaselines!.Count || regions.Regions.Any(region => !entry.RegionBaselines.ContainsKey(region.Id)))
        )
            return GenerationManifest.Error(manifestPath, $"Region baselines do not match the owned structure of '{entry.Path}'.");
        return null;
    }

    private static Diagnostic StructureModified(ManifestEntry entry) =>
        new("GEN001", DiagnosticSeverity.Error, "The owned file differs from its generated structure.", Path: entry.Path, Transformation: entry.Transformation);
}
