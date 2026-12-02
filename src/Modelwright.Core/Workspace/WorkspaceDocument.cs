namespace Modelwright.Core;

/// <summary>A model document discovered while building a workspace.</summary>
/// <param name="Identity">The stable source identity, normally a repository-relative path.</param>
/// <param name="Text">The authoritative text, or null if it was unreadable or not uniquely supplied.</param>
/// <param name="RootType">The selected registration's root type, or null if no registration was selected.</param>
/// <param name="Root">The loaded model, or null if the document had errors.</param>
public sealed record WorkspaceDocument(string Identity, string? Text, Type? RootType, object? Root);
