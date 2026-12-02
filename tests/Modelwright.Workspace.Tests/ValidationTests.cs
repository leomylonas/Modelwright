using Microsoft.Extensions.DependencyInjection;
using Modelwright.Core;
using Xunit;

namespace Modelwright.Workspace.Tests;

public class ValidationTests
{
    [Fact]
    public void ValidatesAssignableRootsAndContainedModelsAfterResolvingReferences()
    {
        var workspace = new WorkspaceBuilder()
            .AddProgrammaticModel(() =>
                new Group(
                    "group",
                    [new Link("valid", new("target")), new Link("broken", new("missing"))]
                )
            )
            .AddProgrammaticModel(() => new Target("target"))
            .AddValidator<Model, NameValidator>()
            .AddValidator<Link, LinkValidator>()
            .Build();

        Assert.False(workspace.IsValid);
        Assert.Equal(
            ["broken", "group", "target", "valid"],
            workspace
                .Diagnostics.Where(diagnostic => diagnostic.Code == "TEST001")
                .Select(diagnostic => diagnostic.Identifier)
        );
        Assert.Equal(
            "valid links to target",
            Assert.Single(workspace.Diagnostics, diagnostic => diagnostic.Code == "TEST002").Message
        );
        Assert.Contains(workspace.Diagnostics, diagnostic =>
            diagnostic.Code == "MOD001" && diagnostic.Identifier == "missing"
        );
        Assert.All(workspace.Diagnostics, diagnostic => Assert.Null(diagnostic.Range));
    }

    [Fact]
    public void WholeWorkspaceValidationSharesScopedConsumerServicesAndDisposesThemPerBuild()
    {
        var disposedCounts = new List<int>();
        var builder = new WorkspaceBuilder()
            .AddProgrammaticModel(() => new Target("one"))
            .AddProgrammaticModel(() => new Target("two"))
            .AddValidator<Model, CountingValidator>()
            .AddWorkspaceValidator<CountValidator>();
        builder.Services.AddScoped(_ => new Counter(disposedCounts));

        var first = builder.Build();
        var second = builder.Build();

        foreach (var workspace in new[] { first, second })
        {
            Assert.True(workspace.IsValid);
            Assert.Equal("Validated 2 of 2 roots", Assert.Single(workspace.Diagnostics).Message);
        }
        Assert.Equal([2, 2], disposedCounts);
    }

    [Fact]
    public void ValidatorFailuresNameTheValidatorAndElementWithoutStoppingOtherValidation()
    {
        var workspace = new WorkspaceBuilder()
            .AddProgrammaticModel(() => new Target("broken"))
            .AddProgrammaticModel(() => new Target("valid"))
            .AddValidator<Target, FailingValidator>()
            .AddWorkspaceValidator<MissingDependencyValidator>()
            .Build();

        Assert.False(workspace.IsValid);
        var failures = workspace
            .Diagnostics.Where(diagnostic => diagnostic.Code == "MOD008")
            .ToArray();
        var elementFailure = Assert.Single(failures, diagnostic =>
            diagnostic.Identifier == "broken"
        );
        Assert.Equal(DiagnosticSeverity.Error, elementFailure.Severity);
        Assert.Contains(nameof(FailingValidator), elementFailure.Message);
        Assert.Contains("broken", elementFailure.Message);
        Assert.Contains("Cannot check this target", elementFailure.Message);
        var workspaceFailure = Assert.Single(failures, diagnostic => diagnostic.Identifier is null);
        Assert.Contains(nameof(MissingDependencyValidator), workspaceFailure.Message);
        Assert.Contains(nameof(Counter), workspaceFailure.Message);
        Assert.Equal(
            "valid",
            Assert.Single(workspace.Diagnostics, diagnostic => diagnostic.Code == "TEST004").Message
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellationPropagatesAndDisposesScopedServices(bool cancelBuildToken)
    {
        using var cancellation = new CancellationTokenSource();
        var disposedCounts = new List<int>();
        var builder = new WorkspaceBuilder()
            .AddProgrammaticModel(() => new Target("first"))
            .AddProgrammaticModel(() => new Target("second"))
            .AddValidator<Target, CancelingValidator>();
        builder.Services.AddScoped(_ => new Counter(disposedCounts));
        builder.Services.AddSingleton<Action<CancellationToken>>(_ =>
            token =>
            {
                if (!cancelBuildToken)
                    throw new OperationCanceledException(token);

                cancellation.Cancel();
            }
        );

        var exception = Assert.ThrowsAny<OperationCanceledException>(() =>
            builder.Build(cancellation.Token)
        );
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal([1], disposedCounts);
    }

    [Fact]
    public void CancellationStopsLaterProgrammaticFactories()
    {
        using var cancellation = new CancellationTokenSource();
        var builder = new WorkspaceBuilder()
            .AddProgrammaticModel(() =>
            {
                cancellation.Cancel();
                return new Target("first");
            })
            .AddProgrammaticModel<Target>(() =>
                throw new InvalidOperationException("A canceled build ran another factory")
            );

        var exception = Assert.ThrowsAny<OperationCanceledException>(() =>
            builder.Build(cancellation.Token)
        );
        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    private abstract record Model([property: ModelIdentifier] string Name);

    private sealed record Group(string Name, IReadOnlyList<Model> Items) : Model(Name);

    private sealed record Target(string Name) : Model(Name);

    private sealed record Link(string Name, ModelReference<Target> Reference) : Model(Name);

    private sealed class NameValidator : IModelValidator<Model>
    {
        public void Validate(Model element, ValidationContext context) =>
            context.Warning(element, "TEST001", element.Name);
    }

    private sealed class LinkValidator : IModelValidator<Link>
    {
        public void Validate(Link element, ValidationContext context)
        {
            if (element.Reference.TryGetValue(out var target))
                context.Info(element, "TEST002", $"{element.Name} links to {target.Name}");
        }
    }

    private sealed class CountingValidator(Counter counter) : IModelValidator<Model>
    {
        public void Validate(Model element, ValidationContext context) => counter.Count++;
    }

    private sealed class CountValidator : IWorkspaceValidator
    {
        public void Validate(ValidationContext context)
        {
            var count = context.Services.GetRequiredService<Counter>().Count;
            if (
                context
                    .Workspace.GetRoots<Model>()
                    .All(model => context.SourceMap.GetLocation(model) is null)
            )
                context.Report(
                    new(
                        "TEST003",
                        DiagnosticSeverity.Info,
                        $"Validated {count} of {context.Workspace.Roots.Count} roots"
                    )
                );
        }
    }

    private sealed class FailingValidator : IModelValidator<Target>
    {
        public void Validate(Target element, ValidationContext context)
        {
            if (element.Name == "broken")
                throw new InvalidOperationException("Cannot check this target");

            context.Info(element, "TEST004", element.Name);
        }
    }

    private sealed class MissingDependencyValidator(Counter counter) : IWorkspaceValidator
    {
        public void Validate(ValidationContext context) =>
            context.Report(new("TEST005", DiagnosticSeverity.Info, $"{counter.Count} elements"));
    }

    private sealed class CancelingValidator(Counter counter, Action<CancellationToken> cancel)
        : IModelValidator<Target>
    {
        public void Validate(Target element, ValidationContext context)
        {
            counter.Count++;
            cancel(context.CancellationToken);
        }
    }

    private sealed class Counter(List<int> disposedCounts) : IDisposable
    {
        public int Count { get; set; }

        public void Dispose() => disposedCounts.Add(Count);
    }
}
