using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>A document offered to a build: its identity, its text if readable, and an optional root type hint.</summary>
internal readonly record struct DocumentInput(string Identity, string? Text, Type? RootType);

/// <summary>An input with the registration chosen for it, or none when its identity could not be assigned to exactly one.</summary>
internal sealed record SelectedDocument(string Identity, string? Text, ModelDocumentRegistration? Registration);

/// <summary>
/// Assigns each input identity to at most one registration and reports every registration rule that fails.
/// Selection looks only at identities, hints and cardinality, never at document text.
/// </summary>
internal sealed record DocumentSelection(IReadOnlyList<SelectedDocument> Documents, IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>Selects in ordinal identity order, so the result never depends on the order of the inputs.</summary>
    internal static DocumentSelection Select(
        IReadOnlyList<ModelDocumentRegistration> registrations,
        IEnumerable<DocumentInput> inputs,
        CancellationToken cancellationToken
    )
    {
        List<Diagnostic> diagnostics = [.. ModelDocumentRegistration.Conflicts(registrations)];
        List<SelectedDocument> documents = [];
        Dictionary<ModelDocumentRegistration, int> counts = [];
        // Identities that could not be assigned may account for a registration's missing documents.
        HashSet<ModelDocumentRegistration> uncertain = [];
        foreach (var group in inputs.GroupBy(document => document.Identity, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var identity = group.Key;
            var input = group.First();
            if (group.Skip(1).Any())
            {
                diagnostics.Add(YamlDiagnostics.RepeatedIdentity(identity));
                uncertain.UnionWith(registrations.Where(registration => registration.Matches(identity)));
                documents.Add(new(identity, Text: null, Registration: null));
                continue;
            }

            var matches = registrations
                .Where(registration => registration.Matches(identity) && (input.RootType is null || input.RootType == registration.RootType))
                .ToArray();
            if (matches.Length != 1)
            {
                diagnostics.Add(
                    matches.Length == 0 ? YamlDiagnostics.NoRegistration(identity, input.RootType) : YamlDiagnostics.AmbiguousRegistration(identity, matches)
                );
                uncertain.UnionWith(registrations.Where(registration => registration.Matches(identity)));
                documents.Add(new(identity, input.Text, Registration: null));
                continue;
            }

            counts[matches[0]] = counts.GetValueOrDefault(matches[0]) + 1;
            documents.Add(new(identity, input.Text, matches[0]));
        }

        // Ambiguous identities may account for a missing singleton; report their primary error instead.
        foreach (var registration in registrations)
        {
            var count = counts.GetValueOrDefault(registration);
            if (registration.Cardinality == DocumentCardinality.Singleton && (count > 1 || count == 0 && !uncertain.Contains(registration)))
                diagnostics.Add(YamlDiagnostics.SingletonCardinality(registration, count));
        }
        return new(documents, diagnostics);
    }
}
