using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using Modelwright.Core;
using Modelwright.Yaml;
using Xunit;

namespace Modelwright.Workspace.Tests;

public sealed class JsonSchemaExportTests
{
    private static JsonObject Schema<T>() =>
        JsonNode.Parse(ModelSchemaExporter.Export(typeof(T)))!.AsObject();

    private static bool LoaderAccepts(string text) =>
        new YamlWorkspaceBuilder()
            .RegisterModel<Library>("library.yaml", "schemas/library.json")
            .Build("library.yaml", text)
            .IsValid;

    private static bool SchemaAccepts(string text) =>
        MiniSchemaValidator.IsValid(Schema<Library>(), JsonNode.Parse(text));

    [Theory]
    [InlineData("""{"name": "L"}""")]
    [InlineData("""{"name": null}""")]
    [InlineData(
        """{"name": "L", "kind": "large", "count": 3, "optional": null, "tags": ["a"], "notes": ["a", null]}"""
    )]
    [InlineData("""{"name": "L", "kind": "extraLarge"}""")]
    [InlineData("""{"name": "L", "kind": "Large"}""")]
    [InlineData("""{"name": "L", "kind": "extralarge"}""")]
    [InlineData("""{"name": "L", "kind": " large "}""")]
    [InlineData("""{"name": "L", "details": {"a": "b"}}""")]
    [InlineData("""{"name": "L", "main": null}""")]
    [InlineData("""{"name": "L", "main": {"label": "front"}}""")]
    [InlineData(
        """{"name": "L", "main": {"label": "front", "books": [{"title": "T"}]}, "featured": "T", "picks": ["T", null]}"""
    )]
    [InlineData(
        """{"name": "L", "books": [{"title": "T", "related": null}, {"title": "U", "related": "T"}]}"""
    )]
    [InlineData("""{"name": "L", "flags": "read, write"}""")]
    [InlineData("""{"count": 3}""")]
    [InlineData("""{"name": "L", "extra": 1}""")]
    [InlineData("""{"name": "L", "kind": "huge"}""")]
    [InlineData("""{"name": "L", "kind": 1}""")]
    [InlineData("""{"name": "L", "count": null}""")]
    [InlineData("""{"name": "L", "count": "3"}""")]
    [InlineData("""{"name": "L", "count": 1.5}""")]
    [InlineData("""{"name": 5}""")]
    [InlineData("""{"name": "L", "tags": null}""")]
    [InlineData("""{"name": "L", "tags": [null]}""")]
    [InlineData("""{"name": "L", "tags": "a"}""")]
    [InlineData("""{"name": "L", "details": {"a": null}}""")]
    [InlineData("""{"name": "L", "main": {"label": null}}""")]
    [InlineData("""{"name": "L", "main": {"label": "front", "extra": 1}}""")]
    [InlineData("""{"name": "L", "books": [{"related": "T"}]}""")]
    [InlineData("""{"name": "L", "books": [null]}""")]
    [InlineData("""{"name": "L", "books": [{"title": "T", "extra": 1}]}""")]
    [InlineData("""{"name": "L", "books": [{"title": "T"}], "featured": 5}""")]
    [InlineData("""{"name": "L", "books": [{"title": "T"}], "featured": ""}""")]
    [InlineData("""{"name": "L", "books": [{"title": "T"}], "featured": {"title": "T"}}""")]
    [InlineData("""{"name": "L", "picks": [{"title": "T"}]}""")]
    [InlineData("""{"name": "L", "flags": 3}""")]
    public void Schema_and_loader_agree_on_structural_acceptance(string text) =>
        Assert.Equal(LoaderAccepts(text), SchemaAccepts(text));

    [Theory]
    [InlineData("""{"name": "L", "books": [{"title": "T"}], "featured": "T"}""", true)]
    [InlineData("""{"name": "L", "picks": [{"title": "T"}]}""", false)]
    [InlineData("""{"count": 3}""", false)]
    public void Parity_cases_exercise_both_outcomes(string text, bool accepted) =>
        Assert.Equal(accepted, SchemaAccepts(text));

    [Fact]
    public void Reference_wrappers_including_collections_export_as_strings_without_wrapper_internals()
    {
        var properties = Schema<Library>()["properties"]!;

        Assert.Equal(
            """{"type":["string","null"],"minLength":1,"pattern":"\\S"}""",
            properties["featured"]!.ToJsonString()
        );
        Assert.Equal(
            """{"type":"array","items":{"type":["string","null"],"minLength":1,"pattern":"\\S"}}""",
            properties["picks"]!.ToJsonString()
        );
        Assert.Equal(
            """{"type":"array","items":{"type":"string","minLength":1,"pattern":"\\S"}}""",
            Schema<Shelf>()["properties"]!["references"]!.ToJsonString()
        );
    }

    [Fact]
    public void Enums_are_camel_case_strings_and_unknown_members_are_rejected_at_every_level()
    {
        var schema = Schema<Library>();
        var properties = schema["properties"]!;

        Assert.Equal(
            """{"type":"string","enum":["small","large","extraLarge"]}""",
            properties["kind"]!.ToJsonString()
        );
        Assert.False(schema["additionalProperties"]!.GetValue<bool>());
        Assert.False(properties["main"]!["additionalProperties"]!.GetValue<bool>());
        Assert.False(
            properties["main"]!["properties"]!["books"]!["items"]![
                "additionalProperties"
            ]!.GetValue<bool>()
        );
        Assert.DoesNotContain("internalNote", schema.ToJsonString());
    }

    [Fact]
    public void Output_is_a_declared_draft_07_document_and_independent_of_model_files()
    {
        var builder = new YamlWorkspaceBuilder().RegisterModel<Library>(
            "library.yaml",
            "schemas/library.json"
        );
        var before = ModelSchemaExporter.Export(typeof(Library));
        var snapshot = builder.Build(
            "library.yaml",
            """{"name": "Live", "books": [{"title": "Changed"}]}"""
        );

        Assert.True(snapshot.IsValid);
        Assert.Equal(before, ModelSchemaExporter.Export(typeof(Library)));
        Assert.Equal(before, Assert.Single(ModelSchemaExporter.Export(builder)).Text);
        Assert.Equal(
            "http://json-schema.org/draft-07/schema#",
            Schema<Library>()["$schema"]!.GetValue<string>()
        );
        Assert.Equal("$schema", Schema<Library>().First().Key);
        Assert.EndsWith("}\n", before);
        Assert.DoesNotContain('\r', before);
    }

    [Fact]
    public void Property_and_required_order_follow_declaration_order()
    {
        var schema = Schema<Library>();

        Assert.Equal(
            [
                "name",
                "kind",
                "count",
                "optional",
                "tags",
                "notes",
                "details",
                "main",
                "books",
                "featured",
                "picks",
                "flags",
            ],
            schema["properties"]!.AsObject().Select(property => property.Key)
        );
        Assert.Equal(
            ["name"],
            schema["required"]!.AsArray().Select(name => name!.GetValue<string>())
        );
        Assert.Equal(
            ["title", "related"],
            Schema<Book>()["properties"]!.AsObject().Select(property => property.Key)
        );
    }

    [Fact]
    public void Descriptions_come_from_types_and_members()
    {
        var schema = Schema<Library>();

        Assert.Equal("A library.", schema["description"]!.GetValue<string>());
        Assert.Equal(
            "The library name.",
            schema["properties"]!["name"]!["description"]!.GetValue<string>()
        );
        Assert.Equal(
            "Books on the shelf.",
            schema["properties"]!["main"]!["properties"]!["books"]![
                "description"
            ]!.GetValue<string>()
        );
        Assert.Equal(
            "A related book.",
            (string?)Schema<Book>()["properties"]!["related"]!["description"]
        );
    }

    [Fact]
    public void Metadata_annotations_are_exported_as_tooling_keywords()
    {
        var properties = Schema<Annotated>()["properties"]!;

        Assert.Equal(
            """{"type":"integer","minimum":1,"maximum":9,"default":5}""",
            properties["level"]!.ToJsonString()
        );
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse(
                    """{"type":["string","null"],"minLength":2,"maxLength":8,"pattern":"^[a-z]+$"}"""
                ),
                properties["code"]
            )
        );
        Assert.Equal(
            """{"type":"string","minLength":3,"maxLength":4}""",
            properties["limited"]!.ToJsonString()
        );
        Assert.Equal(
            """{"type":"array","items":{"type":"string"},"minItems":1,"maxItems":3}""",
            properties["tags"]!.ToJsonString()
        );
        Assert.Equal(
            """{"type":"array","items":{"type":"string"},"minItems":2,"maxItems":2}""",
            properties["pair"]!.ToJsonString()
        );
        Assert.Equal(
            """{"type":"string","default":"draft"}""",
            properties["status"]!.ToJsonString()
        );
    }

    [Fact]
    public void Annotations_are_not_enforced_by_the_loader()
    {
        var builder = new YamlWorkspaceBuilder().RegisterModel<Annotated>(
            "annotated.yaml",
            "schemas/annotated.json"
        );

        Assert.True(
            builder
                .Build("annotated.yaml", """{"level": 50, "code": "UPPER", "tags": []}""")
                .IsValid
        );
        Assert.False(
            MiniSchemaValidator.IsValid(
                Schema<Annotated>(),
                JsonNode.Parse("""{"level": 50, "code": "UPPER", "tags": []}""")
            )
        );
    }

    [Fact]
    public void Schema_destinations_are_exposed_in_ordinal_order_with_their_root_types()
    {
        var builder = new YamlWorkspaceBuilder()
            .RegisterModel<Library>("library.yaml", "schemas/z-library.json")
            .RegisterModel<Annotated>("annotated.yaml", "schemas/a-annotated.json");

        var schemas = ModelSchemaExporter.Export(builder);

        Assert.Equal(
            ["schemas/a-annotated.json", "schemas/z-library.json"],
            schemas.Select(schema => schema.Path)
        );
        Assert.Equal(
            [typeof(Annotated), typeof(Library)],
            schemas.Select(schema => schema.RootType)
        );
        Assert.All(schemas, schema =>
            Assert.Equal(ModelSchemaExporter.Export(schema.RootType), schema.Text)
        );
    }

    [Fact]
    public void Different_root_types_cannot_share_a_schema_destination()
    {
        var builder = new YamlWorkspaceBuilder()
            .RegisterModel<Library>("library.yaml", "schemas/shared.json")
            .RegisterModel<Annotated>("annotated.yaml", "schemas/Shared.json");

        Assert.Throws<InvalidOperationException>(() => ModelSchemaExporter.Export(builder));
    }

    [Fact]
    public void Recursive_models_export_with_pointer_references()
    {
        var schema = Schema<Folder>();

        Assert.True(
            MiniSchemaValidator.IsValid(
                schema,
                JsonNode.Parse("""{"name": "a", "folders": [{"name": "b", "folders": []}]}""")
            )
        );
        Assert.False(
            MiniSchemaValidator.IsValid(
                schema,
                JsonNode.Parse("""{"name": "a", "folders": [{"folders": []}]}""")
            )
        );
    }

    [Theory]
    [InlineData("""{"folders": [{"name": "a", "folders": [null, {"name": "b"}]}]}""", true)]
    [InlineData("""{"folders": [null]}""", false)]
    [InlineData("""{"folders": [{"name": "a", "folders": [{}]}]}""", false)]
    public void Recursive_collection_items_resolve_through_URI_escaped_pointers_and_respect_nullability(
        string text,
        bool accepted
    )
    {
        var schema = Schema<FolderTree>();

        Assert.Equal(accepted, MiniSchemaValidator.IsValid(schema, JsonNode.Parse(text)));
        Assert.Equal(
            accepted,
            new YamlWorkspaceBuilder()
                .RegisterModel<FolderTree>("folders.yaml", "folders.schema.json")
                .Build("folders.yaml", text)
                .IsValid
        );
    }

    [Theory]
    [InlineData("""{"optional": [null]}""", true)]
    [InlineData("""{"optional": [{"name": "a", "folders": [null]}]}""", false)]
    [InlineData("""{"required": [null]}""", false)]
    public void A_shared_nullable_item_schema_does_not_allow_null_in_non_nullable_collections(
        string text,
        bool accepted
    )
    {
        Assert.Equal(
            accepted,
            MiniSchemaValidator.IsValid(Schema<NullableFirstTree>(), JsonNode.Parse(text))
        );
    }

    [Description("A library.")]
    public sealed class Library
    {
        [Description("The library name.")]
        public required string? Name { get; init; }
        public Size Kind { get; init; }
        public int Count { get; init; }
        public int? Optional { get; init; }
        public IReadOnlyList<string> Tags { get; init; } = [];
        public IReadOnlyList<string?> Notes { get; init; } = [];
        public IReadOnlyDictionary<string, string> Details { get; init; } =
            new Dictionary<string, string>();
        public Shelf? Main { get; init; }
        public IReadOnlyList<Book> Books { get; init; } = [];
        public ModelReference<Book>? Featured { get; init; }
        public IReadOnlyList<ModelReference<Book>?> Picks { get; init; } = [];
        public Access Flags { get; init; }

        [System.Text.Json.Serialization.JsonIgnore]
        public string InternalNote { get; init; } = "";
    }

    public sealed class Shelf
    {
        public required string Label { get; init; }

        [Description("Books on the shelf.")]
        public IReadOnlyList<Book> Books { get; init; } = [];
        public IReadOnlyList<ModelReference<Book>> References { get; init; } = [];
    }

    public sealed record Book(
        [property: ModelIdentifier] string Title,
        [property: Description("A related book.")] ModelReference<Book>? Related = null
    );

    public sealed class Annotated
    {
        [Range(1, 9)]
        [DefaultValue(5)]
        public int Level { get; init; }

        [MinLength(2), MaxLength(8), RegularExpression("^[a-z]+$")]
        public string? Code { get; init; }

        [StringLength(4, MinimumLength = 3)]
        public string Limited { get; init; } = "";

        [Length(1, 3)]
        public IReadOnlyList<string> Tags { get; init; } = [];

        [Length(2, 2)]
        public IReadOnlyList<string> Pair { get; init; } = [];

        [DefaultValue("draft")]
        public string Status { get; init; } = "draft";
    }

    public sealed class Folder
    {
        public required string Name { get; init; }
        public IReadOnlyList<Folder> Folders { get; init; } = [];
    }

    public sealed class FolderTree
    {
        [System.Text.Json.Serialization.JsonPropertyName("percent%25/~ #")]
        public List<RecursiveFolder> First { get; init; } = [];
        public List<RecursiveFolder> Folders { get; init; } = [];
    }

    public sealed class RecursiveFolder
    {
        public required string Name { get; init; }
        public List<RecursiveFolder?> Folders { get; init; } = [];
    }

    public sealed class NullableFirstTree
    {
        public IReadOnlyList<Folder?> Optional { get; init; } = [];
        public IReadOnlyList<Folder> Required { get; init; } = [];
    }

    public enum Size
    {
        Small,
        Large,
        ExtraLarge,
    }

    [Flags]
    public enum Access
    {
        None = 0,
        Read = 1,
        Write = 2,
    }
}
