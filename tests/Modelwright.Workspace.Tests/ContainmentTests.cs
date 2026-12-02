using Modelwright.Core;
using Modelwright.Yaml;
using Xunit;

namespace Modelwright.Workspace.Tests;

public sealed class ContainmentTests
{
    [Fact]
    public void ByDefaultModelPropertiesAreContainmentAndReferencesAndScalarsAreNot()
    {
        var members = MetamodelDescriptor
            .For(typeof(Owner))
            .Members.ToDictionary(member => member.Property.Name);

        Assert.True(members[nameof(Owner.Parts)].IsContainment);
        Assert.Null(members[nameof(Owner.Parts)].DeclaredContainment);
        Assert.False(members[nameof(Owner.Title)].IsContainment);
        Assert.False(members[nameof(Owner.Favourite)].IsContainment);
    }

    [Fact]
    public void ADomainRelationshipDeclaredAsNotContainmentDoesNotOwnItsTarget()
    {
        var part = new Part("shared");
        var first = new Owner("first", [part], null);
        var second = new Owner("second", [], null) { Associated = part };

        var snapshot = new WorkspaceBuilder()
            .AddProgrammaticModel(() => first)
            .AddProgrammaticModel(() => second)
            .Build();

        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        Assert.Equal([first, part, second], snapshot.Elements);
        Assert.Same(first, snapshot.GetParent(part));
        Assert.Empty(snapshot.GetChildren(second));
        var member = MetamodelDescriptor
            .For(typeof(Owner))
            .Members.Single(member => member.Property.Name == nameof(Owner.Associated));
        Assert.False(member.IsContainment);
        Assert.False(member.DeclaredContainment);
    }

    [Fact]
    public void WithoutTheDeclarationTheSameSharingIsAnAmbiguousParent()
    {
        var part = new Part("shared");
        var snapshot = new WorkspaceBuilder()
            .AddProgrammaticModel(() => new Owner("first", [part], null))
            .AddProgrammaticModel(() => new Owner("second", [part], null))
            .Build();

        Assert.Equal("MOD004", Assert.Single(snapshot.Diagnostics).Code);
    }

    [Fact]
    public void WorkspaceOverridesBeatAttributesInBothDirections()
    {
        var part = new Part("shared");
        var first = new Owner("first", [part], null);
        var second = new Owner("second", [part], null) { Associated = new Part("owned") };

        var snapshot = new WorkspaceBuilder()
            .SetContainment<Owner>(nameof(Owner.Parts), false)
            .SetContainment<Owner>(nameof(Owner.Associated), true)
            .AddProgrammaticModel(() => first)
            .AddProgrammaticModel(() => second)
            .Build();

        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        Assert.Equal([first, second, second.Associated], snapshot.Elements);
        Assert.Same(second, snapshot.GetParent(second.Associated!));
    }

    [Fact]
    public void OverridesApplyToDerivedTypes()
    {
        var part = new Part("shared");
        var first = new SpecialOwner("first", [part], null);
        var second = new SpecialOwner("second", [part], null);

        var snapshot = new WorkspaceBuilder()
            .SetContainment<Owner>(nameof(Owner.Parts), false)
            .AddProgrammaticModel(() => first)
            .AddProgrammaticModel(() => second)
            .Build();

        Assert.True(snapshot.IsValid);
        Assert.Equal([first, second], snapshot.Elements);
    }

    [Fact]
    public void ReferencesScalarsAndUnknownMembersCannotBeMarkedAsContainment()
    {
        var builder = new WorkspaceBuilder();

        Assert.Throws<ArgumentException>(() =>
            builder.SetContainment<Owner>(nameof(Owner.Favourite), true)
        );
        Assert.Throws<ArgumentException>(() =>
            builder.SetContainment<Owner>(nameof(Owner.Title), true)
        );
        Assert.Throws<ArgumentException>(() => builder.SetContainment<Owner>("Missing", true));
        Assert.Throws<InvalidOperationException>(() =>
            MetamodelDescriptor.For(typeof(InvalidDeclaration))
        );
    }

    [Fact]
    public void ContradictoryOverridesAreRejectedAndRepeatedOnesAreIdempotent()
    {
        var builder = new WorkspaceBuilder().SetContainment<Owner>(nameof(Owner.Parts), false);

        builder.SetContainment<Owner>(nameof(Owner.Parts), false);
        Assert.Throws<InvalidOperationException>(() =>
            builder.SetContainment<Owner>(nameof(Owner.Parts), true)
        );
    }

    [Fact]
    public void ContainmentDeclarationsDoNotChangeTheYamlContractOrSchema()
    {
        var builder = new YamlWorkspaceBuilder().RegisterModel<Owner>(
            "owner.yaml",
            "schemas/owner.json"
        );

        var snapshot = builder.Build(
            "owner.yaml",
            "title: Bag\nfavourite: null\nassociated:\n  name: Link\nparts:\n  - name: One\n"
        );

        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        var owner = Assert.Single(snapshot.GetRoots<Owner>());
        Assert.Equal("Link", owner.Associated!.Name);
        Assert.Equal(["One"], owner.Parts.Select(part => part.Name));
        Assert.Equal([owner, owner.Parts[0]], snapshot.Elements);
        var schema = ModelSchemaExporter.Export(typeof(Owner));
        Assert.Contains("\"associated\"", schema);
        Assert.Contains("\"parts\"", schema);
    }

    private class Owner(string title, IReadOnlyList<Part> parts, ModelReference<Part>? favourite)
    {
        public string Title { get; init; } = title;
        public IReadOnlyList<Part> Parts { get; init; } = parts;
        public ModelReference<Part>? Favourite { get; init; } = favourite;

        [ModelContainment(false)]
        public Part? Associated { get; init; }
    }

    private sealed class SpecialOwner(
        string title,
        IReadOnlyList<Part> parts,
        ModelReference<Part>? favourite
    ) : Owner(title, parts, favourite);

    private sealed record Part([property: ModelIdentifier] string Name);

    private sealed class InvalidDeclaration
    {
        [ModelContainment]
        public string Text { get; init; } = "";
    }
}
