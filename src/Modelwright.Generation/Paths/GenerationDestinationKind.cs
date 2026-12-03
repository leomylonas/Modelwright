namespace Modelwright.Generation;

/// <summary>The engine role authorised to mutate a destination.</summary>
internal enum GenerationDestinationKind
{
    /// <summary>A managed or create-only output, including moves and stale deletions.</summary>
    Output,

    /// <summary>A registered schema destination.</summary>
    Schema,

    /// <summary>The configured ownership manifest destination.</summary>
    Manifest,

    /// <summary>A previously managed schema destination that is no longer registered and is only being removed.</summary>
    RetiredSchema,
}
