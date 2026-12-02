using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Modelwright.Core;

internal sealed class WorkspaceValidators
{
    private readonly List<Action<ValidationContext>> registrations = [];

    internal void Add<T, TValidator>(IServiceCollection services)
        where T : class
        where TValidator : class, IModelValidator<T>
    {
        services.TryAddScoped<TValidator>();
        registrations.Add(ValidateElements<T, TValidator>);
    }

    internal void AddWorkspace<TValidator>(IServiceCollection services)
        where TValidator : class, IWorkspaceValidator
    {
        services.TryAddScoped<TValidator>();
        registrations.Add(ValidateWorkspace<TValidator>);
    }

    internal void Run(
        WorkspaceSnapshot workspace,
        IServiceCollection services,
        CancellationToken cancellationToken,
        IServiceProvider? scopedServices
    )
    {
        if (registrations.Count == 0)
            return;

        if (scopedServices is not null)
        {
            RunInScope(workspace, scopedServices, cancellationToken);
            return;
        }

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true }
        );
        using var scope = provider.CreateScope();
        RunInScope(workspace, scope.ServiceProvider, cancellationToken);
    }

    private void RunInScope(
        WorkspaceSnapshot workspace,
        IServiceProvider services,
        CancellationToken cancellationToken
    )
    {
        var context = new ValidationContext(workspace, services, cancellationToken);
        foreach (var validate in registrations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            validate(context);
        }

        context.PublishDiagnostics();
    }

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
                if (validator is null)
                    return;
            }
        }
    }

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

    private static void ReportFailure<TValidator>(
        ValidationContext context,
        Exception exception,
        object? element = null
    )
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        const string code = "MOD008";
        var detail = $"{exception.GetType().Name}: {exception.Message}";
        if (element is null)
        {
            context.Report(
                new(
                    code,
                    DiagnosticSeverity.Error,
                    $"Validator '{typeof(TValidator)}' failed for the workspace: {detail}"
                )
            );
            return;
        }

        var name = context.Describe(element)
            ?? $"#{context.Workspace.GetElementIndex(element) + 1}";
        context.Error(
            element,
            code,
            $"Validator '{typeof(TValidator)}' failed for '{element.GetType()}' element '{name}': {detail}",
            name
        );
    }
}
