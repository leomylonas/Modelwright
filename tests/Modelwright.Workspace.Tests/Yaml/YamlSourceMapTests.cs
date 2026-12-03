using Modelwright.Core;
using Modelwright.Yaml;
using Xunit;

namespace Modelwright.Workspace.Tests;

public sealed class YamlSourceMapTests
{
    private static SourceRange Range(int line, int start, int end) => new(new(line, start), new(line, end));

    [Fact]
    public void Root_range_covers_yaml_not_the_document_markers_or_trailing_comment()
    {
        var loader = new YamlWorkspaceBuilder().RegisterModel<Catalog>("*.yaml", "catalog.schema.json");
        loader.Workspace.AddProgrammaticModel(() => new Catalog("generated"));
        var snapshot = loader.Build("catalog.yaml", "---\r\nname: 'É😀' # not part of the model\r\n...");

        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        var roots = snapshot.GetRoots<Catalog>().ToArray();
        Assert.Equal(new SourceLocation("catalog.yaml", new(new(1, 0), new(1, 11)), "$"), snapshot.SourceMap.GetLocation(roots[0]));
        Assert.Null(snapshot.SourceMap.GetLocation(roots[1]));
    }

    [Fact]
    public void Properties_objects_items_and_references_have_utf16_ranges_in_crlf_documents()
    {
        const string text =
            "name: Lib\r\n"
            + "books:\r\n"
            + "- title: A\r\n"
            + "  sequel: 'É😀'\r\n"
            + "  related: [A, 'É😀']\r\n"
            + "- title: 'É😀'\r\n"
            + "featured:\r\n"
            + "  first: A\r\n";
        var snapshot = new YamlWorkspaceBuilder().RegisterModel<Library>("*.yaml", "library.schema.json").Build("lib.yaml", text);

        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        var library = snapshot.GetRoots<Library>().Single();
        var map = snapshot.SourceMap;
        var first = library.Books[0];
        var second = library.Books[1];

        Assert.Equal(new SourceLocation("lib.yaml", new(new(0, 0), new(7, 10)), "$"), map.GetLocation(library));
        Assert.Equal(new SourceLocation("lib.yaml", new(new(2, 2), new(4, 21)), "$.books[0]"), map.GetLocation(first));
        Assert.Equal(new SourceLocation("lib.yaml", Range(5, 2, 14), "$.books[1]"), map.GetLocation(second));
        Assert.Equal(new SourceLocation("lib.yaml", new(new(2, 0), new(5, 14)), "$.books"), map.GetMemberLocation(library, nameof(Library.Books))!.Value.Value);
        Assert.Equal(new SourceLocation("lib.yaml", Range(3, 2, 8), "$.books[0].sequel"), map.GetMemberLocation(first, nameof(Book.Sequel))!.Value.Key);
        Assert.Equal(new SourceLocation("lib.yaml", Range(5, 9, 14), "$.books[1].title"), map.GetMemberLocation(second, nameof(Book.Title))!.Value.Value);
        Assert.Equal(new SourceLocation("lib.yaml", Range(4, 12, 13), "$.books[0].related[0]"), map.GetItemLocation(first, nameof(Book.Related), 0));
        Assert.Equal(new SourceLocation("lib.yaml", Range(4, 15, 20), "$.books[0].related[1]"), map.GetItemLocation(first, nameof(Book.Related), 1));
        Assert.Equal(new SourceLocation("lib.yaml", Range(7, 9, 10), "$.featured.first"), map.GetItemLocation(library, nameof(Library.Featured), "first"));
        Assert.Null(map.GetItemLocation(first, nameof(Book.Related), 2));

        var occurrences = snapshot.Registry.References.ToDictionary(occurrence =>
            (occurrence.Member.Name, occurrence.Item.Index, occurrence.Item.Key as string)
        );
        Assert.Equal(Range(3, 10, 15), occurrences[(nameof(Book.Sequel), null, null)].Range);
        Assert.Equal(Range(4, 15, 20), occurrences[(nameof(Book.Related), 1, null)].Range);
        Assert.Equal(Range(7, 9, 10), occurrences[(nameof(Library.Featured), null, "first")].Range);
        Assert.Equal(map.GetItemLocation(first, nameof(Book.Related), 0), map.GetOccurrenceLocation(occurrences[(nameof(Book.Related), 0, null)]));
    }

    [Fact]
    public void Enum_dictionary_keys_use_the_loaded_key_for_reference_locations()
    {
        var snapshot = new YamlWorkspaceBuilder()
            .RegisterModel<FeaturedBooks>("*.yaml", "featured.schema.json")
            .Build("lib.yaml", "featured:\n  Main: Missing\n");

        var library = Assert.Single(snapshot.GetRoots<FeaturedBooks>());
        var diagnostic = Assert.Single(snapshot.Diagnostics, item => item.Code == "MOD001");
        Assert.Equal(Range(1, 8, 15), diagnostic.Range);
        Assert.Equal(
            new SourceLocation("lib.yaml", Range(1, 8, 15), "$.featured.Main"),
            snapshot.SourceMap.GetItemLocation(library, nameof(FeaturedBooks.Featured), BookSlot.Main)
        );
    }

    [Fact]
    public void Generic_only_dictionary_values_have_locations_by_key()
    {
        var snapshot = new YamlWorkspaceBuilder()
            .RegisterModel<DynamicEntries>("*.yaml", "dynamic.schema.json")
            .Build("dynamic.yaml", "entries:\n  second: 20\n  first: 10\n");

        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        var root = Assert.Single(snapshot.GetRoots<DynamicEntries>());
        Assert.Equal(
            new SourceLocation("dynamic.yaml", Range(2, 9, 11), "$.entries.first"),
            snapshot.SourceMap.GetItemLocation(root, nameof(DynamicEntries.Entries), "first")
        );
        Assert.Equal(
            new SourceLocation("dynamic.yaml", Range(1, 10, 12), "$.entries.second"),
            snapshot.SourceMap.GetItemLocation(root, nameof(DynamicEntries.Entries), "second")
        );
    }

    [Theory]
    [InlineData("standard")]
    [InlineData("concurrent")]
    [InlineData("immutable")]
    public void Stack_reference_diagnostics_use_the_scalar_occurrence_not_the_enumeration_position(string member)
    {
        var snapshot = new YamlWorkspaceBuilder()
            .RegisterModel<StackEntries>("*.yaml", "stack.schema.json")
            .Build("stack.yaml", $"{member}:\n  - First\n  - Second\n");

        Assert.Collection(
            snapshot.Diagnostics.OrderBy(diagnostic => diagnostic.Range?.Start.Line),
            diagnostic =>
            {
                Assert.Equal("MOD001", diagnostic.Code);
                Assert.Contains("First", diagnostic.Message);
                Assert.Equal(Range(1, 4, 9), diagnostic.Range);
            },
            diagnostic =>
            {
                Assert.Equal("MOD001", diagnostic.Code);
                Assert.Contains("Second", diagnostic.Message);
                Assert.Equal(Range(2, 4, 10), diagnostic.Range);
            }
        );
    }

    [Theory]
    [InlineData("immutable")]
    [InlineData("seeded")]
    public void Reference_set_diagnostics_use_the_scalar_occurrence_of_each_identifier(string member)
    {
        var snapshot = new YamlWorkspaceBuilder()
            .RegisterModel<ReferenceSets>("*.yaml", "sets.schema.json")
            .Build("sets.yaml", $"{member}:\n  - First\n  - Second\n");

        var ranges = snapshot
            .Diagnostics.Where(diagnostic => diagnostic.Code == "MOD001" && !diagnostic.Message.Contains("'Seed'"))
            .ToDictionary(diagnostic => diagnostic.Message.Contains("First") ? "First" : "Second", diagnostic => diagnostic.Range);
        Assert.Equal(Range(1, 4, 9), ranges["First"]);
        Assert.Equal(Range(2, 4, 10), ranges["Second"]);
    }

    [Fact]
    public void Set_items_keep_the_ranges_of_their_first_yaml_occurrences()
    {
        var snapshot = new YamlWorkspaceBuilder().RegisterModel<SetEntries>("*.yaml", "set.schema.json").Build("set.yaml", "entries: [a, a, b]\n");

        var root = Assert.Single(snapshot.GetRoots<SetEntries>());
        var locations = root
            .Entries.Select((item, index) => (item, location: snapshot.SourceMap.GetItemLocation(root, nameof(SetEntries.Entries), index)))
            .ToDictionary(entry => entry.item, entry => entry.location);

        Assert.Equal(new SourceLocation("set.yaml", Range(0, 10, 11), "$.entries[0]"), locations["a"]);
        Assert.Equal(new SourceLocation("set.yaml", Range(0, 16, 17), "$.entries[2]"), locations["b"]);
    }

    [Fact]
    public void Sorted_set_items_map_to_yaml_occurrences_in_model_traversal_order()
    {
        var snapshot = new YamlWorkspaceBuilder().RegisterModel<SortedSetEntries>("*.yaml", "set.schema.json").Build("set.yaml", "entries: [b, a]\n");

        var root = Assert.Single(snapshot.GetRoots<SortedSetEntries>());
        Assert.Equal(
            new SourceLocation("set.yaml", Range(0, 13, 14), "$.entries[1]"),
            snapshot.SourceMap.GetItemLocation(root, nameof(SortedSetEntries.Entries), 0)
        );
        Assert.Equal(
            new SourceLocation("set.yaml", Range(0, 10, 11), "$.entries[0]"),
            snapshot.SourceMap.GetItemLocation(root, nameof(SortedSetEntries.Entries), 1)
        );
    }

    [Fact]
    public void A_set_item_without_a_yaml_occurrence_has_no_source_range()
    {
        var snapshot = new YamlWorkspaceBuilder().RegisterModel<SeededSetEntries>("*.yaml", "set.schema.json").Build("set.yaml", "entries: [a]\n");

        var root = Assert.Single(snapshot.GetRoots<SeededSetEntries>());
        var locations = root
            .Entries.Select((item, index) => (item, location: snapshot.SourceMap.GetItemLocation(root, nameof(SeededSetEntries.Entries), index)))
            .ToDictionary(entry => entry.item, entry => entry.location);

        Assert.Null(locations["seed"]);
        Assert.Equal(new SourceLocation("set.yaml", Range(0, 10, 11), "$.entries[0]"), locations["a"]);
    }

    [Fact]
    public void Equal_valued_records_map_to_different_locations()
    {
        var snapshot = new YamlWorkspaceBuilder()
            .RegisterModel<Tagged>("*.yaml", "tagged.schema.json")
            .Build("tags.yaml", "tags:\n- label: same\n- label: same\n");

        var tags = snapshot.GetRoots<Tagged>().Single().Tags;
        Assert.Equal(tags[0], tags[1]);
        Assert.Equal(Range(1, 2, 13), snapshot.SourceMap.GetLocation(tags[0])!.Value.Range);
        Assert.Equal(Range(2, 2, 13), snapshot.SourceMap.GetLocation(tags[1])!.Value.Range);
    }

    [Fact]
    public void Reference_diagnostics_point_at_the_scalar_occurrence()
    {
        const string text = "primitives:\n- name: X\n- name: P\nenums:\n- name: X\nuses:\n- P\n- X\n- Nope\nstrict: P\n";
        var snapshot = new YamlWorkspaceBuilder().RegisterModel<Types>("*.yaml", "types.schema.json").Build("types.yaml", text);

        var ambiguous = Assert.Single(snapshot.Diagnostics, diagnostic => diagnostic.Code == "MOD005");
        Assert.Equal(Range(7, 2, 3), ambiguous.Range);
        Assert.Equal("types.yaml", ambiguous.Path);
        var unresolved = Assert.Single(snapshot.Diagnostics, diagnostic => diagnostic.Code == "MOD001");
        Assert.Equal(Range(8, 2, 6), unresolved.Range);
        Assert.Equal("types.yaml", unresolved.Path);
        var wrongType = Assert.Single(snapshot.Diagnostics, diagnostic => diagnostic.Code == "MOD003");
        Assert.Equal(Range(9, 8, 9), wrongType.Range);
        Assert.Equal("types.yaml", wrongType.Path);
    }

    [Fact]
    public void Duplicate_identifier_diagnostic_points_at_the_identifier_value()
    {
        var snapshot = new YamlWorkspaceBuilder()
            .RegisterModel<Types>("*.yaml", "types.schema.json")
            .Build("types.yaml", "primitives:\n- name: X\n- name: X\nenums: []\nuses: []\nstrict: X\n");

        var duplicate = Assert.Single(snapshot.Diagnostics, diagnostic => diagnostic.Code == "MOD002");
        Assert.Equal(Range(2, 8, 9), duplicate.Range);
        Assert.Equal("types.yaml", duplicate.Path);
    }

    public sealed record Catalog(string Name);

    public sealed record Library(string Name, IReadOnlyList<Book> Books, IReadOnlyDictionary<string, ModelReference<Book>> Featured);

    public enum BookSlot
    {
        Main,
    }

    public sealed record FeaturedBooks(IReadOnlyDictionary<BookSlot, ModelReference<Book>> Featured);

    public sealed record DynamicEntries(System.Dynamic.ExpandoObject Entries);

    public sealed record SetEntries(HashSet<string> Entries);

    public sealed record SortedSetEntries(SortedSet<string> Entries);

    public sealed record SeededSetEntries(SeededSet Entries);

    public sealed class SeededSet : HashSet<string>
    {
        public SeededSet() => Add("seed");
    }

    public sealed record StackEntries(
        Stack<ModelReference<Book>>? Standard = null,
        System.Collections.Concurrent.ConcurrentStack<ModelReference<Book>>? Concurrent = null,
        System.Collections.Immutable.ImmutableStack<ModelReference<Book>>? Immutable = null
    );

    public sealed record ReferenceSets(
        System.Collections.Immutable.ImmutableHashSet<ModelReference<Book>>? Immutable = null,
        SeededReferenceSet? Seeded = null
    );

    public sealed class SeededReferenceSet : HashSet<ModelReference<Book>>
    {
        public SeededReferenceSet() => Add(new("Seed"));
    }

    public sealed record Book(
        [property: ModelIdentifier] string Title,
        ModelReference<Book>? Sequel = null,
        IReadOnlyList<ModelReference<Book>>? Related = null
    );

    public sealed record Tag(string Label);

    public sealed record Tagged(IReadOnlyList<Tag> Tags);

    public abstract record DataType;

    public sealed record Primitive : DataType
    {
        [ModelIdentifier]
        public string Name { get; init; } = "";
    }

    public sealed record Enumeration : DataType
    {
        [ModelIdentifier]
        public string Name { get; init; } = "";
    }

    public sealed record Types(
        IReadOnlyList<Primitive> Primitives,
        IReadOnlyList<Enumeration> Enums,
        IReadOnlyList<ModelReference<DataType>> Uses,
        ModelReference<Enumeration> Strict
    );
}
