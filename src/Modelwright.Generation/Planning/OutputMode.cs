namespace Modelwright.Generation;

/// <summary>Controls ownership and updating of a generated file.</summary>
public enum OutputMode
{
    /// <summary>Replaces the complete owned file after validating its integrity.</summary>
    Overwrite,

    /// <summary>Replaces generated structure and disabled bodies while retaining enabled region bodies.</summary>
    PreserveRegions,

    /// <summary>Creates a file only if absent and does not retain ownership.</summary>
    CreateOnly,
}
