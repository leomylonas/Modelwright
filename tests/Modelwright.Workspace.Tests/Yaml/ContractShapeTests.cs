using System.Text.Json.Nodes;
using Modelwright.Core;
using Modelwright.Yaml;
using Xunit;

namespace Modelwright.Workspace.Tests;

public sealed class ContractShapeTests
{
    private static YamlWorkspaceBuilder Loader() => new YamlWorkspaceBuilder().RegisterModel<Holder>("holder.yaml", "holder.schema.json");

    [Fact]
    public void Inherited_collection_members_keep_their_item_nullability_in_the_schema()
    {
        var properties = JsonNode.Parse(ModelSchemaExporter.Export(typeof(Concrete)))!["properties"]!.AsObject();

        var tags = properties["tags"]!["items"]!["type"]!.AsArray().Select(type => type!.GetValue<string>());
        Assert.Contains("null", tags);
        var notes = properties["notes"]!["additionalProperties"]!["type"]!.AsArray().Select(type => type!.GetValue<string>());
        Assert.Contains("null", notes);
        Assert.Equal("string", properties["strictTags"]!["items"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Null_on_an_inherited_generic_member_uses_the_json_contract()
    {
        var snapshot = new YamlWorkspaceBuilder().RegisterModel<NullableValue>("value.yaml", "value.schema.json").Build("value.yaml", "value: null");

        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        Assert.Null(Assert.Single(snapshot.GetRoots<NullableValue>()).Value);
    }

    [Fact]
    public void Null_on_an_inherited_generic_member_with_a_nonnullable_argument_uses_the_json_contract()
    {
        var snapshot = new YamlWorkspaceBuilder().RegisterModel<NonnullableValue>("value.yaml", "value.schema.json").Build("value.yaml", "value: null");

        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        Assert.Null(Assert.Single(snapshot.GetRoots<NonnullableValue>()).Value);
    }

    [Fact]
    public void Schema_for_a_nongeneric_reference_list_describes_string_items()
    {
        var list = JsonNode.Parse(ModelSchemaExporter.Export(typeof(ReferenceHolder)))!["properties"]!["references"]!.AsObject();

        Assert.Equal("array", list["type"]!.GetValue<string>());
        Assert.Equal("string", list["items"]!["type"]!.GetValue<string>());
        Assert.Equal(1, list["items"]!["minLength"]!.GetValue<int>());
    }

    [Fact]
    public void Object_registration_exports_an_unconstrained_draft_07_schema()
    {
        var builder = new YamlWorkspaceBuilder().RegisterModel<object>("object.yaml", "object.schema.json");
        var schema = Assert.Single(ModelSchemaExporter.Export(builder));

        Assert.Equal("object.schema.json", schema.Path);
        var dialect = Assert.Single(JsonNode.Parse(schema.Text)!.AsObject());
        Assert.Equal("$schema", dialect.Key);
        Assert.Equal("http://json-schema.org/draft-07/schema#", dialect.Value!.GetValue<string>());
    }

    [Fact]
    public void Roots_that_a_mapping_cannot_populate_are_rejected_before_loading_or_exporting()
    {
        Assert.Throws<ArgumentException>(() => new YamlWorkspaceBuilder().RegisterModel<string>("a.yaml", "a.schema.json"));
        Assert.Throws<ArgumentException>(() => new YamlWorkspaceBuilder().RegisterModel<List<Holder>>("a.yaml", "a.schema.json"));
        Assert.Throws<ArgumentException>(() => ModelSchemaExporter.Export(typeof(string)));
        Assert.Throws<ArgumentException>(() => ModelSchemaExporter.Export(typeof(List<Holder>)));
        new YamlWorkspaceBuilder().RegisterModel<Dictionary<string, Holder>>("a.yaml", "a.schema.json");
    }

    [Theory]
    [InlineData("text", 4)]
    [InlineData("[text]", 6)]
    [InlineData("null", 4)]
    public void Documents_require_a_root_mapping(string text, int end)
    {
        var snapshot = new YamlWorkspaceBuilder().RegisterModel<Holder>("text.yaml", "text.schema.json").Build("text.yaml", text);

        Assert.Empty(snapshot.GetRoots<Holder>());
        var diagnostic = Assert.Single(snapshot.Diagnostics);
        Assert.Equal("YAML002", diagnostic.Code);
        Assert.Contains("root must be a mapping", diagnostic.Message);
        Assert.Equal(new SourceRange(new(0, 0), new(0, end)), diagnostic.Range);
    }

    [Theory]
    [InlineData("pair: {pick: large}", true)]
    [InlineData("pair: {pick: Large}", false)]
    [InlineData("pair: {pick: LARGE}", false)]
    [InlineData("optionalPair: {pick: large}", true)]
    [InlineData("optionalPair: {pick: Large}", false)]
    [InlineData("optionalPair: {inner: {pick: Large}}", false)]
    [InlineData("optionalPair: null", true)]
    [InlineData("pair: {label: null}", false)]
    [InlineData("pair: {nullableLabel: null}", true)]
    [InlineData("pair: {inner: {pick: Large}}", false)]
    [InlineData("pairs: [{pick: Large}]", false)]
    public void Members_of_structs_are_checked_like_members_of_classes(string text, bool valid)
    {
        var snapshot = Loader().Build("holder.yaml", text);

        Assert.Equal(valid, snapshot.IsValid);
    }

    [Fact]
    public void Non_generic_dictionary_members_load_and_keep_item_locations()
    {
        var snapshot = new YamlWorkspaceBuilder().RegisterModel<LooseHolder>("loose.yaml", "loose.schema.json").Build("loose.yaml", "data:\n  a: 1\n");

        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        var holder = Assert.Single(snapshot.GetRoots<LooseHolder>());
        Assert.NotNull(snapshot.SourceMap.GetItemLocation(holder, nameof(LooseHolder.Data), "a"));
    }

    public abstract class Base
    {
        protected Base(IReadOnlyList<string?> tags, IReadOnlyDictionary<string, string?> notes, IReadOnlyList<string> strictTags)
        {
            Tags = tags;
            Notes = notes;
            StrictTags = strictTags;
        }

        public IReadOnlyList<string?> Tags { get; }
        public IReadOnlyDictionary<string, string?> Notes { get; }
        public IReadOnlyList<string> StrictTags { get; }
    }

    public sealed class Concrete(IReadOnlyList<string?> tags, IReadOnlyDictionary<string, string?> notes, IReadOnlyList<string> strictTags)
        : Base(tags, notes, strictTags);

    public abstract class GenericBase<T>
    {
        public T Value { get; set; } = default!;
    }

    public sealed class NullableValue : GenericBase<string?>;

    public sealed class NonnullableValue : GenericBase<string>;

    public sealed class ReferenceHolder
    {
        public ReferenceList References { get; set; } = [];
    }

    public sealed class ReferenceList : List<ModelReference<ReferenceHolder>>;

    public enum Level
    {
        Small,
        Large,
    }

    public struct Pair
    {
        public Level Pick { get; set; }
        public string Label { get; set; }
        public string? NullableLabel { get; set; }
        public Inner Inner { get; set; }
    }

    public struct Inner
    {
        public Level Pick { get; set; }
    }

    public sealed class LooseHolder
    {
        public System.Collections.Hashtable Data { get; set; } = [];
    }

    public sealed class Holder
    {
        public Pair Pair { get; set; }
        public Pair? OptionalPair { get; set; }
        public List<Pair> Pairs { get; set; } = [];
    }
}
