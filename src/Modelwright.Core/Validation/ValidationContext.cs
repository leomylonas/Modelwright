namespace Modelwright.Core;

/// <summary>Provides workspace navigation, scoped services and diagnostic reporting during validation.</summary>
public sealed class ValidationContext
{
    private List<Diagnostic>? diagnostics;
    private Dictionary<object, string>? identifiers;

    /// <summary>Creates a shared context for one validation pass over an indexed snapshot.</summary>
    internal ValidationContext(WorkspaceSnapshot workspace, IServiceProvider services, CancellationToken cancellationToken)
    {
        Workspace = workspace;
        Services = services;
        CancellationToken = cancellationToken;
    }

    /// <summary>The workspace, including containment, reference resolution and structural diagnostics.</summary>
    public WorkspaceSnapshot Workspace { get; }

    /// <summary>The known source locations of workspace elements.</summary>
    public WorkspaceSourceMap SourceMap => Workspace.SourceMap;

    /// <summary>Services resolved from the current build scope.</summary>
    public IServiceProvider Services { get; }

    /// <summary>The cancellation token supplied to the workspace build.</summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>Reports a diagnostic without inferring a source location.</summary>
    public void Report(Diagnostic diagnostic) => (diagnostics ??= []).Add(diagnostic);

    /// <summary>Reports a diagnostic using the element's source location and default identifier, if known.</summary>
    public void Report(object element, string code, DiagnosticSeverity severity, string message, string? identifier = null)
    {
        var location = SourceMap.GetLocation(element);
        Report(new(code, severity, message, location?.Range, location?.Path, identifier ?? Describe(element, location)));
    }

    /// <summary>Reports an informational diagnostic for an element.</summary>
    public void Info(object element, string code, string message, string? identifier = null) =>
        Report(element, code, DiagnosticSeverity.Info, message, identifier);

    /// <summary>Reports a warning for an element.</summary>
    public void Warning(object element, string code, string message, string? identifier = null) =>
        Report(element, code, DiagnosticSeverity.Warning, message, identifier);

    /// <summary>Reports an error for an element.</summary>
    public void Error(object element, string code, string message, string? identifier = null) =>
        Report(element, code, DiagnosticSeverity.Error, message, identifier);

    /// <summary>Names an element by its first indexed identifier or, if unavailable, its semantic source path.</summary>
    internal string? Describe(object element, SourceLocation? location = null) =>
        GetIdentifier(element) ?? (location ?? SourceMap.GetLocation(element))?.SemanticPath;

    /// <summary>Looks up the first indexed identifier for this exact object, building the lookup on first use.</summary>
    private string? GetIdentifier(object element)
    {
        if (identifiers is null)
        {
            identifiers = new(ReferenceEqualityComparer.Instance);
            // The registry adds primary identifiers before aliases; keep the first entry for each instance.
            foreach (var symbol in Workspace.Registry.Symbols)
                identifiers.TryAdd(symbol.Target, symbol.Identifier);
        }

        return identifiers.GetValueOrDefault(element);
    }

    /// <summary>Attaches accumulated validator diagnostics to the snapshot after validation completes.</summary>
    internal void PublishDiagnostics()
    {
        if (diagnostics is not null)
            Workspace.IncludeValidationDiagnostics(diagnostics);
    }
}
