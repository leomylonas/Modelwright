using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>Runs registered transformations and plans their text outputs.</summary>
/// <param name="paths">The root-relative configuration used to validate generation destinations.</param>
/// <param name="defaultRoot">The repository root to use when planning receives no override.</param>
public sealed class GenerationEngine(GenerationPathOptions paths, string? defaultRoot = null)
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

    internal void RegisterFormatter(string name, Func<IGenerationFormatter> resolve, FormatterStage stage) => formatting.Register(name, resolve, stage);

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
        return await PlanCoreAsync(workspace, services, root, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Plans only the registered schemas without loading models or running transformations or formatters.</summary>
    /// <remarks>
    /// Every other manifest entry, including previously managed schemas that are no longer registered, is preserved as is
    /// and its file is neither read nor changed. Only the schemas and the manifest can appear in the plan.
    /// </remarks>
    public GenerationPlan PlanSchemas(string? root = null, CancellationToken cancellationToken = default) =>
        PlanCoreAsync(null, null, root, cancellationToken).GetAwaiter().GetResult();

    /// <summary>Builds a generation plan for the selected planning scope.</summary>
    private async Task<GenerationPlan> PlanCoreAsync(
        WorkspaceSnapshot? workspace,
        IServiceProvider? services,
        string? root,
        CancellationToken cancellationToken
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
            return GenerationPlan.Blocked(diagnostics);

        var options = workspace is null ? paths : WithProtectedDocuments(workspace);
        if (!LoadedOwnership.TryOpen(options, root, defaultRoot, inspectOwnedPaths: true, cancellationToken, out var ownership, out var openError))
            return Failure(openError);

        var state = new PlanState(ownership.Policy, ownership.CanonicalRoot, useCrLf, diagnostics) { CurrentPath = paths.ManifestPath };
        try
        {
            if (LoadOwned(workspace is null, state, ownership, cancellationToken) is { } ownershipError)
                return Failure(ownershipError);

            var identities = new OutputIdentities(state.Owned);
            if (
                workspace is not null
                && await PlanWorkspaceOutputsAsync(workspace, services, state, identities, cancellationToken).ConfigureAwait(false) is { } outputError
            )
                return Failure(outputError);

            if (SchemaPlanner.Plan(schemas, state, identities, cancellationToken) is { } schemaError)
                return Failure(schemaError);

            PlanUnclaimedOwnedFiles(workspace is null, state, identities);
            state.Entries.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
            state.Files.Add(
                new(ownership.ManifestPath, GenerationDestinationKind.Manifest, ownership.ManifestContent, GenerationManifest.Write(state.Entries))
            );
            return GenerationPlan.Ready(diagnostics, ownership.Policy, state.Files);
        }
        catch (Exception exception) when (GenerationFiles.IsIoFailure(exception))
        {
            return Failure(GenerationDiagnostics.IoError(state.CurrentPath, exception));
        }

        // A blocked plan keeps diagnostics but never exposes partially planned writes.
        GenerationPlan Failure(Diagnostic diagnostic) => GenerationPlan.Blocked(diagnostics.Append(diagnostic));
    }

    private async ValueTask<Diagnostic?> PlanWorkspaceOutputsAsync(
        WorkspaceSnapshot workspace,
        IServiceProvider? services,
        PlanState state,
        OutputIdentities identities,
        CancellationToken cancellationToken
    )
    {
        var emissions = new List<GenerationEmission>();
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

        var (destinations, destinationError) = ValidateDestinations(state, emissions, cancellationToken);
        if (destinationError is not null)
            return destinationError;

        // Collect all final identities before matching, so a move wins over path fallback regardless of destination order.
        foreach (var (path, emission) in destinations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (identities.AddDestination(path, emission) is { } duplicateId)
                return duplicateId;
        }

        return await new OutputPlanner(formatting, state, identities).PlanAsync(destinations, cancellationToken).ConfigureAwait(false);
    }

    private GenerationPathOptions WithProtectedDocuments(WorkspaceSnapshot workspace)
    {
        // Identities that are not file paths cannot name an output destination either, so they need no protection.
        var documents = workspace
            .Documents.Select(document => GenerationPathPolicy.TryNormalizeFilePath(document.Identity, out var path) ? path : null)
            .OfType<string>()
            .Concat(paths.ModelDocuments)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return paths with { ModelDocuments = documents };
    }

    /// <summary>Reads and checks every file named by the manifest, skipping the unrelated ones when only schemas are planned.</summary>
    private static Diagnostic? LoadOwned(bool schemasOnly, PlanState state, LoadedOwnership ownership, CancellationToken cancellationToken)
    {
        for (var index = 0; index < ownership.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var owned = ownership.Describe(index);
            state.CurrentPath = owned.Path.RelativePath;
            if (!schemasOnly || owned.Entry.Mode == ManifestMode.Schema)
            {
                owned = ownership.Read(owned, out var error);
                if (error is not null)
                    return error;
            }
            state.Owned.Add(owned.Path.RelativePath, owned);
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
            if (!state.Policy.TryValidateOutput(emission.Path, out var path, out var error))
                return (destinations, error with { Transformation = emission.Transformation });
            destinations.Add((path, emission));
        }
        destinations.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path.RelativePath, right.Path.RelativePath));
        return (destinations, GenerationPathPolicy.ValidateDistinct(destinations.Select(destination => destination.Path)));
    }

    /// <summary>Deletes owned files that nothing claims any more, or carries their entries forward when only schemas are planned.</summary>
    private static void PlanUnclaimedOwnedFiles(bool schemasOnly, PlanState state, OutputIdentities identities)
    {
        foreach (var previous in state.Owned.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => item.Value))
        {
            if (identities.IsFinalPath(previous.Path.RelativePath))
                continue;
            if (schemasOnly)
            {
                state.Entries.Add(previous.Entry);
                continue;
            }
            if (!identities.IsContinuing(previous.Entry))
                previous.Regions?.WarnOfStaleDeletion(previous.Entry, state.Diagnostics);
            state.Files.Add(new(previous.Path, state.Policy.OwnedKind(previous.Entry), previous.Content, null));
        }
    }
}
