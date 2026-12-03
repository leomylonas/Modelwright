using Modelwright.Core;

namespace Modelwright.Generation;

public sealed partial class GenerationEngine
{
    /// <summary>Renders registered schemas, plans their writes and adds their ownership entries.</summary>
    private List<PlannedFile> PlanSchemas(
        GenerationPathPolicy policy,
        Dictionary<string, OwnedOutput> owned,
        OutputIdentities identities,
        List<ManifestEntry> entries,
        bool useCrLf,
        out Diagnostic? failure,
        ref string? currentPath,
        CancellationToken cancellationToken
    )
    {
        failure = null;
        var planned = new List<PlannedFile>(schemas.Count);
        var candidates = new List<(ValidatedGenerationPath Path, Func<string> Render)>(schemas.Count);
        foreach (var (schemaPath, render) in schemas)
        {
            currentPath = schemaPath;
            if (!policy.TryValidate(schemaPath, GenerationDestinationKind.Schema, out var path, out var error))
            {
                failure = error;
                return planned;
            }
            candidates.Add((path, render));
        }

        candidates.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path.RelativePath, right.Path.RelativePath));
        for (var index = 0; index < candidates.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (path, render) = candidates[index];
            currentPath = path.RelativePath;
            if (index > 0 && candidates[index - 1].Path.RelativePath == currentPath)
            {
                failure = GenerationDiagnostics.DuplicateSchemaDestination(currentPath);
                return planned;
            }

            byte[] canonical;
            try
            {
                canonical = GenerationManifest.Utf8.GetBytes(
                    TextLines.NormalizeLf(render() ?? throw new InvalidOperationException(GenerationDiagnostics.RenderingReturnedNull))
                );
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failure = GenerationDiagnostics.RenderError("schema", null, currentPath, exception);
                return planned;
            }

            byte[]? existing;
            if (owned.TryGetValue(currentPath, out var prior))
            {
                if (prior.Entry.Mode != ManifestMode.Schema)
                {
                    failure = GenerationDiagnostics.SchemaOwnedByOutput(currentPath);
                    return planned;
                }
                existing = prior.Content;
            }
            else
            {
                // Adopt an unowned schema only when it already matches the canonical bytes apart from line endings.
                existing = GenerationFiles.Read(path.FullPath);
                if (existing is null ? GenerationFileSystem.GetAttributesIfPresent(path.FullPath) is not null : !MatchesCanonical(existing, canonical))
                {
                    failure = GenerationDiagnostics.UnownedSchemaDestination(currentPath);
                    return planned;
                }
            }

            identities.AddFinalPath(currentPath);
            entries.Add(GenerationManifest.Schema(currentPath, canonical));
            planned.Add(new(path, GenerationDestinationKind.Schema, existing, WithOutputLineEndings(canonical, useCrLf)));
        }

        return planned;
    }

    /// <summary>Compares existing bytes with LF-normalized content without allocating a normalized copy.</summary>
    private static bool MatchesCanonical(ReadOnlySpan<byte> existing, ReadOnlySpan<byte> canonical)
    {
        int carriageReturn;
        while ((carriageReturn = existing.IndexOf((byte)'\r')) >= 0)
        {
            if (
                canonical.Length <= carriageReturn
                || canonical[carriageReturn] != '\n'
                || !existing[..carriageReturn].SequenceEqual(canonical[..carriageReturn])
            )
                return false;

            // A CRLF pair and a lone CR each consume one canonical LF.
            existing = existing[(carriageReturn + 1)..];
            if (!existing.IsEmpty && existing[0] == '\n')
                existing = existing[1..];
            canonical = canonical[(carriageReturn + 1)..];
        }
        return existing.SequenceEqual(canonical);
    }

    /// <summary>Applies the chosen output line endings without changing the canonical bytes used for hashing.</summary>
    private static byte[] WithOutputLineEndings(byte[] canonical, bool useCrLf)
    {
        ReadOnlySpan<byte> bytes = canonical;
        var lineEndings = useCrLf ? bytes.Count((byte)'\n') : 0;
        if (lineEndings == 0)
            return canonical;

        var output = new byte[canonical.Length + lineEndings];
        var offset = 0;
        foreach (var value in bytes)
        {
            if (value == '\n')
                output[offset++] = (byte)'\r';
            output[offset++] = value;
        }
        return output;
    }
}
