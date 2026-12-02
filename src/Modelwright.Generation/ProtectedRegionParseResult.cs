using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>The outcome of parsing protected-region markers in one file.</summary>
/// <param name="Regions">Ordered regions on success; empty on failure.</param>
/// <param name="Diagnostics">The error diagnostic on failure; empty on success.</param>
public sealed record ProtectedRegionParseResult(
    IReadOnlyList<ProtectedRegion> Regions,
    IReadOnlyList<Diagnostic> Diagnostics
);
