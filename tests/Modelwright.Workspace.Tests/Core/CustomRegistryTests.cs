using Modelwright.Core;
using Xunit;

namespace Modelwright.Workspace.Tests;

public class CustomRegistryTests
{
    [Fact]
    public void FindsAmbiguousCustomOccurrencesByCandidateWithoutReportingThemAsIncoming()
    {
        var first = new Item("First");
        var second = new Item("Second");
        var wrongType = new Other("Wrong");
        var owner = new Owner([first, second], wrongType, [new("First"), new("both"), new("Wrong"), new("missing")]);
        var snapshot = new WorkspaceBuilder()
            .AddProgrammaticModel(() => owner)
            .SetReferencePolicy<Owner>(nameof(Owner.Links), ReferencePolicy.Custom)
            .SetCustomReferenceResolver(
                (registry, query) =>
                    registry.Symbols.Where(symbol =>
                        ReferenceEquals(symbol.Scope, query.Scope) && (query.Identifier == "both" || symbol.Identifier == query.Identifier)
                    )
            )
            .Build();

        var registry = snapshot.Registry;
        var firstLink = registry.References[0];
        var ambiguous = registry.References[1];
        Assert.Same(first, firstLink.Target);
        Assert.Null(ambiguous.Target);
        Assert.Same(owner, ambiguous.Owner);
        Assert.Equal(nameof(Owner.Links), ambiguous.Member.Name);
        Assert.Equal(1, ambiguous.Item.Index);
        Assert.Equal("both", ambiguous.Query.Identifier);
        Assert.Equal(typeof(Item), ambiguous.Query.TargetType);
        Assert.Equal(ReferencePolicy.Custom, ambiguous.Query.Policy);
        Assert.Same(registry.GetScope(owner), ambiguous.Query.Scope);
        Assert.Equal([firstLink, ambiguous], registry.GetCandidateReferences(first));
        Assert.Same(ambiguous, Assert.Single(registry.GetCandidateReferences(second)));
        Assert.Same(firstLink, Assert.Single(registry.GetIncomingReferences(first)));
        Assert.Empty(registry.GetIncomingReferences(second));
        Assert.Empty(registry.GetCandidateReferences(new Item("First")));
        Assert.Empty(registry.GetCandidateReferences(wrongType));
        Assert.Equal([first, second], registry.GetCandidates(ambiguous.Query).Select(symbol => symbol.Target));
        Assert.All(registry.References.Skip(2), occurrence => Assert.Empty(registry.GetCandidates(occurrence.Query)));
        Assert.Equal(
            [("MOD001", "missing"), ("MOD003", "Wrong"), ("MOD005", "both")],
            snapshot.Diagnostics.Select(diagnostic => (diagnostic.Code, diagnostic.Identifier))
        );
    }

    [Fact]
    public void ResolverFailureRecordsAnUnresolvedOccurrenceAndDiscardsPartialMatches()
    {
        var item = new Item("First");
        var broken = new ModelReference<Item>("broken");
        var valid = new ModelReference<Item>("First");
        var owner = new Owner([item], new Other("Other"), [broken, valid]);
        var snapshot = new WorkspaceBuilder()
            .AddProgrammaticModel(() => owner)
            .SetReferencePolicy<Owner>(nameof(Owner.Links), ReferencePolicy.Custom)
            .SetCustomReferenceResolver(FindItems)
            .Build();

        Assert.False(snapshot.IsValid);
        var diagnostic = Assert.Single(snapshot.Diagnostics);
        Assert.Equal(("MOD008", DiagnosticSeverity.Error, "broken"), (diagnostic.Code, diagnostic.Severity, diagnostic.Identifier));
        Assert.Contains(nameof(FindItems), diagnostic.Message);
        Assert.Contains(nameof(Owner.Links), diagnostic.Message);
        Assert.Contains("FormatException: Invalid selector", diagnostic.Message);
        Assert.Null(diagnostic.Range);

        var occurrence = Assert.Single(snapshot.Registry.References, reference => reference.Query.Identifier == "broken");
        Assert.Same(owner, occurrence.Owner);
        Assert.Equal(nameof(Owner.Links), occurrence.Member.Name);
        Assert.Null(occurrence.Target);
        Assert.False(broken.IsResolved);
        Assert.Same(item, valid.Value);
        Assert.Equal("First", Assert.Single(snapshot.Registry.GetCandidateReferences(item)).Query.Identifier);

        static IEnumerable<ModelSymbol> FindItems(ModelRegistry registry, ReferenceQuery query)
        {
            yield return registry.Symbols.Single(symbol => symbol.Identifier == "First");
            if (query.Identifier == "broken")
                throw new FormatException("Invalid selector");
        }
    }

    [Fact]
    public void ResolverCancellationPropagates()
    {
        using var cancellation = new CancellationTokenSource();
        var builder = new WorkspaceBuilder()
            .AddProgrammaticModel(() => new GlobalLink(new("First")))
            .SetReferencePolicy<GlobalLink>(nameof(GlobalLink.Link), ReferencePolicy.Custom)
            .SetCustomReferenceResolver((_, _) => throw new OperationCanceledException(cancellation.Token));

        var exception = Assert.ThrowsAny<OperationCanceledException>(() => builder.Build(cancellation.Token));
        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    [Fact]
    public void IndexStrategyCanUseMemberMetadataAndExposeNestedSymbolsGlobally()
    {
        var item = new Item("Local");
        var owner = new Owner([item], new Other("Other"), []);
        var link = new ModelReference<Item>("PublicLocal");
        var snapshot = new WorkspaceBuilder()
            .AddProgrammaticModel(() => new GlobalLink(link))
            .AddProgrammaticModel(() => owner)
            .AddIndexStrategy<Item>(
                (model, context) =>
                {
                    var identifier = Assert.Single(context.Descriptor.Members, member => member.IsIdentifier);
                    var alias = "Public" + identifier.Property.GetValue(model);
                    return [new(alias, context.EnclosingScope.Parent!), new(alias, context.Scope.Parent!), new("bad.identifier")];
                }
            )
            .Build();

        Assert.Same(item, link.Value);
        Assert.Same(
            item,
            Assert
                .Single(snapshot.Registry.Symbols, symbol => symbol.Identifier == "PublicLocal" && ReferenceEquals(symbol.Scope, snapshot.Registry.GlobalScope))
                .Target
        );
        Assert.Same(snapshot.Registry.GetScope(owner), Assert.Single(snapshot.Registry.Symbols, symbol => symbol.Identifier == "Local").Scope);
        var diagnostic = Assert.Single(snapshot.Diagnostics);
        Assert.Equal(("MOD007", "bad.identifier"), (diagnostic.Code, diagnostic.Identifier));
    }

    [Fact]
    public void ProgrammaticModelsNeedNoPriorRootRegistration()
    {
        var item = new Item("Only");
        var snapshot = new WorkspaceBuilder().AddProgrammaticModel(() => item).Build();

        Assert.True(snapshot.IsValid);
        Assert.Same(item, Assert.Single(snapshot.Registry.Symbols).Target);
    }

    private sealed record GlobalLink(ModelReference<Item> Link);

    [ModelScope]
    private sealed record Owner(
        IReadOnlyList<Item> Items,
        Other Other,
        [property: ReferenceScope(ReferencePolicy.Global)] IReadOnlyList<ModelReference<Item>> Links
    );

    private sealed record Item([property: ModelIdentifier] string Name);

    private sealed record Other([property: ModelIdentifier] string Name);
}
