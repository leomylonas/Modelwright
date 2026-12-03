using System.Text.Json.Nodes;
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

    [Theory]
    [InlineData("pair: {pick: large}", true)]
    [InlineData("pair: {pick: Large}", false)]
    [InlineData("pair: {pick: LARGE}", false)]
    [InlineData("optionalPair: {pick: Large}", true)]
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
