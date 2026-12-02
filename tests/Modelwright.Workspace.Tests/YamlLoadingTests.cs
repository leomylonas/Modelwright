using Modelwright.Core;
using Modelwright.Yaml;
using Xunit;

namespace Modelwright.Workspace.Tests;

public sealed class YamlLoadingTests
{
    [Fact]
    public void Text_loads_typed_nested_records_and_resolves_scalar_links()
    {
        var loader = new YamlWorkspaceBuilder().RegisterModel<Catalog>(
            "models/*.yaml",
            "schemas/catalog.json"
        );
        var snapshot = loader.Build(
            "models/catalog.yaml",
            """
            name: Demo
            items:
              - name: First
                related: Second
              - name: Second
            """
        );

        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        var root = Assert.Single(snapshot.GetRoots<Catalog>());
        Assert.Equal("Demo", root.Name);
        Assert.Equal("models/catalog.yaml", Assert.Single(snapshot.Documents).Identity);
        Assert.Equal(["First", "Second"], snapshot.GetAll<Item>().Select(item => item.Name));
        Assert.Same(root.Items[1], root.Items[0].Related!.Value);
        Assert.Same(root, snapshot.GetParent(root.Items[1]));
    }

    [Fact]
    public void Provider_text_matches_saved_text_and_documents_are_ordinally_ordered()
    {
        using var directory = new TemporaryDirectory();
        directory.Write("models/z.yaml", "name: Z\nrelated: A");
        directory.Write("models/folder/A.yaml", "name: Saved");
        directory.Write("models/folder/not-a-model.txt", "ignored");
        ModelDocument[] documents =
        [
            new("models/z.yaml", "name: Z\nrelated: A"),
            new("models/folder/A.yaml", "name: A"),
        ];
        var loader = new YamlWorkspaceBuilder().RegisterModel<Item>(
            "models/**/*.yaml",
            "schema.json"
        );

        var overlay = loader.Build(new Documents(documents));
        Assert.Equal("A", overlay.GetRoots<Item>().First().Name);
        var reversed = loader.Build(new Documents(documents.Reverse()));
        directory.Write("models/folder/A.yaml", "name: A");
        var saved = loader.BuildFromDirectory(directory.Root);

        foreach (var snapshot in new[] { overlay, reversed, saved })
        {
            Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
            Assert.Equal(
                ["models/folder/A.yaml", "models/z.yaml"],
                snapshot.Documents.Select(document => document.Identity)
            );
            var roots = snapshot.GetRoots<Item>().ToArray();
            Assert.Equal(["A", "Z"], roots.Select(item => item.Name));
            Assert.Same(roots[0], roots[1].Related!.Value);
        }
    }

    [Fact]
    public void A_broken_document_does_not_prevent_loading_or_emit_secondary_reference_errors()
    {
        var loader = new YamlWorkspaceBuilder().RegisterModel<Item>("*.yaml", "schema.json");
        var snapshot = loader.Build(
            new Documents([
                new("bad.yaml", "name: Missing\nunexpected: bad"),
                new("good.yaml", "name: Loaded\nrelated: Missing"),
                new("resolved.yaml", "name: Existing\nrelated: Loaded"),
            ])
        );

        Assert.False(snapshot.IsValid);
        Assert.Equal("bad.yaml", Assert.Single(snapshot.Diagnostics).Path);
        var loaded = snapshot.GetRoots<Item>().ToArray();
        Assert.Equal(["Loaded", "Existing"], loaded.Select(item => item.Name));
        Assert.False(loaded[0].Related!.IsResolved);
        Assert.Same(loaded[0], loaded[1].Related!.Value);
    }

    [Fact]
    public void Multiple_matching_registrations_require_an_explicit_root_type()
    {
        var loader = new YamlWorkspaceBuilder()
            .RegisterModel<Item>("*.yaml", "item.schema.json")
            .RegisterModel<StrictModel>("model.yaml", "strict.schema.json");
        var ambiguous = loader.Build("model.yaml", "name: Example");
        Assert.False(ambiguous.IsValid);
        Assert.Contains(
            "registration",
            Assert.Single(ambiguous.Diagnostics).Message,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Empty(ambiguous.Roots);

        var selected = loader.Build(
            new Documents([new("model.yaml", "name: Example", typeof(Item))])
        );
        Assert.True(selected.IsValid, string.Join("\n", selected.Diagnostics));
        Assert.Equal("Example", Assert.Single(selected.GetRoots<Item>()).Name);
    }

    [Fact]
    public void Singleton_cardinality_is_counted_from_document_identities_not_parse_success()
    {
        var loader = new YamlWorkspaceBuilder().RegisterModel<Item>(
            "models/*.yaml",
            "item.schema.json",
            DocumentCardinality.Singleton
        );
        var missing = loader.Build(new Documents([]));
        Assert.Contains("exactly one", Assert.Single(missing.Diagnostics).Message);

        var multiple = loader.Build(
            new Documents([new("models/b.yaml", "name: B"), new("models/a.yaml", "name: A")])
        );
        Assert.Contains("exactly one", Assert.Single(multiple.Diagnostics).Message);
        Assert.Equal(["A", "B"], multiple.GetRoots<Item>().Select(item => item.Name));

        var malformed = loader.Build("models/a.yaml", "name: [");
        Assert.Equal("models/a.yaml", Assert.Single(malformed.Diagnostics).Path);
    }

    [Fact]
    public void Conflicting_schemas_and_duplicate_provider_identities_are_reported()
    {
        var loader = new YamlWorkspaceBuilder()
            .RegisterModel<Item>("items/*.yaml", "schema.json")
            .RegisterModel<StrictModel>("other/*.yaml", "schema.json");
        var snapshot = loader.Build(
            new Documents([
                new("items/a.yaml", "name: A"),
                new("items/a.yaml", "name: Different"),
                new("other/b.yaml", "name: B"),
            ])
        );

        Assert.False(snapshot.IsValid);
        Assert.Equal(
            ["items/a.yaml", "schema.json"],
            snapshot.Diagnostics.Select(diagnostic => diagnostic.Path)
        );
        Assert.Empty(snapshot.GetRoots<Item>());
        Assert.Equal("B", Assert.Single(snapshot.GetRoots<StrictModel>()).Name);
    }

    [Fact]
    public void Cancellation_stops_document_loading_before_later_documents_are_read()
    {
        using var cancellation = new CancellationTokenSource();
        var loader = new YamlWorkspaceBuilder().RegisterModel<Catalog>(
            "models/*.yaml",
            "schemas/catalog.json"
        );
        IEnumerable<ModelDocument> Enumerate()
        {
            yield return new("models/a.yaml", "name: A");
            cancellation.Cancel();
            yield return new("models/b.yaml", "name: B");
        }

        var exception = Assert.ThrowsAny<OperationCanceledException>(() =>
            loader.Build(new Documents(Enumerate()), cancellation.Token)
        );
        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    [Fact]
    public void Cancellation_reaches_programmatic_factories_and_directory_discovery()
    {
        using var cancellation = new CancellationTokenSource();
        var loader = new YamlWorkspaceBuilder().RegisterModel<Catalog>(
            "models/*.yaml",
            "schemas/catalog.json"
        );
        loader
            .Workspace.AddProgrammaticModel(() =>
            {
                cancellation.Cancel();
                return new Catalog("Built-in", []);
            })
            .AddProgrammaticModel<Catalog>(() =>
                throw new InvalidOperationException("A canceled build ran another factory")
            );

        Assert.Throws<OperationCanceledException>(() =>
            loader.Build("models/a.yaml", "name: A", cancellation.Token)
        );

        using var directory = new TemporaryDirectory();
        directory.Write("models/a.yaml", "name: A");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            new YamlWorkspaceBuilder()
                .RegisterModel<Catalog>("models/*.yaml", "schemas/catalog.json")
                .BuildFromDirectory(directory.Root, canceled.Token)
        );
    }

    [Fact]
    public void Containment_conflicts_are_located_in_the_document_that_caused_them()
    {
        var loader = new YamlWorkspaceBuilder().RegisterModel<SharedLeafPair>(
            "models/*.yaml",
            "schemas/pair.json"
        );

        var snapshot = loader.Build("models/pair.yaml", "left:\n  leaf:\n    name: Leaf\n");

        var diagnostic = Assert.Single(snapshot.Diagnostics);
        Assert.Equal("MOD004", diagnostic.Code);
        Assert.Equal("models/pair.yaml", diagnostic.Path);
        Assert.Equal(2, diagnostic.Range?.Start.Line);
        Assert.NotNull(diagnostic.Identifier);
    }

    public sealed class SharedLeafPair
    {
        [System.Text.Json.Serialization.JsonConstructor]
        public SharedLeafPair(Branch left) => (Left, Right) = (left, new Branch(left.Leaf));

        public Branch Left { get; init; }
        public Branch? Right { get; init; }
    }

    public sealed record Branch(Leaf Leaf);

    public sealed record Leaf(string Name);

    private sealed class Documents(IEnumerable<ModelDocument> documents) : IModelDocumentProvider
    {
        public IEnumerable<ModelDocument> GetDocuments() => documents;
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory().FullName;

        public void Write(string path, string text)
        {
            var destination = Path.Combine(Root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(destination, text);
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    [Theory]
    [InlineData("extra: 0")]
    [InlineData("name: Again")]
    [InlineData("choice: 1")]
    [InlineData("choice: '1'")]
    [InlineData("choice: Missing")]
    [InlineData("choice: Small, Large")]
    [InlineData("count: '3'")]
    [InlineData("detail: null")]
    [InlineData("labels: [null]")]
    [InlineData("details: {first: null}")]
    [InlineData("copy: *loop")]
    [InlineData("copy: &loop [*loop]")]
    [InlineData("copy: !!str word")]
    [InlineData("<<: {count: 3}")]
    [InlineData("? [long, key]\n: value")]
    [InlineData("---\nname: Second document")]
    public void Invalid_yaml_is_rejected_at_the_source_path(string invalidMember)
    {
        var loader = new YamlWorkspaceBuilder().RegisterModel<StrictModel>(
            "model.yaml",
            "schema.json"
        );
        var snapshot = loader.Build("model.yaml", $"name: Example\n{invalidMember}");

        Assert.False(snapshot.IsValid);
        var error = Assert.Single(snapshot.Diagnostics);
        Assert.Equal("model.yaml", error.Path);
        Assert.NotNull(error.Range);
        Assert.Empty(snapshot.GetRoots<StrictModel>());
        Assert.Null(Assert.Single(snapshot.Documents).Root);
    }

    [Theory]
    [InlineData("%YAML 1.2")]
    [InlineData("%TAG !custom! tag:example.org,2026:")]
    public void Directives_are_not_part_of_the_model_format(string directive)
    {
        var loader = new YamlWorkspaceBuilder().RegisterModel<Item>("model.yaml", "schema.json");
        var snapshot = loader.Build("model.yaml", $"{directive}\n---\nname: Example");

        Assert.False(snapshot.IsValid);
        Assert.Contains(
            "directives",
            Assert.Single(snapshot.Diagnostics).Message,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public void Type_diagnostic_points_to_the_yaml_value_after_unicode_and_crlf()
    {
        var loader = new YamlWorkspaceBuilder().RegisterModel<StrictModel>(
            "model.yaml",
            "schema.json"
        );
        var snapshot = loader.Build("model.yaml", "---\r\n{name: '😃', count: 'x'}");

        var error = Assert.Single(snapshot.Diagnostics);
        Assert.Equal(new SourceRange(new(1, 20), new(1, 23)), error.Range);
        Assert.Equal("$.count", error.Identifier);
    }

    [Fact]
    public void Omission_and_explicit_null_follow_the_required_and_nullable_contract()
    {
        var loader = new YamlWorkspaceBuilder().RegisterModel<StrictModel>(
            "model.yaml",
            "schema.json"
        );
        Assert.False(loader.Build("model.yaml", "detail: Example").IsValid);
        var loaded = loader.Build(
            "model.yaml",
            "name: null\nchoice: small\nlabels: []\nnullableLabels: [null]"
        );

        Assert.True(loaded.IsValid, string.Join("\n", loaded.Diagnostics));
        var root = Assert.Single(loaded.GetRoots<StrictModel>());
        Assert.Null(root.Name);
        Assert.Equal(Choice.Small, root.Choice);
        Assert.Null(Assert.Single(root.NullableLabels));
    }

    public sealed class StrictModel
    {
        public required string? Name { get; init; }
        public string Detail { get; init; } = "Default";
        public Choice Choice { get; init; }
        public int Count { get; init; }
        public IReadOnlyList<string> Labels { get; init; } = [];
        public IReadOnlyList<string?> NullableLabels { get; init; } = [];
        public IReadOnlyDictionary<string, string> Details { get; init; } =
            new Dictionary<string, string>();
    }

    public enum Choice
    {
        Small,
        Large,
    }

    public sealed record Catalog(string Name, IReadOnlyList<Item> Items);

    public sealed record Item(
        [property: ModelIdentifier] string Name,
        ModelReference<Item>? Related = null
    );
}
