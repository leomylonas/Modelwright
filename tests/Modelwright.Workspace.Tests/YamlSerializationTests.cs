using Modelwright.Core;
using Modelwright.Yaml;
using Xunit;

namespace Modelwright.Workspace.Tests;

public sealed class YamlSerializationTests
{
    [Fact]
    public void A_loaded_model_round_trips_with_scalar_reference_identifiers()
    {
        const string input = """
            displayName: 'null'
            shipmentMode: nextDay
            priority: -0.125
            enabled: true
            recipient: '123'
            alternatives: ['null', '123']
            notes:
              'true': '001'
              '<<': "first\r\nsecond\t😀"
              '': ''
              '2': '~'
            optionalNote: null
            empty: []
            """;
        var loader = new YamlWorkspaceBuilder()
            .RegisterModel<Shipment>("shipment.yaml", "shipment.schema.json")
            .RegisterModel<Party>("parties/*.yaml", "party.schema.json");
        var original = ReadShipment(loader, input);
        Assert.Equal("private recipient details", original.Recipient.Value.Description);
        Assert.Equal("private alternate details", original.Alternatives[0].Value.Description);

        var yaml = YamlModelSerializer.Serialize(original);

        Assert.Contains("displayName", yaml, StringComparison.Ordinal);
        Assert.Contains("nextDay", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("private", yaml, StringComparison.Ordinal);
        var reloaded = ReadShipment(loader, yaml);
        Assert.Equal("null", reloaded.DisplayName);
        Assert.Equal(ShipmentMode.NextDay, reloaded.ShipmentMode);
        Assert.Equal(-0.125m, reloaded.Priority);
        Assert.True(reloaded.Enabled);
        Assert.Equal("123", reloaded.Recipient.Identifier);
        Assert.Equal(
            ["null", "123"],
            reloaded.Alternatives.Select(reference => reference.Identifier)
        );
        Assert.Same(reloaded.Recipient.Value, reloaded.Alternatives[1].Value);
        Assert.NotSame(original.Recipient.Value, reloaded.Recipient.Value);
        Assert.Equal(original.Notes.ToArray(), reloaded.Notes.ToArray());
        Assert.Null(reloaded.OptionalNote);
        Assert.Empty(reloaded.Empty);
    }

    private static Shipment ReadShipment(YamlWorkspaceBuilder loader, string text)
    {
        var snapshot = loader.Build(
            new Documents([
                new("shipment.yaml", text),
                new(
                    "parties/recipient.yaml",
                    "name: '123'\ndescription: private recipient details"
                ),
                new(
                    "parties/alternate.yaml",
                    "name: 'null'\ndescription: private alternate details"
                ),
            ])
        );
        Assert.True(snapshot.IsValid, string.Join("\n", snapshot.Diagnostics));
        return Assert.Single(snapshot.GetRoots<Shipment>());
    }

    private sealed class Documents(IEnumerable<ModelDocument> documents) : IModelDocumentProvider
    {
        public IEnumerable<ModelDocument> GetDocuments() => documents;
    }

    public enum ShipmentMode
    {
        Standard,
        NextDay,
    }

    public sealed record Party([property: ModelIdentifier] string Name, string Description);

    public sealed record Shipment(
        string DisplayName,
        ShipmentMode ShipmentMode,
        decimal Priority,
        bool Enabled,
        ModelReference<Party> Recipient,
        IReadOnlyList<ModelReference<Party>> Alternatives,
        IReadOnlyDictionary<string, string> Notes,
        string? OptionalNote,
        IReadOnlyList<string> Empty
    );
}
