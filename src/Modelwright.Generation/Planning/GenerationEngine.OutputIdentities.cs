using Modelwright.Core;

namespace Modelwright.Generation;

public sealed partial class GenerationEngine
{
    /// <summary>Matches current emissions to prior ownership by stable ID or by destination.</summary>
    /// <param name="owned">The previously owned outputs indexed by root-relative path.</param>
    private sealed class OutputIdentities(Dictionary<string, OwnedOutput> owned)
    {
        private readonly Dictionary<string, OwnedOutput> priorById = IndexPrior(owned.Values);
        private readonly HashSet<string> finalPaths = new(StringComparer.Ordinal);
        private readonly HashSet<string> finalIds = new(StringComparer.Ordinal);

        /// <summary>Checks whether a path is still needed by the current run.</summary>
        internal bool IsFinalPath(string path) => finalPaths.Contains(path);

        /// <summary>Keeps a destination out of stale-file cleanup.</summary>
        internal void AddFinalPath(string path) => finalPaths.Add(path);

        /// <summary>Checks whether the prior entry's stable ID was emitted again, possibly at a new path.</summary>
        internal bool IsContinuing(ManifestEntry entry) => entry.StableId is { } id && finalIds.Contains(id);

        /// <summary>Claims an emitted path and reports duplicate stable IDs before matching prior outputs.</summary>
        internal Diagnostic? AddDestination(ValidatedGenerationPath path, GenerationEmission emission)
        {
            finalPaths.Add(path.RelativePath);
            if (emission.StableId is not { } id || finalIds.Add(id))
                return null;

            return GenerationDiagnostics.DuplicateStableOutputId(id, path.RelativePath, emission.Transformation);
        }

        /// <summary>Finds both the logical predecessor and the current destination owner, or reports a conflict.</summary>
        internal Diagnostic? Match(string path, GenerationEmission emission, out OwnedOutput? previous, out OwnedOutput? atDestination)
        {
            owned.TryGetValue(path, out atDestination);
            var id = emission.StableId;
            previous = id is null ? null : priorById.GetValueOrDefault(id);
            if (atDestination is null)
                return null;

            if (atDestination.Entry.Mode == ManifestMode.Schema)
                return GenerationDiagnostics.OutputOwnedBySchema(path, id, emission.Transformation);
            if (atDestination.Path.RelativePath != path)
                return GenerationDiagnostics.OutputAliasesOwnedPath(path, atDestination.Path.RelativePath, id, emission.Transformation);
            if (ReferenceEquals(previous, atDestination))
                return null;
            if (previous is not null)
                return GenerationDiagnostics.MoveIntoOwnedPath(path, previous.Path.RelativePath, id, emission.Transformation);
            if (id is not null && atDestination.Entry.StableId is { } oldId)
                return GenerationDiagnostics.DestinationHasDifferentId(path, oldId, id, emission.Transformation);

            // Fallback is possible only if stable matching did not already claim this entry.
            if (!IsContinuing(atDestination.Entry))
                previous = atDestination;
            return null;
        }

        /// <summary>Builds an ordinal index of previously owned outputs that have stable IDs.</summary>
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
