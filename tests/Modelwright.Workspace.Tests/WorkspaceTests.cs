using System.Text.Json.Serialization;
using Modelwright.Core;
using Xunit;

namespace Modelwright.Workspace.Tests;

public class WorkspaceTests
{
    [Fact]
    public void NavigatesProgrammaticModelsThroughAssignableTypes()
    {
        var snapshot = new WorkspaceBuilder()
            .AddProgrammaticModel(() =>
                new Tree("root", [new Tree("branch", [new Leaf("leaf")]), new Leaf("sibling")])
            )
            .Build();

        Assert.True(snapshot.IsValid);
        var root = Assert.Single(snapshot.GetRoots<Tree>());
        Assert.Same(root, Assert.Single(snapshot.GetRoots<Model>()));
        Assert.Equal(
            ["root", "branch", "leaf", "sibling"],
            snapshot.GetAll<Model>().Select(model => model.Name)
        );
        Assert.Collection(
            snapshot.GetChildren(root),
            child => Assert.Same(root.Items[0], child),
            child => Assert.Same(root.Items[1], child)
        );

        var branch = Assert.IsType<Tree>(root.Items[0]);
        var leaf = Assert.Single(branch.Items);
        Assert.Same(branch, snapshot.GetParent(leaf));
        Assert.Null(snapshot.GetParent(root));
        Assert.Same(root, snapshot.GetRoot(root));
        Assert.Same(root, snapshot.GetRoot(leaf));
        Assert.Collection(
            snapshot.GetAncestors(leaf),
            ancestor => Assert.Same(branch, ancestor),
            ancestor => Assert.Same(root, ancestor)
        );
        Assert.Same(branch, Assert.Single(snapshot.GetDescendants<Tree>(root)));
        Assert.Equal(
            ["leaf", "sibling"],
            snapshot.GetDescendants<Leaf>(root).Select(model => model.Name)
        );
    }

    [Fact]
    public void ARegisteredRootCannotAlsoBelongToAnotherRoot()
    {
        var nested = new Tree("nested", [new Leaf("leaf")]);
        var outer = new Tree("outer", [nested]);
        var snapshot = new WorkspaceBuilder()
            .AddProgrammaticModel(() => outer)
            .AddProgrammaticModel(() => nested)
            .Build();

        Assert.False(snapshot.IsValid);
        Assert.Equal(
            ("MOD004", DiagnosticSeverity.Error),
            Describe(Assert.Single(snapshot.Diagnostics))
        );
        Assert.Equal(["outer", "nested"], snapshot.GetRoots<Model>().Select(model => model.Name));
        Assert.Null(snapshot.GetParent(nested));
        Assert.Same(nested, snapshot.GetRoot(nested));
        Assert.Same(nested, snapshot.GetRoot(nested.Items[0]));
        Assert.Empty(snapshot.GetChildren(outer));
    }

    [Fact]
    public void EqualRecordValuesKeepDistinctContainmentIdentities()
    {
        var left = new Tree("left", [new Leaf("same")]);
        var right = new Tree("right", [new Leaf("same")]);
        var snapshot = new WorkspaceBuilder()
            .AddProgrammaticModel(() => left)
            .AddProgrammaticModel(() => right)
            .Build();

        Assert.True(snapshot.IsValid);
        Assert.Collection(
            snapshot.GetAll<Leaf>(),
            leaf => Assert.Same(left.Items[0], leaf),
            leaf => Assert.Same(right.Items[0], leaf)
        );
        Assert.Same(left, snapshot.GetParent(left.Items[0]));
        Assert.Same(right, snapshot.GetParent(right.Items[0]));
        Assert.Null(snapshot.GetParent(new Leaf("same")));
    }

    [Fact]
    public void ReferencesIgnoredMembersAndComputedPropertiesAreNotContainment()
    {
        var target = new ReferenceTarget("target");
        var link = new ModelReference<Model>("target");
        var source = new Linked("source", link, [link, new ModelReference<Model>("unresolved")]);

        var snapshot = new WorkspaceBuilder()
            .AddProgrammaticModel(() => source)
            .AddProgrammaticModel(() => target)
            .Build();

        Assert.True(snapshot.IsValid);
        Assert.Same(target, link.Value);
        Assert.Empty(snapshot.GetChildren(source));
        Assert.Collection(
            snapshot.Elements,
            element => Assert.Same(source, element),
            element => Assert.Same(target, element)
        );
    }

    [Fact]
    public void CyclesAndSharedChildrenInvalidateButLeaveFiniteNavigation()
    {
        var shared = new Leaf("shared");
        var left = new Tree("left", [shared]);
        var right = new Tree("right", [shared]);
        var cyclic = new Mutable("cyclic") { Child = new Mutable("nested") };
        ((Mutable)cyclic.Child).Child = cyclic;

        var snapshot = new WorkspaceBuilder()
            .AddProgrammaticModel(() => left)
            .AddProgrammaticModel(() => right)
            .AddProgrammaticModel(() => cyclic)
            .Build();

        Assert.False(snapshot.IsValid);
        Assert.Collection(
            snapshot.Diagnostics,
            cycle =>
            {
                Assert.Equal(("MOD004", DiagnosticSeverity.Error), Describe(cycle));
                Assert.Contains("cycle", cycle.Message);
            },
            multipleParents =>
            {
                Assert.Equal(("MOD004", DiagnosticSeverity.Error), Describe(multipleParents));
                Assert.Contains("already contained", multipleParents.Message);
            }
        );
        Assert.Same(left, snapshot.GetParent(shared));
        Assert.Empty(snapshot.GetChildren(right));
        Assert.Same(cyclic.Child, Assert.Single(snapshot.GetDescendants(cyclic)));
    }

    [Fact]
    public void RebuildingUsesFreshModelsAndDoesNotCarryDiagnosticsForward()
    {
        var cycle = true;
        var builder = new WorkspaceBuilder().AddProgrammaticModel(() =>
        {
            var root = new Mutable("root");
            root.Child = cycle ? root : new Leaf("leaf");
            return root;
        });

        var first = builder.Build();
        cycle = false;
        var second = builder.Build();
        var third = builder.Build();

        Assert.False(first.IsValid);
        Assert.True(second.IsValid);
        Assert.True(third.IsValid);
        Assert.Null(second.GetRoot(Assert.Single(first.GetRoots<Mutable>())));
        Assert.NotSame(Assert.Single(second.GetAll<Leaf>()), Assert.Single(third.GetAll<Leaf>()));
        Assert.Equal(["root", "leaf"], second.GetAll<Model>().Select(model => model.Name));
        Assert.Equal(["root", "leaf"], third.GetAll<Model>().Select(model => model.Name));
    }

    [Fact]
    public void DiagnosticOrderDoesNotDependOnReportingOrder()
    {
        var laterPath = new Diagnostic("MOD001", DiagnosticSeverity.Error, "At z", Path: "z.yaml");
        var firstLine = new Diagnostic(
            "MOD003",
            DiagnosticSeverity.Error,
            "At first line",
            new(new(0, 7), new(0, 9)),
            "Z.yaml"
        );
        var nextLine = new Diagnostic(
            "MOD001",
            DiagnosticSeverity.Error,
            "At next line",
            new(new(1, 0), new(1, 3)),
            "Z.yaml"
        );

        Assert.Equal(
            [firstLine, nextLine, laterPath],
            Diagnostic.Sorted([laterPath, nextLine, firstLine])
        );
        Assert.Equal(
            [firstLine, nextLine, laterPath],
            Diagnostic.Sorted([nextLine, firstLine, laterPath])
        );
    }

    private static (string Code, DiagnosticSeverity Severity) Describe(Diagnostic diagnostic) =>
        (diagnostic.Code, diagnostic.Severity);

    private abstract record Model(string Name);

    private sealed record Tree(string Name, IReadOnlyList<Model> Items) : Model(Name);

    private sealed record Leaf(string Name) : Model(Name);

    private sealed record ReferenceTarget([property: ModelIdentifier] string Identifier)
        : Model(Identifier);

    private sealed record Mutable(string Name) : Model(Name)
    {
        public Model? Child { get; set; }
    }

    private sealed record Linked(string Name, ModelReference<Model> Link, IList<object> OtherLinks)
        : Model(Name)
    {
        public Model Computed =>
            throw new InvalidOperationException("Computed property was visited.");

        [JsonIgnore]
        public Model Ignored
        {
            get => throw new InvalidOperationException("Ignored property was visited.");
            init { }
        }
    }
}
