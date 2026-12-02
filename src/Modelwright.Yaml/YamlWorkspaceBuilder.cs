using Modelwright.Core;
using YamlDotNet.Core;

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
    public YamlWorkspaceBuilder RegisterModel<T>(
        string pattern,
        string schemaPath,
        DocumentCardinality cardinality = DocumentCardinality.Collection
    )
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
    public WorkspaceSnapshot Build(
        string sourceIdentity,
        string text,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceIdentity);
        ArgumentNullException.ThrowIfNull(text);
        return Build([(sourceIdentity, text, null)], [], cancellationToken);
    }

    /// <summary>Builds a workspace from provider text without consulting the filesystem.</summary>
    public WorkspaceSnapshot Build(
        IModelDocumentProvider provider,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(provider);
        return Build(
            provider
                .GetDocuments()
                .Select(document => (document.Identity, (string?)document.Text, document.RootType)),
            [],
            cancellationToken
        );
    }

    /// <summary>Discovers and reads matching files in a repository directory without following symbolic links.</summary>
    /// <param name="repositoryDirectory">The directory in which to discover model documents.</param>
    /// <param name="cancellationToken">Cancels discovery and validation.</param>
    /// <param name="services">Optional caller-owned scoped provider for validators; otherwise the workspace creates its own scope.</param>
    public WorkspaceSnapshot BuildFromDirectory(
        string repositoryDirectory,
        CancellationToken cancellationToken = default,
        IServiceProvider? services = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryDirectory);
        var root = Path.GetFullPath(repositoryDirectory);
        List<(string Identity, string? Text, Type? RootType)> inputs = [];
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
                var identity = Path.GetRelativePath(root, path)
                    .Replace(Path.DirectorySeparatorChar, '/');
                if (!registrations.Any(registration => registration.Matches(identity)))
                    continue;
                string? text = null;
                try
                {
                    text = File.ReadAllText(path);
                }
                catch (Exception exception)
                    when (exception is IOException or UnauthorizedAccessException)
                {
                    diagnostics.Add(
                        new(
                            "YAML005",
                            DiagnosticSeverity.Error,
                            $"Could not read model document: {exception.Message}",
                            Path: identity
                        )
                    );
                }
                inputs.Add((identity, text, null));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            diagnostics.Add(
                new(
                    "YAML005",
                    DiagnosticSeverity.Error,
                    $"Could not discover model documents: {exception.Message}",
                    Path: root
                )
            );
        }
        return Build(inputs, diagnostics, cancellationToken, services);
    }

    private WorkspaceSnapshot Build(
        IEnumerable<(string Identity, string? Text, Type? RootType)> inputs,
        List<Diagnostic> diagnostics,
        CancellationToken cancellationToken,
        IServiceProvider? services = null
    )
    {
        var sourceMap = new WorkspaceSourceMapBuilder();
        ReportRegistrationConflicts(diagnostics);
        List<WorkspaceDocument> documents = [];
        Dictionary<ModelDocumentRegistration, int> counts = [];
        HashSet<ModelDocumentRegistration> uncertain = [];
        foreach (
            var group in inputs
                .GroupBy(document => document.Identity, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var identity = group.Key;
            var input = group.First();
            if (group.Skip(1).Any())
            {
                diagnostics.Add(
                    new(
                        "YAML003",
                        DiagnosticSeverity.Error,
                        "The document provider returned this identity more than once.",
                        Path: identity
                    )
                );
                uncertain.UnionWith(
                    registrations.Where(registration => registration.Matches(identity))
                );
                documents.Add(new(identity, Text: null, RootType: null, Root: null));
                continue;
            }

            var matches = registrations
                .Where(registration =>
                    registration.Matches(identity)
                    && (input.RootType is null || input.RootType == registration.RootType)
                )
                .ToArray();
            if (matches.Length != 1)
            {
                var message =
                    matches.Length == 0
                        ? input.RootType is null
                            ? "No model registration matches this document."
                            : $"No model registration for '{input.RootType}' matches this document."
                        : $"Multiple model registrations match this document: {string.Join(", ", matches
                        .Select(match => $"{match.RootType} ({match.Pattern})").Order(StringComparer.Ordinal))}.";
                diagnostics.Add(new("YAML003", DiagnosticSeverity.Error, message, Path: identity));
                uncertain.UnionWith(
                    registrations.Where(registration => registration.Matches(identity))
                );
                documents.Add(new(identity, input.Text, RootType: null, Root: null));
                continue;
            }

            var selected = matches[0];
            counts[selected] = counts.GetValueOrDefault(selected) + 1;
            documents.Add(
                input.Text is { } text
                    ? Read(identity, text, selected.RootType, diagnostics, sourceMap)
                    : new(identity, Text: null, selected.RootType, Root: null)
            );
        }

        foreach (var registration in registrations)
        {
            var count = counts.GetValueOrDefault(registration);
            if (
                registration.Cardinality == DocumentCardinality.Singleton
                && (count > 1 || count == 0 && !uncertain.Contains(registration))
            )
                diagnostics.Add(
                    new(
                        "YAML004",
                        DiagnosticSeverity.Error,
                        $"Singleton registration for '{registration.RootType}' requires exactly one document, but found {count}.",
                        Path: registration.Pattern
                    )
                );
        }
        return Workspace.BuildDocuments(
            documents,
            diagnostics,
            sourceMap.Build(),
            cancellationToken,
            services
        );
    }

    private void ReportRegistrationConflicts(List<Diagnostic> diagnostics)
    {
        foreach (var group in registrations.GroupBy(registration => registration.RootType))
            if (group.Skip(1).Any())
                diagnostics.Add(
                    new(
                        "YAML003",
                        DiagnosticSeverity.Error,
                        $"Root type '{group.Key}' has multiple model registrations."
                    )
                );

        foreach (var (path, message) in SchemaDestinationConflicts())
            diagnostics.Add(new("YAML003", DiagnosticSeverity.Error, message, Path: path));
    }

    // Different root types cannot share one schema destination; the comparison ignores case so schemas stay portable.
    internal IEnumerable<(string Path, string Message)> SchemaDestinationConflicts()
    {
        foreach (
            var group in registrations
                .GroupBy(registration => registration.SchemaPath, StringComparer.OrdinalIgnoreCase)
                .OrderBy(
                    group => group.Min(registration => registration.SchemaPath),
                    StringComparer.Ordinal
                )
        )
        {
            var types = group
                .Select(registration => registration.RootType)
                .Distinct()
                .Select(type => type.ToString())
                .Order(StringComparer.Ordinal)
                .ToArray();
            if (types.Length > 1)
                yield return (
                    group
                        .Select(registration => registration.SchemaPath)
                        .Min(StringComparer.Ordinal)!,
                    $"Multiple root types share a schema destination: {string.Join(", ", types)}."
                );
        }
    }

    private static WorkspaceDocument Read(
        string identity,
        string text,
        Type rootType,
        List<Diagnostic> diagnostics,
        WorkspaceSourceMapBuilder sourceMap
    )
    {
        try
        {
            var root = YamlJsonDocument.Read(text, rootType, out var tree);
            YamlSourceBinder.Bind(identity, root, tree, sourceMap);
            return new(identity, text, rootType, root);
        }
        catch (YamlException exception)
        {
            diagnostics.Add(
                new(
                    "YAML001",
                    DiagnosticSeverity.Error,
                    exception.Message,
                    new YamlSourceLines(text).Range(exception.Start, exception.End),
                    identity
                )
            );
        }
        catch (YamlJsonDocument.DocumentContractException exception)
        {
            diagnostics.Add(
                new(
                    "YAML002",
                    DiagnosticSeverity.Error,
                    exception.Message,
                    exception.Range,
                    identity,
                    exception.Member
                )
            );
        }
        return new(identity, text, rootType, Root: null);
    }
}
