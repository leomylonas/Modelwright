using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>Runs registered transformations and plans their text outputs.</summary>
/// <param name="paths">The root-relative configuration used to validate generation destinations.</param>
/// <param name="defaultRoot">The repository root to use when planning receives no override.</param>
public sealed partial class GenerationEngine(GenerationPathOptions paths, string? defaultRoot = null)
{
    private readonly List<(string Name, Action<WorkspaceSnapshot, GenerationEmissionContext> Run)> transformations = [];
    private readonly List<(string Path, Func<string> Render)> schemas = [];
    private readonly GenerationFormatting formatting = new();

    /// <summary>The line endings written to new or updated outputs and schemas. The default is <see cref="GenerationLineEnding.Auto"/>.</summary>
    /// <remarks>The ownership manifest always uses LF.</remarks>
    public GenerationLineEnding LineEnding { get; set; } = GenerationLineEnding.Auto;

    /// <summary>Registers a transformation to run in registration order on each valid workspace.</summary>
    public GenerationEngine RegisterTransformation(string name, Action<WorkspaceSnapshot, GenerationEmissionContext> transformation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(transformation);
        transformations.Add((name, transformation));
        return this;
    }

    /// <summary>Registers a schema candidate as a managed derived output at a destination listed in <see cref="GenerationPathOptions.SchemaPaths"/>.</summary>
    /// <remarks>On first use an existing file is adopted only if its LF-normalized content is identical; otherwise planning fails with GEN008.</remarks>
    public GenerationEngine RegisterSchema(string path, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return RegisterSchema(path, () => text);
    }

    /// <summary>Registers a schema candidate rendered during planning; see <see cref="RegisterSchema(string, string)"/>.</summary>
    public GenerationEngine RegisterSchema(string path, Func<string> render)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(render);
        schemas.Add((path, render));
        return this;
    }

    /// <summary>Registers a formatter in the given stage, in registration order.</summary>
    public GenerationEngine RegisterFormatter(IGenerationFormatter formatter, FormatterStage stage = FormatterStage.AfterMerge)
    {
        formatting.Register(formatter, stage);
        return this;
    }

    /// <summary>Plans the whole workspace without modifying the repository.</summary>
    /// <param name="workspace">The snapshot from which transformations read models.</param>
    /// <param name="root">Optional repository root override.</param>
    /// <param name="cancellationToken">Cancels planning.</param>
    /// <param name="services">Optional caller-owned provider exposed to transformations for the duration of planning.</param>
    public GenerationPlan Plan(
        WorkspaceSnapshot workspace,
        string? root = null,
        CancellationToken cancellationToken = default,
        IServiceProvider? services = null
    ) =>
        // User-supplied async formatters may capture a synchronization context; start them away from the blocked caller.
        (
            formatting.IsConfigured
                ? Task.Run(() => PlanAsync(workspace, root, cancellationToken, services))
                : PlanAsync(workspace, root, cancellationToken, services)
        )
            .GetAwaiter()
            .GetResult();

    /// <summary>Plans the whole workspace, including asynchronous formatting, without modifying the repository.</summary>
    /// <param name="workspace">The snapshot from which transformations read models.</param>
    /// <param name="root">Optional repository root override.</param>
    /// <param name="cancellationToken">Cancels planning.</param>
    /// <param name="services">Optional caller-owned provider exposed to transformations for the duration of planning.</param>
    public async Task<GenerationPlan> PlanAsync(
        WorkspaceSnapshot workspace,
        string? root = null,
        CancellationToken cancellationToken = default,
        IServiceProvider? services = null
    )
    {
        ArgumentNullException.ThrowIfNull(workspace);
        return await PlanCoreAsync(workspace, root, cancellationToken, services).ConfigureAwait(false);
    }

    /// <summary>Plans only the registered schemas without loading models or running transformations or formatters.</summary>
    /// <remarks>
    /// Every other manifest entry, including previously managed schemas that are no longer registered, is preserved as is
    /// and its file is neither read nor changed. Only the schemas and the manifest can appear in the plan.
    /// </remarks>
    public GenerationPlan PlanSchemas(string? root = null, CancellationToken cancellationToken = default) =>
        PlanCoreAsync(null, root, cancellationToken, services: null).GetAwaiter().GetResult();

    /// <summary>Builds a full workspace plan, or a schema-only plan when no workspace is supplied.</summary>
    private async Task<GenerationPlan> PlanCoreAsync(
        WorkspaceSnapshot? workspace,
        string? root,
        CancellationToken cancellationToken,
        IServiceProvider? services
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var schemaOnly = workspace is null;
        var useCrLf = LineEnding switch
        {
            GenerationLineEnding.Auto => OperatingSystem.IsWindows(),
            GenerationLineEnding.Lf => false,
            GenerationLineEnding.CrLf => true,
            _ => throw new ArgumentOutOfRangeException(nameof(LineEnding)),
        };
        var diagnostics = new List<Diagnostic>(workspace?.Diagnostics ?? []);
        if (workspace is { IsValid: false })
            return new(diagnostics);

        string? currentPath = root ?? defaultRoot;
        try
        {
            var canonicalRoot = GenerationRoot.Resolve(root, defaultRoot);
            if (
                !GenerationPathPolicy.TryCreate(canonicalRoot, workspace is null ? paths : WithLoadedDocuments(paths, workspace), out var policy, out var error)
            )
                return Failure(error);
            currentPath = paths.ManifestPath;
            if (!policy.TryValidate(currentPath, GenerationDestinationKind.Manifest, out var manifestPath, out error))
                return Failure(error);

            if (!GenerationManifest.TryLoad(policy, manifestPath, inspectOwnedPaths: true, cancellationToken, out var manifest, out error))
                return Failure(error);
            var (manifestBytes, entriesFromManifest, ownedPaths) = manifest;
            var owned = new Dictionary<string, OwnedOutput>(entriesFromManifest.Length, StringComparer.OrdinalIgnoreCase);

            for (var index = 0; index < entriesFromManifest.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = ownedPaths[index];
                currentPath = path.RelativePath;
                var entry = entriesFromManifest[index];
                // Schema-only planning keeps unrelated ownership without reading the file contents.
                if (schemaOnly && entry.Mode != ManifestMode.Schema)
                {
                    owned.Add(path.RelativePath, new(path, null, entry, null));
                    continue;
                }

                if (OwnedFileIntegrity.ReadAndCheck(entry, manifestPath, path, out var existing, out var regions) is { } integrityError)
                    return Failure(integrityError);
                owned.Add(path.RelativePath, new(path, existing, entry, regions));
            }

            var emissions = new List<GenerationEmission>();
            foreach (var (name, run) in schemaOnly ? [] : transformations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    run(workspace!, new GenerationEmissionContext(emissions, name, services));
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return Failure(GenerationDiagnostics.RenderError(name, null, null, exception));
                }
            }

            var destinations = new List<(ValidatedGenerationPath Path, GenerationEmission Emission)>(emissions.Count);
            foreach (var emission in emissions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!policy.TryValidate(emission.Path, GenerationDestinationKind.Output, out var path, out error))
                    return Failure(error with { Transformation = emission.Transformation });
                destinations.Add((path, emission));
            }
            destinations.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path.RelativePath, right.Path.RelativePath));
            if (GenerationPathPolicy.ValidateDistinct(destinations.Select(destination => destination.Path)) is { } duplicate)
                return Failure(duplicate);

            // Collect all final identities before matching, so a move wins over path fallback regardless of destination order.
            var identities = new OutputIdentities(owned);
            foreach (var (path, emission) in destinations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (identities.AddDestination(path, emission) is { } duplicateId)
                    return Failure(duplicateId);
            }

            var files = new List<PlannedFile>();
            List<PlannedFile>? reuseAfterMoves = null;
            var entries = new List<ManifestEntry>(destinations.Count);
            foreach (var (path, emission) in destinations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                currentPath = path.RelativePath;
                if (identities.Match(currentPath, emission, out var previous, out var atDestination) is { } conflict)
                    return Failure(conflict);
                if (atDestination is null && GenerationFileSystem.GetAttributesIfPresent(path.FullPath) is not null)
                {
                    if (emission.Mode == GenerationMode.CreateOnly)
                    {
                        files.Add(PlannedFile.SkipUnowned(path));
                        continue;
                    }
                    return Failure(GenerationDiagnostics.UnownedDestination(currentPath, emission.Transformation));
                }

                var existing = atDestination?.Content;
                var moveFrom = previous is not null && previous.Path.RelativePath != currentPath ? previous.Path.RelativePath : null;
                // Keep the move's source intact until its new destination has been written.
                var writes = previous is null && atDestination is not null ? reuseAfterMoves ??= [] : files;

                if (emission.Mode == GenerationMode.CreateOnly && existing is not null)
                {
                    // Taking an existing managed file out of ownership preserves its content, including any custom bodies.
                    if (atDestination?.Regions is { } released)
                        foreach (var region in released.Regions)
                            if (region.Enabled)
                                diagnostics.Add(GenerationDiagnostics.RegionUnmanaged(currentPath, region.Id, emission.Transformation));
                    files.Add(new(path, GenerationDestinationKind.Output, existing, existing));
                    continue;
                }

                string text;
                try
                {
                    text = TextLines.NormalizeLf(emission.Render() ?? throw new InvalidOperationException(GenerationDiagnostics.RenderingReturnedNull));
                    // Reject invalid UTF-16 before parsing or hashing so the renderer receives the diagnostic.
                    GenerationManifest.Utf8.GetByteCount(text);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return Failure(GenerationDiagnostics.RenderError(emission.Transformation, emission.Template, currentPath, exception));
                }

                if (emission.Mode == GenerationMode.CreateOnly)
                {
                    var scaffoldContext = new GenerationFormattingContext(currentPath, canonicalRoot);
                    var (before, scaffoldBeforeError) = await formatting
                        .ApplyAsync(
                            new(text, []),
                            FormatterStage.BeforeMerge,
                            scaffoldContext,
                            emission.Transformation,
                            cancellationToken,
                            markersAreOperative: false
                        )
                        .ConfigureAwait(false);
                    if (scaffoldBeforeError is not null)
                        return Failure(scaffoldBeforeError);
                    var (after, scaffoldAfterError) = await formatting
                        .ApplyAsync(before, FormatterStage.AfterMerge, scaffoldContext, emission.Transformation, cancellationToken, markersAreOperative: false)
                        .ConfigureAwait(false);
                    if (scaffoldAfterError is not null)
                        return Failure(scaffoldAfterError);
                    var canonicalScaffold = GenerationManifest.Utf8.GetBytes(after.Text);
                    files.Add(new(path, GenerationDestinationKind.Output, null, WithOutputLineEndings(canonicalScaffold, useCrLf)));
                    continue;
                }

                var regions = ProtectedRegionParser.Parse(text, currentPath);
                if (regions.Diagnostics.Count != 0)
                    return Failure(regions.Diagnostics[0] with { Transformation = emission.Transformation });
                if (emission.Mode == GenerationMode.Overwrite && regions.Regions.Count != 0)
                    return Failure(GenerationDiagnostics.MarkersInOverwriteOutput(currentPath, regions.Regions[0].Id, emission.Transformation));

                var context = new GenerationFormattingContext(currentPath, canonicalRoot);
                var (candidate, beforeError) = await formatting
                    .ApplyAsync(new(text, regions.Regions), FormatterStage.BeforeMerge, context, emission.Transformation, cancellationToken)
                    .ConfigureAwait(false);
                if (beforeError is not null)
                    return Failure(beforeError);

                var merged = candidate;
                if (emission.Mode == GenerationMode.PreserveRegions && previous?.Regions is { } oldRegions)
                {
                    var mergedText = candidate.Merge(oldRegions, currentPath, emission.Transformation, diagnostics);
                    if (mergedText != candidate.Text)
                    {
                        // Splicing bodies or changing enabled tokens shifts ranges needed by formatting and hashing.
                        var parsed = ProtectedRegionParser.Parse(mergedText, currentPath);
                        if (parsed.Diagnostics.Count != 0)
                            return Failure(parsed.Diagnostics[0] with { Transformation = emission.Transformation });
                        merged = new(mergedText, parsed.Regions);
                    }
                }

                var (final, afterError) = await formatting
                    .ApplyAsync(merged, FormatterStage.AfterMerge, context, emission.Transformation, cancellationToken)
                    .ConfigureAwait(false);
                if (afterError is not null)
                    return Failure(afterError);

                var canonical = GenerationManifest.Utf8.GetBytes(final.Text);
                var content = WithOutputLineEndings(canonical, useCrLf);
                ManifestEntry entry;

                if (emission.Mode == GenerationMode.Overwrite)
                {
                    entry = GenerationManifest.Overwrite(currentPath, emission, canonical);
                    if (previous?.Regions is { } replaced)
                        RegionOutput.WarnOfRemovedRegions(replaced.Regions, currentPath, emission.Transformation, diagnostics);
                }
                else
                {
                    // The structure is final, but the pre-merge candidate supplies defaults for enabled regions.
                    entry = GenerationManifest.PreserveRegions(currentPath, emission, final.StructuralHash(), final.Baselines(candidate));
                    previous?.Regions?.WarnOfResetRegions(previous.Entry, entry, diagnostics);
                }
                writes.Add(new(path, GenerationDestinationKind.Output, existing, content, moveFrom));
                entries.Add(entry);
            }

            if (reuseAfterMoves is not null)
                files.AddRange(reuseAfterMoves);

            var schemaFiles = PlanSchemas(policy, owned, identities, entries, useCrLf, out var schemaFailure, ref currentPath, cancellationToken);
            if (schemaFailure is not null)
                return Failure(schemaFailure);
            files.AddRange(schemaFiles);

            // Anything not claimed by an emission or registered schema is either stale or carried forward in schema-only mode.
            foreach (var previous in owned.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => item.Value))
            {
                if (identities.IsFinalPath(previous.Path.RelativePath))
                    continue;
                if (schemaOnly)
                {
                    entries.Add(previous.Entry);
                    continue;
                }

                if (!identities.IsContinuing(previous.Entry))
                    previous.Regions?.WarnOfStaleDeletion(previous.Entry, diagnostics);
                files.Add(new(previous.Path, policy.OwnedKind(previous.Entry), previous.Content, null));
            }

            entries.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
            files.Add(new(manifestPath, GenerationDestinationKind.Manifest, manifestBytes, GenerationManifest.Write(entries)));
            return new(diagnostics, policy, files);
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            return Failure(GenerationDiagnostics.IoError(currentPath, exception));
        }

        // A blocked plan keeps diagnostics but never exposes partially planned writes.
        GenerationPlan Failure(Diagnostic diagnostic) => new(diagnostics.Append(diagnostic));
    }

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

    /// <summary>Adds path-like workspace document identities to the paths protected from generation.</summary>
    private static GenerationPathOptions WithLoadedDocuments(GenerationPathOptions options, WorkspaceSnapshot workspace)
    {
        // Identities that are not file paths cannot name an output destination either, so they need no protection.
        var documents = workspace
            .Documents.Select(document => GenerationPathPolicy.TryNormalizeFilePath(document.Identity, out var path) ? path : null)
            .OfType<string>()
            .Concat(options.ModelDocuments)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return options with { ModelDocuments = documents };
    }

    private sealed record OwnedOutput(ValidatedGenerationPath Path, byte[]? Content, ManifestEntry Entry, RegionOutput? Regions);
}
