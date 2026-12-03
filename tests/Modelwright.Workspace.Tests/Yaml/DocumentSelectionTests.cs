using Modelwright.Yaml;
using Xunit;

namespace Modelwright.Workspace.Tests;

public sealed class DocumentSelectionTests
{
    private static readonly Type Item = typeof(YamlLoadingTests.Item);
    private static readonly Type Strict = typeof(YamlLoadingTests.StrictModel);

    private static ModelDocumentRegistration Register(Type type, string pattern, string schema = "schema.json", DocumentCardinality cardinality = default) =>
        new(type, pattern, schema, cardinality);

    // Selected documents are written "identity=RootType" or "identity=-" when none was chosen; diagnostics are "path: message fragment".
    private static readonly Case[] Cases =
    [
        new(
            "an identity matching two registrations needs a hint",
            [Register(Item, "*.yaml", "item.json"), Register(Strict, "model.yaml", "strict.json")],
            [new("model.yaml", "a", null)],
            ["model.yaml=-"],
            ["model.yaml: registration"]
        ),
        new(
            "a hint picks the registration among several",
            [Register(Item, "*.yaml", "item.json"), Register(Strict, "model.yaml", "strict.json")],
            [new("model.yaml", "a", Item)],
            ["model.yaml=Item"],
            []
        ),
        new(
            "a hint no registration matches reports no registration",
            [Register(Item, "*.yaml")],
            [new("model.yaml", "a", Strict)],
            ["model.yaml=-"],
            ["model.yaml: registration"]
        ),
        new(
            "an identity matching nothing is unselected",
            [Register(Item, "models/*.yaml")],
            [new("other.yaml", "a", null)],
            ["other.yaml=-"],
            ["other.yaml: registration"]
        ),
        new(
            "documents are ordered by ordinal identity whatever the input order",
            [Register(Item, "*.yaml")],
            [new("b.yaml", "a", null), new("B.yaml", "a", null), new("a.yaml", "a", null)],
            ["B.yaml=Item", "a.yaml=Item", "b.yaml=Item"],
            []
        ),
        new(
            "a repeated identity is unselected and keeps no text",
            [Register(Item, "*.yaml")],
            [new("a.yaml", "first", null), new("a.yaml", "second", null)],
            ["a.yaml=-"],
            ["a.yaml: more than once"]
        ),
        new(
            "a singleton with no documents needs exactly one",
            [Register(Item, "models/*.yaml", cardinality: DocumentCardinality.Singleton)],
            [],
            [],
            ["models/*.yaml: exactly one"]
        ),
        new(
            "a singleton with two documents needs exactly one",
            [Register(Item, "models/*.yaml", cardinality: DocumentCardinality.Singleton)],
            [new("models/b.yaml", "a", null), new("models/a.yaml", "a", null)],
            ["models/a.yaml=Item", "models/b.yaml=Item"],
            ["models/*.yaml: exactly one"]
        ),
        new(
            "a singleton counts a document whatever its text",
            [Register(Item, "models/*.yaml", cardinality: DocumentCardinality.Singleton)],
            [new("models/a.yaml", "name: [", null)],
            ["models/a.yaml=Item"],
            []
        ),
        new(
            "an unassignable identity excuses a missing singleton",
            [Register(Item, "*.yaml", "item.json", DocumentCardinality.Singleton), Register(Strict, "model.yaml", "strict.json")],
            [new("model.yaml", "a", null)],
            ["model.yaml=-"],
            ["model.yaml: registration"]
        ),
        new(
            "a repeated identity excuses a missing singleton",
            [Register(Item, "*.yaml", cardinality: DocumentCardinality.Singleton)],
            [new("a.yaml", "x", null), new("a.yaml", "y", null)],
            ["a.yaml=-"],
            ["a.yaml: more than once"]
        ),
        new(
            "a root type registered twice is a conflict",
            [Register(Item, "a/*.yaml", "a.json"), Register(Item, "b/*.yaml", "b.json")],
            [],
            [],
            [": multiple model registrations"]
        ),
        new(
            "different root types cannot share a schema destination, ignoring case",
            [Register(Item, "items/*.yaml", "Schema.json"), Register(Strict, "other/*.yaml", "schema.json")],
            [new("items/a.yaml", "a", null)],
            ["items/a.yaml=Item"],
            ["Schema.json: schema"]
        ),
    ];

    private sealed record Case(string Rule, ModelDocumentRegistration[] Registrations, DocumentInput[] Inputs, string[] Selected, string[] Diagnostics);

    [Fact]
    public void Selection_applies_the_registration_rules()
    {
        var failures = Cases.Select(Check).OfType<string>().ToArray();

        Assert.True(failures.Length == 0, $"{failures.Length} of {Cases.Length} rules failed:\n{string.Join("\n", failures)}");
    }

    /// <summary>Returns what is wrong with the selection for a case, or null when it behaves as expected.</summary>
    private static string? Check(Case testCase)
    {
        var (rule, registrations, inputs, selected, diagnostics) = testCase;
        var selection = DocumentSelection.Select(registrations, inputs, CancellationToken.None);
        List<string> problems = [];

        var documents = selection.Documents.Select(document => $"{document.Identity}={document.Registration?.RootType.Name ?? "-"}").ToArray();
        if (!selected.SequenceEqual(documents))
            problems.Add($"selected [{string.Join(", ", documents)}]");
        var actual = selection.Diagnostics.Select(diagnostic => $"{diagnostic.Path}: {diagnostic.Message}").ToArray();
        if (diagnostics.Length != actual.Length)
            problems.Add($"diagnostics [{string.Join(" | ", actual)}]");
        foreach (var expected in diagnostics)
        {
            var split = expected.IndexOf(": ", StringComparison.Ordinal);
            if (
                !actual.Any(message =>
                    message.StartsWith(expected[..(split + 2)], StringComparison.Ordinal)
                    && message.Contains(expected[(split + 2)..], StringComparison.OrdinalIgnoreCase)
                )
            )
                problems.Add($"missing '{expected}' in [{string.Join(" | ", actual)}]");
        }
        return problems.Count == 0 ? null : $"- {rule}: {string.Join("; ", problems)}";
    }

    [Fact]
    public void A_repeated_identity_is_selected_without_text_and_a_hintless_miss_keeps_its_text()
    {
        var selection = DocumentSelection.Select(
            [Register(Item, "*.yaml")],
            [new("a.yaml", "first", null), new("a.yaml", "second", null), new("b.txt", "kept", null)],
            CancellationToken.None
        );

        Assert.Equal([null, "kept"], selection.Documents.Select(document => document.Text));
    }

    [Fact]
    public void Cancellation_is_observed_between_identities()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => DocumentSelection.Select([Register(Item, "*.yaml")], [new("a.yaml", "a", null)], cancellation.Token));
    }
}
