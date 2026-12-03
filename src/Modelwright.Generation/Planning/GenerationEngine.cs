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
        PlanState? state = null;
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

            state = new(policy, canonicalRoot, useCrLf, workspace is null, diagnostics) { CurrentPath = currentPath };
            if (LoadOwned(state, manifestPath, manifest, cancellationToken) is { } ownershipError)
                return Failure(ownershipError);

            var emissions = new List<GenerationEmission>();
            if (workspace is not null && RunTransformations(workspace, services, emissions, cancellationToken) is { } transformationError)
                return Failure(transformationError);
            var (destinations, destinationError) = ValidateDestinations(state, emissions, cancellationToken);
            if (destinationError is not null)
                return Failure(destinationError);

            // Collect all final identities before matching, so a move wins over path fallback regardless of destination order.
            var identities = new OutputIdentities(state.Owned);
            foreach (var (path, emission) in destinations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (identities.AddDestination(path, emission) is { } duplicateId)
                    return Failure(duplicateId);
            }

            if (await PlanOutputsAsync(state, destinations, identities, cancellationToken).ConfigureAwait(false) is { } outputError)
                return Failure(outputError);
            if (PlanSchemas(state, identities, cancellationToken) is { } schemaError)
                return Failure(schemaError);

            PlanUnclaimedOwnedFiles(state, identities);
            state.Entries.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
            state.Files.Add(new(manifestPath, GenerationDestinationKind.Manifest, manifest.Content, GenerationManifest.Write(state.Entries)));
            return new(diagnostics, policy, state.Files);
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            return Failure(GenerationDiagnostics.IoError(state?.CurrentPath ?? currentPath, exception));
        }

        // A blocked plan keeps diagnostics but never exposes partially planned writes.
        GenerationPlan Failure(Diagnostic diagnostic) => new(diagnostics.Append(diagnostic));
    }

    /// <summary>Reads and checks every file named by the manifest, skipping the unrelated ones when only schemas are planned.</summary>
    private static Diagnostic? LoadOwned(
        PlanState state,
        ValidatedGenerationPath manifestPath,
        GenerationManifest.LoadedManifest manifest,
        CancellationToken cancellationToken
    )
    {
        var (_, entries, ownedPaths) = manifest;
        for (var index = 0; index < entries.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = ownedPaths[index];
            state.CurrentPath = path.RelativePath;
            var entry = entries[index];
            // Schema-only planning keeps unrelated ownership without reading the file contents.
            if (state.SchemaOnly && entry.Mode != ManifestMode.Schema)
            {
                state.Owned.Add(path.RelativePath, new(path, null, entry, null));
                continue;
            }

            if (OwnedFileIntegrity.ReadAndCheck(entry, manifestPath, path, out var existing, out var regions) is { } integrityError)
                return integrityError;
            state.Owned.Add(path.RelativePath, new(path, existing, entry, regions));
        }
        return null;
    }

    /// <summary>Runs every transformation in registration order, collecting what they emit.</summary>
    private Diagnostic? RunTransformations(
        WorkspaceSnapshot workspace,
        IServiceProvider? services,
        List<GenerationEmission> emissions,
        CancellationToken cancellationToken
    )
    {
        foreach (var (name, run) in transformations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                run(workspace, new GenerationEmissionContext(emissions, name, services));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return GenerationDiagnostics.RenderError(name, null, null, exception);
            }
        }
        return null;
    }

    /// <summary>Validates each emitted destination and orders them by path, rejecting duplicates.</summary>
    private static (List<(ValidatedGenerationPath Path, GenerationEmission Emission)> Destinations, Diagnostic? Error) ValidateDestinations(
        PlanState state,
        List<GenerationEmission> emissions,
        CancellationToken cancellationToken
    )
    {
        var destinations = new List<(ValidatedGenerationPath Path, GenerationEmission Emission)>(emissions.Count);
        foreach (var emission in emissions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!state.Policy.TryValidate(emission.Path, GenerationDestinationKind.Output, out var path, out var error))
                return (destinations, error with { Transformation = emission.Transformation });
            destinations.Add((path, emission));
        }
        destinations.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path.RelativePath, right.Path.RelativePath));
        return (destinations, GenerationPathPolicy.ValidateDistinct(destinations.Select(destination => destination.Path)));
    }

    /// <summary>Deletes owned files that nothing claims any more, or carries their entries forward when only schemas are planned.</summary>
    private static void PlanUnclaimedOwnedFiles(PlanState state, OutputIdentities identities)
    {
        foreach (var previous in state.Owned.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => item.Value))
        {
            if (identities.IsFinalPath(previous.Path.RelativePath))
                continue;
            if (state.SchemaOnly)
            {
                state.Entries.Add(previous.Entry);
                continue;
            }

            if (!identities.IsContinuing(previous.Entry))
                previous.Regions?.WarnOfStaleDeletion(previous.Entry, state.Diagnostics);
            state.Files.Add(new(previous.Path, state.Policy.OwnedKind(previous.Entry), previous.Content, null));
        }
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
