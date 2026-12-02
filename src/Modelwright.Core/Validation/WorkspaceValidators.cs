using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Modelwright.Core;

internal sealed class WorkspaceValidators
{
    private readonly List<Action<ValidationContext>> registrations = [];

    /// <summary>Registers a scoped validator invoked for each element assignable to the registered model type.</summary>
    internal void Add<T, TValidator>(IServiceCollection services)
        where T : class
        where TValidator : class, IModelValidator<T>
    {
        services.TryAddScoped<TValidator>();
        registrations.Add(ValidateElements<T, TValidator>);
    }

    /// <summary>Registers a scoped validator invoked once for the whole snapshot.</summary>
    internal void AddWorkspace<TValidator>(IServiceCollection services)
        where TValidator : class, IWorkspaceValidator
    {
        services.TryAddScoped<TValidator>();
        registrations.Add(ValidateWorkspace<TValidator>);
    }

    /// <summary>Runs validators in a caller-owned scope or creates and disposes a scope when none is supplied.</summary>
    internal void Run(WorkspaceSnapshot workspace, IServiceCollection services, CancellationToken cancellationToken, IServiceProvider? scopedServices)
    {
        if (registrations.Count == 0)
            return;

        if (scopedServices is not null)
        {
            RunInScope(workspace, scopedServices, cancellationToken);
            return;
        }

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        RunInScope(workspace, scope.ServiceProvider, cancellationToken);
    }

    /// <summary>Runs registrations in order and publishes their diagnostics after all have completed.</summary>
    private void RunInScope(WorkspaceSnapshot workspace, IServiceProvider services, CancellationToken cancellationToken)
    {
        var context = new ValidationContext(workspace, services, cancellationToken);
        foreach (var validate in registrations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            validate(context);
        }

        context.PublishDiagnostics();
    }

    /// <summary>Resolves the validator only if there is a matching model and reuses it for all matching elements.</summary>
    private static void ValidateElements<T, TValidator>(ValidationContext context)
        where T : class
        where TValidator : class, IModelValidator<T>
    {
        TValidator? validator = null;
        foreach (var element in context.Workspace.GetAll<T>())
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            try
            {
                validator ??= context.Services.GetRequiredService<TValidator>();
                validator.Validate(element, context);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                ReportFailure<TValidator>(context, exception, element);
                // Resolution failed, not validation of this element. Later elements would produce the same failure.
                if (validator is null)
                    return;
            }
        }
    }

    /// <summary>Validates the entire snapshot once, reporting validator failures without intercepting cancellation.</summary>
    private static void ValidateWorkspace<TValidator>(ValidationContext context)
        where TValidator : class, IWorkspaceValidator
    {
        try
        {
            context.Services.GetRequiredService<TValidator>().Validate(context);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ReportFailure<TValidator>(context, exception);
        }
    }

    /// <summary>Turns a validator failure into a diagnostic for the workspace or its affected element.</summary>
    private static void ReportFailure<TValidator>(ValidationContext context, Exception exception, object? element = null)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (element is null)
        {
            context.Report(ModelDiagnostics.WorkspaceValidatorFailed(typeof(TValidator), exception));
            return;
        }

        var name = context.Describe(element) ?? $"#{context.Workspace.GetElementIndex(element) + 1}";
        context.Report(ModelDiagnostics.ElementValidatorFailed(typeof(TValidator), element.GetType(), name, exception, context.SourceMap.GetLocation(element)));
    }
}
