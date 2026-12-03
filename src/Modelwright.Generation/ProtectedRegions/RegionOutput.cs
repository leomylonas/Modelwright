using System.Text;
using Modelwright.Core;

namespace Modelwright.Generation;

internal sealed record RegionOutput(string Text, IReadOnlyList<ProtectedRegion> Regions)
{
    /// <summary>Hashes generated structure while ignoring region bodies and enabled states.</summary>
    internal string StructuralHash()
    {
        if (Regions.Count == 0)
            return GenerationManifest.HashText(Text);

        var structure = new StringBuilder();
        var offset = 0;
        // Keep marker syntax and IDs in the hash, but canonicalize the enabled token and skip the body.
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

    /// <summary>Hashes generated defaults for the final regions rather than storing hashes of user edits.</summary>
    internal SortedDictionary<string, string> Baselines(RegionOutput defaults)
    {
        var baselines = new SortedDictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < Regions.Count; i++)
        {
            var region = Regions[i];
            // Enabled content may be custom; its baseline always comes from the staged template.
            var body = region.Enabled ? defaults.Text.AsSpan()[defaults.Regions[i].Body] : Text.AsSpan()[region.Body];
            baselines.Add(region.Id, GenerationManifest.HashText(body));
        }
        return baselines;
    }

    /// <summary>Carries prior states and enabled bodies into matching template regions and warns about removed enabled regions.</summary>
    internal string Merge(
        RegionOutput previous,
        string path,
        string transformation,
        List<Diagnostic> diagnostics,
        bool trackPreservedBodies,
        out List<int>? preservedBodies
    )
    {
        preservedBodies = null;
        if (previous.Regions.Count == 0)
            return Text;

        // Removing matched IDs leaves only prior regions that disappeared from the template.
        var byId = previous.Regions.ToDictionary(region => region.Id, StringComparer.Ordinal);
        StringBuilder? merged = null;
        var offset = 0;
        for (var i = 0; i < Regions.Count; i++)
        {
            var region = Regions[i];
            if (!byId.Remove(region.Id, out var existing))
                continue;

            var defaultBody = Text.AsSpan()[region.Body];
            var body = existing.Enabled ? previous.Text.AsSpan()[existing.Body] : defaultBody;
            if (trackPreservedBodies && existing.Enabled && body.Contains('\n'))
                (preservedBodies ??= []).Add(i);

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

    /// <summary>Expands generated line endings to CRLF without touching the retained bodies.</summary>
    internal string WithCrLfOutside(List<int> preservedBodies)
    {
        var offset = 0;
        var added = 0;
        foreach (var index in preservedBodies)
        {
            var body = Regions[index].Body;
            added += Text.AsSpan(offset, body.Start.Value - offset).Count('\n');
            offset = body.End.Value;
        }
        added += Text.AsSpan(offset).Count('\n');
        return string.Create(Text.Length + added, (Output: this, PreservedBodies: preservedBodies), static (destination, state) =>
        {
            var (output, preserved) = state;
            var read = 0;
            var written = 0;
            foreach (var index in preserved)
            {
                var body = output.Regions[index].Body;
                written += CopyWithCrLf(output.Text.AsSpan(read, body.Start.Value - read), destination[written..]);
                var original = output.Text.AsSpan()[body];
                original.CopyTo(destination[written..]);
                written += original.Length;
                read = body.End.Value;
            }
            CopyWithCrLf(output.Text.AsSpan(read), destination[written..]);
        });

        static int CopyWithCrLf(ReadOnlySpan<char> source, Span<char> destination)
        {
            var offset = 0;
            foreach (var character in source)
            {
                if (character == '\n')
                    destination[offset++] = '\r';
                destination[offset++] = character;
            }
            return offset;
        }
    }

    /// <summary>Warns when an edited disabled body is replaced with the new generated default.</summary>
    internal void WarnOfResetRegions(ManifestEntry priorEntry, ManifestEntry entry, List<Diagnostic> diagnostics)
    {
        foreach (var region in Regions)
        {
            if (region.Enabled || !entry.RegionBaselines!.TryGetValue(region.Id, out var finalHash))
                continue;

            // A body equal to either baseline is not a user edit that this update would discard.
            var existingHash = GenerationManifest.HashText(Text.AsSpan()[region.Body]);
            if (existingHash != priorEntry.RegionBaselines![region.Id] && existingHash != finalHash)
                diagnostics.Add(GenerationDiagnostics.DisabledRegionReset(region.Id, entry));
        }
    }

    /// <summary>Warns for enabled regions whose bodies will be discarded.</summary>
    internal static void WarnOfRemovedRegions(IEnumerable<ProtectedRegion> regions, string path, string transformation, List<Diagnostic> diagnostics)
    {
        foreach (var region in regions)
        {
            if (region.Enabled)
                diagnostics.Add(GenerationDiagnostics.RegionRemoved(path, region.Id, transformation));
        }
    }

    /// <summary>Warns when deleting an entire stale file would discard enabled region bodies.</summary>
    internal void WarnOfStaleDeletion(ManifestEntry entry, List<Diagnostic> diagnostics)
    {
        var enabled = Regions.Where(region => region.Enabled).Select(region => region.Id).ToArray();
        if (enabled.Length != 0)
            diagnostics.Add(GenerationDiagnostics.StaleEnabledRegions(entry, enabled));
    }
}
