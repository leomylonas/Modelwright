namespace Modelwright.Generation;

/// <summary>Determines whether a formatter sees template defaults or the complete merged output.</summary>
public enum FormatterStage
{
    /// <summary>Formats the template output before existing enabled bodies are merged.</summary>
    BeforeMerge,

    /// <summary>Formats the complete output, including enabled bodies. This is the default registration stage.</summary>
    AfterMerge,
}

/// <summary>Identifies a formatter candidate without exposing it as an application write.</summary>
/// <param name="DestinationPath">The canonical root-relative destination, using forward slashes.</param>
/// <param name="Root">The canonical absolute generation root.</param>
public readonly record struct GenerationFormattingContext(string DestinationPath, string Root);

/// <summary>Formats staged candidate text during planning, including check and dry-run.</summary>
/// <remarks>Formatters are trusted extensions, not sandboxed. Do not modify the destination or other repository files.</remarks>
public interface IGenerationFormatter
{
    /// <summary>Whether this formatter applies to the canonical root-relative destination.</summary>
    bool AppliesTo(string destinationPath) => true;

    /// <summary>Returns formatting changes to the candidate text without writing to the logical destination.</summary>
    ValueTask<string> FormatAsync(
        string text,
        GenerationFormattingContext context,
        CancellationToken cancellationToken
    );
}
