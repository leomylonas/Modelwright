using Modelwright.Core;

namespace Modelwright.Generation;

public sealed partial class GenerationEngine
{
    private sealed class OutputIdentities(Dictionary<string, OwnedOutput> owned)
    {
        private readonly Dictionary<string, OwnedOutput> priorById = IndexPrior(owned.Values);
        private readonly HashSet<string> finalPaths = new(StringComparer.Ordinal);
        private readonly HashSet<string> finalIds = new(StringComparer.Ordinal);

        internal bool IsFinalPath(string path) => finalPaths.Contains(path);

        internal void AddFinalPath(string path) => finalPaths.Add(path);

        internal bool IsContinuing(ManifestEntry entry) =>
            entry.StableId is { } id && finalIds.Contains(id);

        internal Diagnostic? AddDestination(
            ValidatedGenerationPath path,
            GenerationEmission emission
        )
        {
            finalPaths.Add(path.RelativePath);
            if (emission.StableId is not { } id || finalIds.Add(id))
                return null;

            return DuplicateStableOutputIdException.CreateDiagnostic(
                id,
                path.RelativePath,
                emission.Transformation
            );
        }

        internal Diagnostic? Match(
            string path,
            GenerationEmission emission,
            out OwnedOutput? previous,
            out OwnedOutput? atDestination
        )
        {
            owned.TryGetValue(path, out atDestination);
            var id = emission.StableId;
            previous = id is null ? null : priorById.GetValueOrDefault(id);
            if (atDestination is null)
                return null;

            if (atDestination.Entry.Mode == ManifestMode.Schema)
                return Conflict("The destination is owned as a derived schema.");
            if (atDestination.Path.RelativePath != path)
                return Conflict(
                    $"The destination aliases prior owned path '{atDestination.Path.RelativePath}'."
                );
            if (ReferenceEquals(previous, atDestination))
                return null;
            if (previous is not null)
                return Conflict(
                    $"Cannot move '{previous.Path.RelativePath}' into a path owned by another output."
                );
            if (id is not null && atDestination.Entry.StableId is { } oldId)
                return Conflict(
                    $"The destination belongs to a different stable output ID '{oldId}'."
                );

            // Fallback is possible only if stable matching did not already claim this entry.
            if (!IsContinuing(atDestination.Entry))
                previous = atDestination;
            return null;

            Diagnostic Conflict(string message) =>
                new(
                    "GEN007",
                    DiagnosticSeverity.Error,
                    message,
                    Path: path,
                    Identifier: id,
                    Transformation: emission.Transformation
                );
        }

        private static Dictionary<string, OwnedOutput> IndexPrior(IEnumerable<OwnedOutput> outputs)
        {
            var index = new Dictionary<string, OwnedOutput>(StringComparer.Ordinal);
            foreach (var output in outputs)
            {
                if (output.Entry.StableId is { } id)
                    index.Add(id, output);
            }
            return index;
        }
    }
}
