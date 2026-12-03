using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>Registers YAML model documents and builds typed workspace snapshots.</summary>
public sealed class YamlWorkspaceBuilder
{
    private readonly List<ModelDocumentRegistration> registrations = [];

    /// <summary>Configures programmatic models and shared workspace behaviour.</summary>
    public WorkspaceBuilder Workspace { get; } = new();

    /// <summary>The configured root types, discovery patterns and schema destinations.</summary>
    public IReadOnlyList<ModelDocumentRegistration> Registrations => registrations.AsReadOnly();

    /// <summary>Registers a root type with a document discovery pattern and schema destination.</summary>
    public YamlWorkspaceBuilder RegisterModel<T>(string pattern, string schemaPath, DocumentCardinality cardinality = DocumentCardinality.Collection)
        where T : class
    {
        ModelDocumentRegistration.ValidatePath(pattern, nameof(pattern));
        ModelDocumentRegistration.ValidatePath(schemaPath, nameof(schemaPath));
        if (!Enum.IsDefined(cardinality))
            throw new ArgumentOutOfRangeException(nameof(cardinality));
        registrations.Add(new(typeof(T), pattern, schemaPath, cardinality));
        return this;
    }

    /// <summary>Builds a workspace using the supplied text as the only document input.</summary>
    /// <exception cref="OperationCanceledException">The token was canceled; no snapshot is produced.</exception>
    public WorkspaceSnapshot Build(string sourceIdentity, string text, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceIdentity);
        ArgumentNullException.ThrowIfNull(text);
        return Build([new(sourceIdentity, text, null)], [], cancellationToken);
    }

    /// <summary>Builds a workspace from provider text without consulting the filesystem.</summary>
    public WorkspaceSnapshot Build(IModelDocumentProvider provider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return Build(provider.GetDocuments().Select(document => new DocumentInput(document.Identity, document.Text, document.RootType)), [], cancellationToken);
    }

    /// <summary>Discovers and reads matching files in a repository directory without following symbolic links.</summary>
    /// <param name="repositoryDirectory">The directory in which to discover model documents.</param>
    /// <param name="cancellationToken">Cancels discovery and validation.</param>
    /// <param name="services">Optional caller-owned scoped provider for validators; otherwise the workspace creates its own scope.</param>
    public WorkspaceSnapshot BuildFromDirectory(string repositoryDirectory, CancellationToken cancellationToken = default, IServiceProvider? services = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryDirectory);
        var root = Path.GetFullPath(repositoryDirectory);
        List<DocumentInput> inputs = [];
        List<Diagnostic> diagnostics = [];
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false,
            };
            foreach (var path in Directory.EnumerateFiles(root, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var identity = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
                if (!registrations.Any(registration => registration.Matches(identity)))
                    continue;
                string? text = null;
                try
                {
                    text = File.ReadAllText(path);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    diagnostics.Add(YamlDiagnostics.DocumentReadFailed(identity, exception));
                }
                // A discovered but unreadable file still counts towards its registration's cardinality.
                inputs.Add(new(identity, text, null));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            diagnostics.Add(YamlDiagnostics.DocumentDiscoveryFailed(root, exception));
        }
        return Build(inputs, diagnostics, cancellationToken, services);
    }

    /// <summary>Selects one registration per input identity and builds a snapshot with typed documents and source locations.</summary>
    private WorkspaceSnapshot Build(
        IEnumerable<DocumentInput> inputs,
        List<Diagnostic> diagnostics,
        CancellationToken cancellationToken,
        IServiceProvider? services = null
    )
    {
        var selection = DocumentSelection.Select(registrations, inputs, cancellationToken);
        diagnostics.AddRange(selection.Diagnostics);
        var sourceMap = new WorkspaceSourceMapBuilder();
        List<WorkspaceDocument> documents = [];
        foreach (var (identity, text, registration) in selection.Documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            documents.Add(
                registration is null ? new(identity, text, RootType: null, Root: null)
                : text is null ? new(identity, Text: null, registration.RootType, Root: null)
                : YamlJsonDocument.Read(identity, text, registration.RootType, diagnostics, sourceMap)
            );
        }

        // A failed document may have held the target of a reference, so unresolved and wrong-type targets prove nothing.
        Func<Diagnostic, bool>? keep = documents.Exists(static document => document.Root is null)
            ? static diagnostic => diagnostic.Code is not (ModelDiagnostics.UnresolvedReferenceCode or ModelDiagnostics.WrongReferenceTypeCode)
            : null;
        return Workspace.BuildDocuments(new(documents, diagnostics, sourceMap.Build(), keep), cancellationToken, services);
    }
}
