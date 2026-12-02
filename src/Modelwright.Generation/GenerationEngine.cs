using System.Text.Json;
using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>Runs registered transformations and plans their text outputs.</summary>
public sealed partial class GenerationEngine(
    GenerationPathOptions paths,
    string? defaultRoot = null
)
{
    private readonly List<(
        string Name,
        Action<WorkspaceSnapshot, GenerationEmissionContext> Run
    )> transformations = [];
    private readonly List<(string Path, Func<string> Render)> schemas = [];
    private readonly GenerationFormatting formatting = new();

    /// <summary>Registers a transformation to run in registration order on each valid workspace.</summary>
    public GenerationEngine RegisterTransformation(
        string name,
        Action<WorkspaceSnapshot, GenerationEmissionContext> transformation
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(transformation);
        transformations.Add((name, transformation));
        return this;
    }

    /// <summary>Registers a schema candidate as a managed derived output at a destination listed in <see cref="GenerationPathOptions.SchemaPaths"/>.</summary>
    /// <remarks>On first use an existing file is adopted only if it is identical; otherwise planning fails with GEN008.</remarks>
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
    public GenerationEngine RegisterFormatter(
        IGenerationFormatter formatter,
        FormatterStage stage = FormatterStage.AfterMerge
    )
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
        return await PlanCoreAsync(workspace, root, cancellationToken, services)
            .ConfigureAwait(false);
    }

    /// <summary>Plans only the registered schemas without loading models or running transformations or formatters.</summary>
    /// <remarks>
    /// Every other manifest entry, including previously managed schemas that are no longer registered, is preserved as is
    /// and its file is neither read nor changed. Only the schemas and the manifest can appear in the plan.
    /// </remarks>
    public GenerationPlan PlanSchemas(
        string? root = null,
        CancellationToken cancellationToken = default
    ) => PlanCoreAsync(null, root, cancellationToken, services: null).GetAwaiter().GetResult();

    // A null workspace plans the registered schemas alone, preserving every other manifest entry.
    private async Task<GenerationPlan> PlanCoreAsync(
        WorkspaceSnapshot? workspace,
        string? root,
        CancellationToken cancellationToken,
        IServiceProvider? services
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var schemaOnly = workspace is null;
        var diagnostics = new List<Diagnostic>(workspace?.Diagnostics ?? []);
        if (workspace is { IsValid: false })
            return new(diagnostics);

        string? currentPath = root ?? defaultRoot;
        try
        {
            var canonicalRoot = GenerationRoot.Resolve(root, defaultRoot);
            if (
                !GenerationPathPolicy.TryCreate(
                    canonicalRoot,
                    workspace is null ? paths : WithLoadedDocuments(paths, workspace),
                    out var policy,
                    out var error
                )
            )
                return Failure(error);
            currentPath = paths.ManifestPath;
            if (
                !policy.TryValidate(
                    currentPath,
                    GenerationDestinationKind.Manifest,
                    out var manifestPath,
                    out error
                )
            )
                return Failure(error);

            var manifestBytes = GenerationFiles.Read(manifestPath.FullPath);
            ManifestEntry[] manifest;
            try
            {
                manifest = GenerationManifest.Read(manifestBytes);
            }
            catch (DuplicateStableOutputIdException exception)
            {
                return Failure(exception.ToDiagnostic(manifestPath.RelativePath));
            }
            catch (JsonException exception)
            {
                return Failure(OwnedFileIntegrity.ManifestError(manifestPath, exception.Message));
            }

            var owned = new Dictionary<string, OwnedOutput>(StringComparer.OrdinalIgnoreCase);
            var ownedPaths = new List<ValidatedGenerationPath>();
            foreach (var entry in manifest)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (
                    !policy.TryValidate(
                        entry.Path,
                        policy.OwnedKind(entry),
                        out var path,
                        out error
                    )
                )
                    return Failure(
                        !GenerationPathPolicy.TryNormalizeFilePath(entry.Path, out _)
                            ? OwnedFileIntegrity.ManifestError(
                                manifestPath,
                                $"Invalid owned path '{entry.Path}': {error.Message}"
                            )
                            : error
                    );
                if (path.RelativePath != entry.Path)
                    return Failure(
                        OwnedFileIntegrity.ManifestError(
                            manifestPath,
                            $"Owned path '{entry.Path}' is not canonical."
                        )
                    );
                ownedPaths.Add(path);
            }

            if (GenerationPathPolicy.ValidateDistinct(ownedPaths) is { } collision)
                return Failure(
                    OwnedFileIntegrity.ManifestError(
                        manifestPath,
                        $"Inconsistent ownership at '{collision.Path}': {collision.Message}"
                    )
                );

            for (var index = 0; index < manifest.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = ownedPaths[index];
                currentPath = path.RelativePath;
                var entry = manifest[index];
                if (schemaOnly && entry.Mode != ManifestMode.Schema)
                {
                    owned.Add(path.RelativePath, new(path, null, entry, null));
                    continue;
                }

                var existing = GenerationFiles.Read(path.FullPath);
                RegionOutput? regions = null;
                if (
                    existing is not null
                    && OwnedFileIntegrity.Check(entry, manifestPath, existing, out regions)
                        is { } integrityError
                )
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
                    return Failure(RenderError(name, null, null, exception));
                }
            }

            var destinations = new List<(
                ValidatedGenerationPath Path,
                GenerationEmission Emission
            )>(emissions.Count);
            foreach (var emission in emissions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (
                    !policy.TryValidate(
                        emission.Path,
                        GenerationDestinationKind.Output,
                        out var path,
                        out error
                    )
                )
                    return Failure(error with { Transformation = emission.Transformation });
                destinations.Add((path, emission));
            }
            destinations.Sort(
                (left, right) =>
                    StringComparer.Ordinal.Compare(left.Path.RelativePath, right.Path.RelativePath)
            );
            if (
                GenerationPathPolicy.ValidateDistinct(
                    destinations.Select(destination => destination.Path)
                ) is
                { } duplicate
            )
                return Failure(duplicate);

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
                if (
                    identities.Match(
                        currentPath,
                        emission,
                        out var previous,
                        out var atDestination
                    ) is
                    { } conflict
                )
                    return Failure(conflict);
                if (
                    atDestination is null
                    && GenerationFileSystem.GetAttributesIfPresent(path.FullPath) is not null
                )
                {
                    if (emission.Mode == GenerationMode.CreateOnly)
                    {
                        files.Add(PlannedFile.SkipUnowned(path));
                        continue;
                    }
                    return Failure(
                        new(
                            "GEN008",
                            DiagnosticSeverity.Error,
                            "The destination exists and is not owned by the manifest.",
                            Path: currentPath,
                            Transformation: emission.Transformation
                        )
                    );
                }

                var existing = atDestination?.Content;
                var moveFrom =
                    previous is not null && previous.Path.RelativePath != currentPath
                        ? previous.Path.RelativePath
                        : null;
                // Keep the move's source intact until its new destination has been written.
                var writes =
                    previous is null && atDestination is not null ? reuseAfterMoves ??= [] : files;

                if (emission.Mode == GenerationMode.CreateOnly && existing is not null)
                {
                    if (atDestination?.Regions is { } released)
                        foreach (var region in released.Regions)
                            if (region.Enabled)
                                diagnostics.Add(
                                    new(
                                        "GEN005",
                                        DiagnosticSeverity.Warning,
                                        $"Enabled region '{region.Id}' will no longer be managed; its contents will be preserved.",
                                        Path: currentPath,
                                        Identifier: region.Id,
                                        Transformation: emission.Transformation
                                    )
                                );
                    files.Add(new(path, GenerationDestinationKind.Output, existing, existing));
                    continue;
                }

                string text;
                try
                {
                    text = GenerationManifest.Normalize(
                        emission.Render()
                            ?? throw new InvalidOperationException(
                                "Rendering returned null instead of text."
                            )
                    );
                    // Reject invalid UTF-16 before parsing or hashing so the renderer receives the diagnostic.
                    GenerationManifest.Utf8.GetByteCount(text);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return Failure(
                        RenderError(
                            emission.Transformation,
                            emission.Template,
                            currentPath,
                            exception
                        )
                    );
                }

                if (emission.Mode == GenerationMode.CreateOnly)
                {
                    var scaffoldContext = new GenerationFormattingContext(
                        currentPath,
                        canonicalRoot
                    );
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
                        .ApplyAsync(
                            before,
                            FormatterStage.AfterMerge,
                            scaffoldContext,
                            emission.Transformation,
                            cancellationToken,
                            markersAreOperative: false
                        )
                        .ConfigureAwait(false);
                    if (scaffoldAfterError is not null)
                        return Failure(scaffoldAfterError);
                    files.Add(
                        new(
                            path,
                            GenerationDestinationKind.Output,
                            null,
                            GenerationManifest.Utf8.GetBytes(
                                GenerationManifest.Normalize(after.Text)
                            )
                        )
                    );
                    continue;
                }

                var regions = ProtectedRegionParser.Parse(text, currentPath);
                if (regions.Diagnostics.Count != 0)
                    return Failure(
                        regions.Diagnostics[0] with
                        {
                            Transformation = emission.Transformation,
                        }
                    );
                if (emission.Mode == GenerationMode.Overwrite && regions.Regions.Count != 0)
                    return Failure(
                        new(
                            "GEN003",
                            DiagnosticSeverity.Error,
                            "Overwrite outputs cannot contain protected-region markers.",
                            Path: currentPath,
                            Identifier: regions.Regions[0].Id,
                            Transformation: emission.Transformation
                        )
                    );

                var context = new GenerationFormattingContext(currentPath, canonicalRoot);
                var (candidate, beforeError) = await formatting
                    .ApplyAsync(
                        new(text, regions.Regions),
                        FormatterStage.BeforeMerge,
                        context,
                        emission.Transformation,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                if (beforeError is not null)
                    return Failure(beforeError);

                var merged = candidate;
                if (
                    emission.Mode == GenerationMode.PreserveRegions
                    && previous?.Regions is { } oldRegions
                )
                {
                    var mergedText = candidate.Merge(
                        oldRegions,
                        currentPath,
                        emission.Transformation,
                        diagnostics
                    );
                    if (mergedText != candidate.Text)
                    {
                        var parsed = ProtectedRegionParser.Parse(mergedText, currentPath);
                        if (parsed.Diagnostics.Count != 0)
                            return Failure(
                                parsed.Diagnostics[0] with
                                {
                                    Transformation = emission.Transformation,
                                }
                            );
                        merged = new(mergedText, parsed.Regions);
                    }
                }

                var (final, afterError) = await formatting
                    .ApplyAsync(
                        merged,
                        FormatterStage.AfterMerge,
                        context,
                        emission.Transformation,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                if (afterError is not null)
                    return Failure(afterError);

                if (emission.Mode == GenerationMode.Overwrite)
                {
                    var content = GenerationManifest.Utf8.GetBytes(
                        GenerationManifest.Normalize(final.Text)
                    );
                    var entry = GenerationManifest.Overwrite(currentPath, emission, content);
                    if (previous?.Regions is { } replaced)
                        RegionOutput.WarnOfRemovedRegions(
                            replaced.Regions,
                            currentPath,
                            emission.Transformation,
                            diagnostics
                        );
                    writes.Add(
                        new(path, GenerationDestinationKind.Output, existing, content, moveFrom)
                    );
                    entries.Add(entry);
                }
                else
                {
                    var entry = GenerationManifest.PreserveRegions(
                        currentPath,
                        emission,
                        final.StructuralHash(),
                        final.Baselines(candidate)
                    );
                    previous?.Regions?.WarnOfResetRegions(previous.Entry, entry, diagnostics);
                    writes.Add(
                        new(
                            path,
                            GenerationDestinationKind.Output,
                            existing,
                            GenerationManifest.Utf8.GetBytes(final.Text),
                            moveFrom
                        )
                    );
                    entries.Add(entry);
                }
            }

            if (reuseAfterMoves is not null)
                files.AddRange(reuseAfterMoves);

            var schemaFiles = PlanSchemas(
                policy,
                owned,
                identities,
                entries,
                diagnostics,
                out var schemaFailure,
                ref currentPath,
                cancellationToken
            );
            if (schemaFailure is not null)
                return Failure(schemaFailure);
            files.AddRange(schemaFiles);

            foreach (
                var previous in owned
                    .OrderBy(item => item.Key, StringComparer.Ordinal)
                    .Select(item => item.Value)
            )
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
                files.Add(
                    new(previous.Path, policy.OwnedKind(previous.Entry), previous.Content, null)
                );
            }

            entries.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
            files.Add(
                new(
                    manifestPath,
                    GenerationDestinationKind.Manifest,
                    manifestBytes,
                    GenerationManifest.Write(entries)
                )
            );
            return new(diagnostics, policy, files);
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            return Failure(GenerationFiles.IoError(currentPath, exception));
        }

        GenerationPlan Failure(Diagnostic diagnostic) => new(diagnostics.Append(diagnostic));
    }

    private List<PlannedFile> PlanSchemas(
        GenerationPathPolicy policy,
        Dictionary<string, OwnedOutput> owned,
        OutputIdentities identities,
        List<ManifestEntry> entries,
        List<Diagnostic> diagnostics,
        out Diagnostic? failure,
        ref string? currentPath,
        CancellationToken cancellationToken
    )
    {
        failure = null;
        var planned = new List<PlannedFile>(schemas.Count);
        var candidates = new List<(ValidatedGenerationPath Path, Func<string> Render)>(
            schemas.Count
        );
        foreach (var (schemaPath, render) in schemas)
        {
            currentPath = schemaPath;
            if (
                !policy.TryValidate(
                    schemaPath,
                    GenerationDestinationKind.Schema,
                    out var path,
                    out var error
                )
            )
            {
                failure = error;
                return planned;
            }
            candidates.Add((path, render));
        }

        candidates.Sort(
            (left, right) =>
                StringComparer.Ordinal.Compare(left.Path.RelativePath, right.Path.RelativePath)
        );
        for (var index = 0; index < candidates.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (path, render) = candidates[index];
            currentPath = path.RelativePath;
            if (index > 0 && candidates[index - 1].Path.RelativePath == currentPath)
            {
                failure = new(
                    "GEN007",
                    DiagnosticSeverity.Error,
                    "The schema destination was registered more than once.",
                    Path: currentPath
                );
                return planned;
            }

            byte[] desired;
            try
            {
                desired = GenerationManifest.Utf8.GetBytes(
                    GenerationManifest.Normalize(
                        render()
                            ?? throw new InvalidOperationException(
                                "Rendering returned null instead of text."
                            )
                    )
                );
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failure = RenderError("schema", null, currentPath, exception);
                return planned;
            }

            byte[]? existing;
            if (owned.TryGetValue(currentPath, out var prior))
            {
                if (prior.Entry.Mode != ManifestMode.Schema)
                {
                    failure = new(
                        "GEN007",
                        DiagnosticSeverity.Error,
                        "The schema destination is owned by a generated output.",
                        Path: currentPath
                    );
                    return planned;
                }
                existing = prior.Content;
            }
            else
            {
                existing = GenerationFiles.Read(path.FullPath);
                if (
                    existing is null
                        ? GenerationFileSystem.GetAttributesIfPresent(path.FullPath) is not null
                        : !existing.AsSpan().SequenceEqual(desired)
                )
                {
                    failure = new(
                        "GEN008",
                        DiagnosticSeverity.Error,
                        "The schema destination exists, is not owned by the manifest and differs from the schema.",
                        Path: currentPath
                    );
                    return planned;
                }
            }

            identities.AddFinalPath(currentPath);
            entries.Add(GenerationManifest.Schema(currentPath, desired));
            planned.Add(new(path, GenerationDestinationKind.Schema, existing, desired));
        }

        return planned;
    }

    private static GenerationPathOptions WithLoadedDocuments(
        GenerationPathOptions options,
        WorkspaceSnapshot workspace
    )
    {
        // Identities that are not file paths cannot name an output destination either, so they need no protection.
        var documents = workspace
            .Documents.Select(document =>
                GenerationPathPolicy.TryNormalizeFilePath(document.Identity, out var path)
                    ? path
                    : null
            )
            .OfType<string>()
            .Concat(options.ModelDocuments)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return options with { ModelDocuments = documents };
    }

    private sealed record OwnedOutput(
        ValidatedGenerationPath Path,
        byte[]? Content,
        ManifestEntry Entry,
        RegionOutput? Regions
    );

    private static Diagnostic RenderError(
        string transformation,
        string? template,
        string? path,
        Exception exception
    ) =>
        new(
            "GEN014",
            DiagnosticSeverity.Error,
            $"Transformation '{transformation}'{(template is null ? "" : $" (template '{template}')")} failed: {exception.Message}",
            Path: path,
            Transformation: transformation
        );
}
