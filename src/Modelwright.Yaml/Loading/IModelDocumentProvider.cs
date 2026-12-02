namespace Modelwright.Yaml;

/// <summary>Supplies the complete set of current YAML model documents for a workspace build.</summary>
public interface IModelDocumentProvider
{
    /// <summary>Returns model documents in any order. The loader never rereads their text from disk.</summary>
    IEnumerable<ModelDocument> GetDocuments();
}

/// <summary>The authoritative input for a YAML model document.</summary>
/// <param name="Identity">A stable source identity matched against registration patterns, using '/' between path segments.</param>
/// <param name="Text">The current YAML text, which may differ from the saved file.</param>
/// <param name="RootType">An optional registered root type to select when patterns overlap.</param>
public sealed record ModelDocument(string Identity, string Text, Type? RootType = null);
