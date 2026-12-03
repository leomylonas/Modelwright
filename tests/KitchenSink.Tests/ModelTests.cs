using KitchenSink.Generator;
using KitchenSink.Generator.Metamodel;
using Modelwright.Core;
using Xunit;

namespace KitchenSink.Tests;

public sealed class ModelTests
{
    private static WorkspaceSnapshot Load(ExampleCopy copy) =>
        KitchenSinkGenerator.CreateBuilder(KitchenSink.Generator.Formatting.FormattingOptions.None).Yaml.BuildFromDirectory(copy.Root);

    [Fact]
    public void Split_nested_documents_load_into_one_valid_workspace()
    {
        using var copy = new ExampleCopy();

        var workspace = Load(copy);

        Assert.True(workspace.IsValid, string.Join("\n", workspace.Diagnostics));
        Assert.Contains(workspace.Documents, document => document.Identity == "models/application.yaml");
        Assert.True(workspace.Documents.Count(document => document.Identity.StartsWith("models/entities/", StringComparison.Ordinal)) >= 3);
        Assert.NotEmpty(workspace.GetRoots<Enumeration>());
        Assert.Single(workspace.GetRoots<Application>());
        Assert.NotEmpty(workspace.GetAll<Property>());
    }

    [Fact]
    public void Property_types_resolve_to_built_in_types_enums_and_entities_through_the_common_base_type()
    {
        using var copy = new ExampleCopy();
        var workspace = Load(copy);

        var kinds = workspace.GetAll<Property>().Select(property => property.Type.Value.GetType()).ToHashSet();

        Assert.Contains(typeof(PrimitiveType), kinds);
        Assert.Contains(typeof(Enumeration), kinds);
        Assert.Contains(typeof(Entity), kinds);
        Assert.All(workspace.Registry.References, occurrence => Assert.NotNull(occurrence.Target));
    }

    [Fact]
    public void Index_properties_resolve_locally_even_when_another_entity_has_a_property_with_the_same_name()
    {
        using var copy = new ExampleCopy();
        var workspace = Load(copy);

        var entities = workspace.GetRoots<Entity>().ToArray();
        var sharedNames = entities
            .SelectMany(entity => entity.Properties)
            .GroupBy(property => property.Name)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet();

        var shared = entities
            .SelectMany(entity => entity.Indexes.SelectMany(index => index.Properties).Select(reference => (entity, reference)))
            .Where(pair => sharedNames.Contains(pair.reference.Identifier))
            .ToArray();

        Assert.NotEmpty(shared);
        Assert.All(shared, pair => Assert.Same(pair.entity, workspace.GetParent(pair.reference.Value)));
    }

    [Fact]
    public void Global_relationship_targets_and_qualified_inverses_resolve_across_files()
    {
        using var copy = new ExampleCopy();
        var workspace = Load(copy);

        var pairs = workspace.GetAll<Relationship>().Where(relationship => relationship.Inverse is not null).ToArray();

        Assert.NotEmpty(pairs);
        foreach (var relationship in pairs)
        {
            var inverse = relationship.Inverse!.Value;
            Assert.Same(workspace.GetParent(relationship), inverse.Target.Value);
        }
        Assert.Contains(pairs, relationship => workspace.GetRoot(relationship) != workspace.GetRoot(relationship.Inverse!.Value));
        Assert.Contains(pairs, relationship => relationship.Inverse!.Identifier.Contains('.'));
    }

    [Fact]
    public void Application_services_reference_entities_in_other_documents()
    {
        using var copy = new ExampleCopy();
        var workspace = Load(copy);

        var application = Assert.Single(workspace.GetRoots<Application>());

        Assert.NotEmpty(application.Services);
        Assert.All(application.Services, service => Assert.Contains(workspace.GetRoots<Entity>(), entity => ReferenceEquals(entity, service.Entity.Value)));
    }

    [Fact]
    public void Unknown_property_type_is_reported_at_the_scalar_with_its_source_range()
    {
        using var copy = new ExampleCopy();
        copy.Write(
            "models/entities/crm/Customer.yaml",
            copy.Read("models/entities/crm/Customer.yaml").Replace("type: CustomerStatus", "type: CustomerStatu", StringComparison.Ordinal)
        );

        var workspace = Load(copy);

        var diagnostic = Assert.Single(workspace.Diagnostics, d => d.Code == "MOD001");
        Assert.Equal("models/entities/crm/Customer.yaml", diagnostic.Path);
        Assert.NotNull(diagnostic.Range);
        Assert.False(workspace.IsValid);
    }

    [Fact]
    public void Validators_reject_names_that_do_not_follow_the_example_naming_conventions()
    {
        using var copy = new ExampleCopy();
        copy.Write("models/enums/OrderStatus.yaml", copy.Read("models/enums/OrderStatus.yaml").Replace("name: OrderStatus", "name: Order Status"));

        var workspace = Load(copy);

        Assert.Contains(workspace.Diagnostics, d => d.Code == "KSK001" && d.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".KitchenSink")]
    [InlineData("KitchenSink.")]
    [InlineData("KitchenSink..App")]
    [InlineData("KitchenSink.app")]
    [InlineData("KitchenSink.App\\n")]
    public void Validators_reject_namespaces_with_non_PascalCase_segments(string yamlNamespace)
    {
        const string path = "models/application.yaml";
        using var copy = new ExampleCopy();
        copy.Write(path, copy.Read(path).Replace("namespace: KitchenSink.App", $"namespace: \"{yamlNamespace}\"", StringComparison.Ordinal));

        var workspace = Load(copy);

        Assert.Contains(workspace.Diagnostics, d =>
            d.Code == "KSK001" && d.Severity == DiagnosticSeverity.Error && d.Path == path && d.Message.StartsWith("Namespace '", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void Validators_reject_inverse_relationships_that_do_not_point_back()
    {
        using var copy = new ExampleCopy();
        var text = copy.Read("models/entities/sales/Order.yaml");
        Assert.Contains("inverse: Customer.orders", text);
        copy.Write("models/entities/sales/Order.yaml", text.Replace("inverse: Customer.orders", "inverse: Customer.referrals"));

        var workspace = Load(copy);

        Assert.Contains(workspace.Diagnostics, d => d.Code == "MOD006" && d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Validators_reject_duplicate_and_malformed_entity_keys()
    {
        using var copy = new ExampleCopy();
        copy.Write("models/entities/crm/Address.yaml", copy.Read("models/entities/crm/Address.yaml").Replace("key: address", "key: customer"));
        copy.Write("models/entities/sales/Order.yaml", copy.Read("models/entities/sales/Order.yaml").Replace("key: order\n", "key: Order Key\n"));

        var workspace = Load(copy);

        Assert.Contains(workspace.Diagnostics, d => d.Code == "KSK003" && d.Message.Contains("'customer'") && d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(workspace.Diagnostics, d => d.Code == "KSK003" && d.Message.Contains("'Order Key'") && d.Severity == DiagnosticSeverity.Error);
    }
}
