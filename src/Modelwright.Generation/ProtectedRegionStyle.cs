namespace Modelwright.Generation;

/// <summary>The comment syntax enclosing a protected-region marker.</summary>
public enum ProtectedRegionStyle
{
    /// <summary>A C#, TypeScript or JavaScript <c>//</c> comment.</summary>
    Line,

    /// <summary>A JSX comment expression.</summary>
    Jsx,

    /// <summary>An XML or HTML comment.</summary>
    Xml,

    /// <summary>A <c>#</c> line comment.</summary>
    Hash,
}
