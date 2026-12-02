namespace Modelwright.Generation;

/// <summary>Determines the line endings written to generated text files.</summary>
public enum GenerationLineEnding
{
    /// <summary>Uses CRLF on Windows and LF on other platforms.</summary>
    Auto,

    /// <summary>Uses LF on every platform.</summary>
    Lf,

    /// <summary>Uses CRLF on every platform.</summary>
    CrLf,
}
