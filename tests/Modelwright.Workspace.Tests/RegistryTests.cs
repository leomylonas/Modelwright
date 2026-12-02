using Modelwright.Core;
using Xunit;

namespace Modelwright.Workspace.Tests;

public class RegistryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolvesForwardAndCyclicReferencesAcrossAndWithinRoots(bool reverse)
    {
        var a = new Entity("A", new("B"), [new("C")]);
        var b = new Entity("B", new("A"), []);
        var c = new Entity("C", new("A"), []);
        Assert.False(a.Link.TryGetValue(out _));
        Assert.Contains("'B' is unresolved", Assert.Throws<InvalidOperationException>(() => a.Link.Value).Message);

        var builder = new WorkspaceBuilder().RegisterModel<Document>();
        var first = new Document([a, c]);
        var second = new Document([b]);
        builder.AddProgrammaticModel(() => reverse ? second : first)
            .AddProgrammaticModel(() => reverse ? first : second);
        var snapshot = builder.Build();

        Assert.Empty(snapshot.Diagnostics);
        Assert.True(a.Link.TryGetValue(out var target));
        Assert.Same(b, target);
        Assert.Same(a, b.Link.Value);
        Assert.Same(c, a.Related[0].Value);
        Assert.Same(a, c.Link.Value);
        Assert.Empty(snapshot.GetChildren(a));
    }

    [Fact]
    public void AppliesLocalAncestorAndQualifiedVisibilityBeforeBinding()
    {
        var outer = new Field("Status");
        var aStatus = new Field("Status");
        var bStatus = new Field("Status");
        var references = new Index(new("Status"), new("Status"), new("B.Status"), new("Status"));
        var inner = new InnerScope(new Other("Status"), references);
        var a = new Scope("A", aStatus, inner);
        var b = new Scope("B", bStatus, null);
        var builder = new WorkspaceBuilder().RegisterModel<object>()
            .AddProgrammaticModel(() => a).AddProgrammaticModel(() => b).AddProgrammaticModel(() => outer)
            .AddProgrammaticModel(() => new Other("Status"));

        var snapshot = builder.Build();

        Assert.Same(inner.Other, references.Local.Value);
        Assert.Same(aStatus, references.Ancestors.Value);
        Assert.Same(bStatus, references.Qualified.Value);
        Assert.Same(outer, references.Default.Value);
        Assert.Empty(snapshot.Diagnostics);
        foreach (var occurrence in snapshot.Registry.References)
            Assert.Same(occurrence.Target, Assert.Single(snapshot.Registry.GetCandidates(occurrence.Query)).Target);
    }

    [Fact]
    public void ListsOnlyCompatibleVisibleCandidatesAndDiagnosesWhyBindingFailed()
    {
        var primitive = new Primitive("Text");
        var modelled = new Enumeration("Choice");
        var collidingPrimitive = new Primitive("Shared");
        var collidingEnum = new Enumeration("Shared");
        var links = new TypeLinks([new("Text"), new("Choice"), new("text"), new("Shared"), new("Duplicate"),
            new("Status"), new(""), new("Bad.Dot")]);
        var builder = new WorkspaceBuilder().RegisterModel<object>()
            .AddProgrammaticModel(() => links).AddProgrammaticModel(() => primitive)
            .AddProgrammaticModel(() => modelled).AddProgrammaticModel(() => collidingPrimitive)
            .AddProgrammaticModel(() => collidingEnum).AddProgrammaticModel(() => new Field("Status"))
            .AddProgrammaticModel(() => new Primitive("Duplicate"))
            .AddProgrammaticModel(() => new Primitive("Duplicate"))
            .AddProgrammaticModel(() => new Primitive(""))
            .AddProgrammaticModel(() => new Primitive("Bad.Dot"));
        var snapshot = builder.Build();

        Assert.Same(primitive, links.Items[0].Value);
        Assert.Same(modelled, links.Items[1].Value);
        Assert.All(links.Items.Skip(2), link => Assert.False(link.IsResolved));
        var occurrences = snapshot.Registry.References;
        Assert.Same(modelled, Assert.Single(snapshot.Registry.GetCandidates(occurrences[1].Query)).Target);
        Assert.Empty(snapshot.Registry.GetCandidates(occurrences[2].Query));
        Assert.Collection(snapshot.Registry.GetCandidates(occurrences[3].Query),
            candidate => Assert.Same(collidingPrimitive, candidate.Target),
            candidate => Assert.Same(collidingEnum, candidate.Target));
        Assert.Empty(snapshot.Registry.GetCandidates(occurrences[5].Query));
        Assert.Same(occurrences[1], Assert.Single(snapshot.Registry.GetIncomingReferences(modelled)));
        Assert.Equal(3, occurrences[3].ItemIndex);
        Assert.Null(occurrences[3].Target);
        Assert.Equal(
            [("MOD001", ""), ("MOD001", "Bad.Dot"), ("MOD001", "text"), ("MOD002", "Duplicate"),
                ("MOD003", "Status"), ("MOD005", "Duplicate"), ("MOD005", "Shared"), ("MOD007", ""), ("MOD007", "Bad.Dot")],
            snapshot.Diagnostics.Select(diagnostic => (diagnostic.Code, diagnostic.Identifier))
                .OrderBy(issue => issue.Code, StringComparer.Ordinal).ThenBy(issue => issue.Identifier, StringComparer.Ordinal));
    }

    [Fact]
    public void ExplicitOverridesWinAndCustomLookupUsesIndexedAliases()
    {
        var enclosing = new ConfiguredScope("attribute-name",
            new ConfiguredLinks(new("alias"), new("alias"), new("canonical")), new Field("canonical"));
        var builder = new WorkspaceBuilder().RegisterModel<ConfiguredScope>()
            .AddProgrammaticModel(() => enclosing)
            .SetIdentifier<ConfiguredScope>(scope => "custom-name")
            .SetScope<ConfiguredScope>(opensScope: true)
            .SetDefaultReferencePolicy(ReferencePolicy.Local)
            .SetReferencePolicy<ConfiguredLinks>(nameof(ConfiguredLinks.Custom), ReferencePolicy.Custom)
            .AddIndexAliases<Field>(field => ["alias", field.Name, "alias"])
            .SetCustomReferenceResolver((registry, query) =>
                registry.GetCandidates(query with { Identifier = "custom-name." + query.Identifier, Policy = ReferencePolicy.Qualified }));

        var snapshot = builder.Build();

        Assert.Empty(snapshot.Diagnostics);
        Assert.Equal("custom-name", snapshot.Registry.GetScope(enclosing)?.Name);
        Assert.Same(enclosing.Field, enclosing.Links.Custom.Value);
        Assert.Same(enclosing.Field, enclosing.Links.Default.Value);
        Assert.Same(enclosing.Field, enclosing.Links.Ordinary.Value);
        var custom = Assert.Single(snapshot.Registry.References, reference => reference.Member.Name == nameof(ConfiguredLinks.Custom));
        Assert.Equal(ReferencePolicy.Custom, custom.Query.Policy);
        Assert.Same(enclosing.Field, Assert.Single(snapshot.Registry.GetCandidates(custom.Query)).Target);
        Assert.Throws<InvalidOperationException>(() => builder.SetScope<ConfiguredScope>(opensScope: false));
        Assert.Throws<InvalidOperationException>(() =>
            builder.SetReferencePolicy<ConfiguredLinks>(nameof(ConfiguredLinks.Custom), ReferencePolicy.Local));
        Assert.Throws<InvalidOperationException>(() => builder.SetIdentifier<ConfiguredScope>(_ => "conflict"));
    }

    [Fact]
    public void ResolvesDictionaryValuesAndIdentifiesTheirOccurrencesByKey()
    {
        var status = new Field("Status");
        var required = new ModelReference<Field>("Status");
        var missing = new ModelReference<Field>("Missing");
        var map = new FieldMap(new Dictionary<string, ModelReference<Field>>
        {
            ["primary"] = required,
            ["secondary"] = missing,
        });
        var snapshot = new WorkspaceBuilder().RegisterModel<object>()
            .AddProgrammaticModel(() => map).AddProgrammaticModel(() => status).Build();

        Assert.Same(status, required.Value);
        Assert.False(missing.IsResolved);
        Assert.Empty(snapshot.GetChildren(map));
        Assert.Equal("primary", Assert.Single(snapshot.Registry.GetIncomingReferences(status)).ItemKey);
        Assert.Equal("secondary", Assert.Single(snapshot.Registry.References, occurrence => occurrence.Target is null).ItemKey);
        Assert.Equal("MOD001", Assert.Single(snapshot.Diagnostics).Code);
    }

    [Fact]
    public void AWrapperSharedByDifferentScopesCannotBindToAnArbitraryTarget()
    {
        var link = new ModelReference<Field>("Status");
        var a = new SharedOwner("A", new("Status"), link);
        var b = new SharedOwner("B", new("Status"), link);
        var snapshot = new WorkspaceBuilder().RegisterModel<SharedOwner>()
            .AddProgrammaticModel(() => a).AddProgrammaticModel(() => b).Build();

        Assert.False(link.IsResolved);
        Assert.Collection(snapshot.Registry.References,
            occurrence => { Assert.Same(a, occurrence.Owner); Assert.Null(occurrence.Target); },
            occurrence => { Assert.Same(b, occurrence.Owner); Assert.Null(occurrence.Target); });
        Assert.Empty(snapshot.Registry.GetIncomingReferences(a.Field));
        Assert.Empty(snapshot.Registry.GetIncomingReferences(b.Field));
        Assert.Collection(snapshot.Diagnostics, first => Assert.Equal("MOD005", first.Code),
            second => Assert.Equal("MOD005", second.Code));
    }

    [ModelScope]
    private sealed record SharedOwner([property: ModelIdentifier] string Name, Field Field,
        [property: ReferenceScope(ReferencePolicy.Local)] ModelReference<Field> Link);

    private sealed record FieldMap(IReadOnlyDictionary<string, ModelReference<Field>> Fields);

    private sealed record ConfiguredScope([property: ModelIdentifier] string Name, ConfiguredLinks Links, Field Field);
    private sealed record ConfiguredLinks(
        [property: ReferenceScope(ReferencePolicy.Global)] ModelReference<Field> Custom,
        ModelReference<Field> Default,
        ModelReference<Field> Ordinary);

    private abstract record DataType([property: ModelIdentifier] string Name);
    private sealed record Primitive(string Name) : DataType(Name);
    private sealed record Enumeration(string Name) : DataType(Name);
    private sealed record TypeLinks(IReadOnlyList<ModelReference<DataType>> Items);

    [ModelScope]
    private sealed record Scope([property: ModelIdentifier] string Name, Field Field, InnerScope? Inner);
    [ModelScope]
    private sealed record InnerScope(Other Other, Index Index);
    private sealed record Field([property: ModelIdentifier] string Name);
    private sealed record Other([property: ModelIdentifier] string Name);
    private sealed record Index(
        [property: ReferenceScope(ReferencePolicy.Local)] ModelReference<Other> Local,
        [property: ReferenceScope(ReferencePolicy.Ancestors)] ModelReference<Field> Ancestors,
        [property: ReferenceScope(ReferencePolicy.Qualified)] ModelReference<Field> Qualified,
        ModelReference<Field> Default);

    private sealed record Entity([property: ModelIdentifier] string Name, ModelReference<Entity> Link,
        IReadOnlyList<ModelReference<Entity>> Related);
    private sealed record Document(IReadOnlyList<Entity> Entities);
}
