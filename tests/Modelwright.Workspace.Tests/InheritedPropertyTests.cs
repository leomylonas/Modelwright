using System.Text.Json.Nodes;
using Modelwright.Core;
using Modelwright.Yaml;
using Xunit;

namespace Modelwright.Workspace.Tests;

public sealed class InheritedPropertyTests
{
    private const string Text = """
        name: a
        extra: x
        peer: a
        peers: [a]
        part:
          label: p
        """;

    private static YamlWorkspaceBuilder Loader() =>
        new YamlWorkspaceBuilder().RegisterModel<Derived>("d.yaml", "d.schema.json");

    [Fact]
    public void Base_declared_members_load_resolve_and_round_trip()
    {
        var snapshot = Loader().Build("d.yaml", Text);
        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        var root = Assert.Single(snapshot.GetRoots<Derived>());
        Assert.Equal("a", root.Name);
        Assert.Equal("x", root.Extra);
        Assert.Equal("p", root.Part!.Label);
        Assert.Same(root, root.Peer!.Value);
        Assert.Same(root, root.Peers[0].Value);

        var reloaded = Loader().Build("d.yaml", YamlModelSerializer.Serialize(root));
        Assert.True(reloaded.IsValid, string.Join("\n", reloaded.Diagnostics));
        Assert.Equal("p", Assert.Single(reloaded.GetRoots<Derived>()).Part!.Label);
    }

    [Fact]
    public void Schema_includes_base_declared_members()
    {
        var properties = JsonNode.Parse(ModelSchemaExporter.Export(typeof(Derived)))![
            "properties"
        ]!.AsObject();
        foreach (var name in new[] { "name", "extra", "peer", "peers", "part" })
            Assert.True(properties.ContainsKey(name), name);
    }

    public abstract class BaseModel
    {
        [ModelIdentifier]
        public string Name { get; set; } = "";
        public ModelReference<BaseModel>? Peer { get; set; }
        public List<ModelReference<BaseModel>> Peers { get; set; } = [];
        public Part? Part { get; set; }
    }

    public sealed class Derived : BaseModel
    {
        public string Extra { get; set; } = "";
    }

    public sealed class Part
    {
        public string Label { get; set; } = "";
    }
}
