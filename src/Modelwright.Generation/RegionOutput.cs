using System.Text;
using Modelwright.Core;

namespace Modelwright.Generation;

internal sealed record RegionOutput(string Text, IReadOnlyList<ProtectedRegion> Regions)
{
    internal string StructuralHash()
    {
        if (Regions.Count == 0)
            return GenerationManifest.HashText(Text);

        var structure = new StringBuilder();
        var offset = 0;
        foreach (var region in Regions)
        {
            var token = region.EnabledToken.Start.Value;
            structure.Append(Text.AsSpan(offset, token - offset));
            structure.Append("false");
            var afterToken = region.EnabledToken.End.Value;
            structure.Append(Text.AsSpan(afterToken, region.Body.Start.Value - afterToken));
            offset = region.Body.End.Value;
        }
        structure.Append(Text.AsSpan(offset));
        return GenerationManifest.HashText(structure.ToString());
    }

    internal SortedDictionary<string, string> Baselines(RegionOutput defaults)
    {
        var baselines = new SortedDictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < Regions.Count; i++)
        {
            var region = Regions[i];
            // Enabled content may be custom; its baseline always comes from the staged template.
            var body = region.Enabled
                ? defaults.Text.AsSpan()[defaults.Regions[i].Body]
                : Text.AsSpan()[region.Body];
            baselines.Add(region.Id, GenerationManifest.HashText(body));
        }
        return baselines;
    }

    internal string Merge(
        RegionOutput previous,
        string path,
        string transformation,
        List<Diagnostic> diagnostics
    )
    {
        if (previous.Regions.Count == 0)
            return Text;

        var byId = previous.Regions.ToDictionary(region => region.Id, StringComparer.Ordinal);
        StringBuilder? merged = null;
        var offset = 0;
        foreach (var region in Regions)
        {
            if (!byId.Remove(region.Id, out var existing))
                continue;

            var defaultBody = Text.AsSpan()[region.Body];
            var body = existing.Enabled ? previous.Text.AsSpan()[existing.Body] : defaultBody;

            if (existing.Enabled == region.Enabled && body.SequenceEqual(defaultBody))
                continue;

            merged ??= new StringBuilder(Text.Length);
            var token = region.EnabledToken.Start.Value;
            merged.Append(Text.AsSpan(offset, token - offset));
            merged.Append(existing.Enabled ? "true" : "false");
            var afterToken = region.EnabledToken.End.Value;
            merged.Append(Text.AsSpan(afterToken, region.Body.Start.Value - afterToken));
            merged.Append(body);
            offset = region.Body.End.Value;
        }

        WarnOfRemovedRegions(byId.Values, path, transformation, diagnostics);
        return merged is null ? Text : merged.Append(Text.AsSpan(offset)).ToString();
    }

    internal void WarnOfResetRegions(
        ManifestEntry priorEntry,
        ManifestEntry entry,
        List<Diagnostic> diagnostics
    )
    {
        foreach (var region in Regions)
        {
            if (region.Enabled || !entry.RegionBaselines!.TryGetValue(region.Id, out var finalHash))
                continue;

            var existingHash = GenerationManifest.HashText(Text.AsSpan()[region.Body]);
            if (existingHash != priorEntry.RegionBaselines![region.Id] && existingHash != finalHash)
                diagnostics.Add(
                    new(
                        "GEN002",
                        DiagnosticSeverity.Warning,
                        $"Modified disabled region '{region.Id}' was reset to its generated default.",
                        Path: entry.Path,
                        Identifier: region.Id,
                        Transformation: entry.Transformation
                    )
                );
        }
    }

    internal static void WarnOfRemovedRegions(
        IEnumerable<ProtectedRegion> regions,
        string path,
        string transformation,
        List<Diagnostic> diagnostics
    )
    {
        foreach (var region in regions)
        {
            if (region.Enabled)
                diagnostics.Add(
                    new(
                        "GEN005",
                        DiagnosticSeverity.Warning,
                        $"Enabled region '{region.Id}' was removed.",
                        Path: path,
                        Identifier: region.Id,
                        Transformation: transformation
                    )
                );
        }
    }

    internal void WarnOfStaleDeletion(ManifestEntry entry, List<Diagnostic> diagnostics)
    {
        var enabled = Regions.Where(region => region.Enabled).Select(region => region.Id).ToArray();
        if (enabled.Length != 0)
            diagnostics.Add(
                new(
                    "GEN010",
                    DiagnosticSeverity.Warning,
                    $"Stale file will be deleted with {enabled.Length} enabled {(enabled.Length == 1 ? "region" : "regions")}: {string.Join(", ", enabled)}.",
                    Path: entry.Path,
                    Transformation: entry.Transformation
                )
            );
    }
}
