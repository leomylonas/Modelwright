namespace Modelwright.Generation;

/// <summary>A protected region's state and zero-based, end-exclusive UTF-16 ranges in the original text.</summary>
/// <param name="Id">The case-sensitive identifier.</param>
/// <param name="Enabled">Whether the body is protected from regeneration.</param>
/// <param name="Style">The comment syntax used by both markers.</param>
/// <param name="Opening">The opening marker line, including indentation and its line ending.</param>
/// <param name="Body">All original text between the two marker lines.</param>
/// <param name="Closing">The closing marker line, including indentation and its line ending, if present.</param>
/// <param name="EnabledToken">The opening marker's boolean value without its quotes.</param>
public sealed record ProtectedRegion(
    string Id,
    bool Enabled,
    ProtectedRegionStyle Style,
    Range Opening,
    Range Body,
    Range Closing,
    Range EnabledToken
);
