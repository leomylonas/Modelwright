namespace Modelwright.Generation;

/// <summary>A previously owned file as the current plan found it: its manifest entry and, unless planning skipped reading it, its content.</summary>
/// <param name="Path">The validated destination named by the entry.</param>
/// <param name="Content">The file bytes, or null if the file is missing or was not read.</param>
/// <param name="Entry">The manifest entry recording the ownership.</param>
/// <param name="Regions">The parsed regions of a preserved-region file.</param>
internal sealed record OwnedOutput(ValidatedGenerationPath Path, byte[]? Content, ManifestEntry Entry, RegionOutput? Regions);
