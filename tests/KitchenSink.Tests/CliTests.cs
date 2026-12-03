using KitchenSink.Generator;
using KitchenSink.Generator.Formatting;
using Xunit;

namespace KitchenSink.Tests;

/// <summary>Drives the kitchen-sink command line against temporary copies of the committed example.</summary>
public sealed class CliTests
{
    private static readonly string[] GeneratedFiles =
    [
        "target/api/Generated/Enums/CustomerStatus.g.cs",
        "target/api/Generated/Enums/OrderStatus.g.cs",
        "target/api/Generated/Entities/Address.g.cs",
        "target/api/Generated/Entities/Customer.g.cs",
        "target/api/Generated/Entities/Order.g.cs",
        "target/api/Generated/Entities/OrderLine.g.cs",
        "target/api/Generated/Dtos/OrderDto.g.cs",
        "target/api/Generated/Services/OrderService.g.cs",
        "target/api/Generated/Services/OrderLineLookup.g.cs",
    ];

    [Fact]
    public void Committed_outputs_schemas_and_manifest_are_current_so_generate_and_check_rewrite_nothing()
    {
        using var copy = new ExampleCopy();
        var before = copy.Snapshot();

        var check = copy.Run("check");
        var generate = copy.Run("generate");
        var again = copy.Run("generate");

        Assert.Equal((0, ""), (check.Code, check.Err));
        Assert.Equal(0, generate.Code);
        Assert.Contains("27 outputs (0 created, 0 updated, 0 moved, 27 unchanged), 0 schemas changed, manifest unchanged, 0 deleted", generate.Out);
        Assert.Contains("27 outputs (0 created, 0 updated, 0 moved, 27 unchanged), 0 schemas changed, manifest unchanged, 0 deleted", again.Out);
        Assert.Equal(before, copy.Snapshot());
    }

    [Fact]
    public void Generating_into_an_empty_tree_reproduces_the_committed_files_byte_for_byte()
    {
        using var copy = new ExampleCopy();
        var committed = copy.Snapshot();
        Directory.Delete(copy.Path_("target/api/Generated"), recursive: true);
        Directory.Delete(copy.Path_("target/web/src/generated"), recursive: true);
        Directory.Delete(copy.Path_("target/web/src/pages"), recursive: true);
        Directory.Delete(copy.Path_("schemas"), recursive: true);
        Directory.Delete(copy.Path_(".modelwright"), recursive: true);

        var generate = copy.Run("generate");

        Assert.Equal(0, generate.Code);
        var regenerated = copy.Snapshot();
        Assert.Equal(committed.Keys.Order(), regenerated.Keys.Order());
        Assert.All(committed.Keys, path => Assert.Equal(committed[path].Text, regenerated[path].Text));
        Assert.All(GeneratedFiles, path => Assert.True(regenerated.ContainsKey(path), path));
    }

    [Fact]
    public void Dry_run_reports_the_plan_and_writes_nothing()
    {
        using var copy = new ExampleCopy();
        File.Delete(copy.Path_("target/api/Generated/Entities/Order.g.cs"));
        var before = copy.Snapshot();

        var plan = copy.Run("generate", "--dry-run");

        Assert.Equal(0, plan.Code);
        Assert.Contains("(1 created, 0 updated, 0 moved, 26 unchanged)", plan.Out);
        Assert.Equal(before, copy.Snapshot());
    }

    [Fact]
    public void Schema_command_regenerates_the_committed_schemas_identically()
    {
        using var copy = new ExampleCopy();
        var before = copy.Snapshot();
        File.Delete(copy.Path_("schemas/entity.schema.json"));

        var schema = copy.Run("schema");

        Assert.Equal(0, schema.Code);
        Assert.Equal(before["schemas/entity.schema.json"].Text, copy.Read("schemas/entity.schema.json"));
    }

    [Fact]
    public void Every_model_document_is_associated_with_its_committed_schema_for_the_ide()
    {
        using var copy = new ExampleCopy();
        var models = copy.Path_("models");
        var documents = Directory.EnumerateFiles(models, "*.yaml", SearchOption.AllDirectories).ToArray();

        Assert.True(documents.Length >= 6);
        foreach (var document in documents)
        {
            var group = Path.GetRelativePath(models, document).Split(Path.DirectorySeparatorChar, 2)[0];
            var schemaName = group switch
            {
                "application.yaml" => "application.schema.json",
                "entities" => "entity.schema.json",
                "enums" => "enumeration.schema.json",
                _ => throw new InvalidOperationException($"Unexpected model document: {document}"),
            };
            var schema = copy.Path_($"schemas/{schemaName}");
            var schemaUrl = Path.GetRelativePath(Path.GetDirectoryName(document)!, schema).Replace('\\', '/');
            Assert.Equal($"# yaml-language-server: $schema={schemaUrl}", File.ReadLines(document).First());
            Assert.True(File.Exists(schema), $"{document} points at missing schema {schema}");
        }
    }

    [Fact]
    public void Comments_preserve_multiline_layout_and_blank_lines_in_csharp_and_typescript()
    {
        using var copy = new ExampleCopy();
        const string customerModel = "models/entities/crm/Customer.yaml";
        copy.Write(
            customerModel,
            copy.Read(customerModel).Replace("Whether the customer may order.", "Whether the customer may order.\n", StringComparison.Ordinal)
        );
        const string enumModel = "models/enums/OrderStatus.yaml";
        copy.Write(
            enumModel,
            copy.Read(enumModel)
                .Replace(
                    "  - name: Draft",
                    """
                      - name: Draft
                        description: |
                          Not yet placed.

                          Can still be edited.
                    """,
                    StringComparison.Ordinal
                )
        );

        var generate = copy.Run("generate");
        Assert.Equal((0, ""), (generate.Code, generate.Err));

        var customer = copy.Read("target/api/Generated/Entities/Customer.g.cs");
        var status = copy.Read("target/api/Generated/Enums/OrderStatus.g.cs");
        var customerType = copy.Read("target/web/src/generated/types/Customer.ts");

        Assert.DoesNotContain('\r', customer + status + customerType);
        Assert.Contains(
            """
            /// <summary>
            /// A person or company that places orders.
            /// Customers are never deleted, only suspended.
            /// </summary>
            public partial class Customer
            {
            """,
            customer
        );
        Assert.Contains(
            """
                /// <summary>
                /// Whether the customer may order.
                ///
                /// Suspended customers keep their history.
                /// </summary>
                public CustomerStatus Status { get; set; }
            """,
            customer
        );
        Assert.Contains(
            """
            public enum OrderStatus
            {
                /// <summary>
                /// Not yet placed.
                ///
                /// Can still be edited.
                /// </summary>
                Draft,
                Placed,
            """,
            status
        );
        Assert.EndsWith("}\n", status);
        Assert.Contains(
            """
            export interface Customer {
              /**
               * The customer's display name.
               */
              name: string;
              email: string;
              /**
               * Whether the customer may order.
               *
               * Suspended customers keep their history.
               */
              status: CustomerStatus;
            """,
            customerType
        );
    }

    [Fact]
    public void Read_only_services_omit_mutating_operations()
    {
        using var copy = new ExampleCopy();

        var lookup = copy.Read("target/api/Generated/Services/OrderLineLookup.g.cs");
        var orders = copy.Read("target/api/Generated/Services/OrderService.g.cs");

        Assert.DoesNotContain("CreateAsync", lookup);
        Assert.Contains("    Task<OrderDto> CreateAsync(Order entity, CancellationToken cancellationToken = default);", orders);
    }

    [Fact]
    public void Edited_output_fails_check_and_blocks_generate()
    {
        using var copy = new ExampleCopy();
        var path = "target/api/Generated/Entities/Order.g.cs";
        var original = copy.Read(path);
        copy.Write(path, original + "// hand edit\n");

        var check = copy.Run("check");
        var blocked = copy.Run("generate");

        Assert.Equal(1, check.Code);
        Assert.Contains("GEN001", check.Err);
        Assert.Equal(1, blocked.Code);
        Assert.Contains("hand edit", copy.Read(path));
    }

    [Fact]
    public void A_model_change_fails_check_until_generate_updates_only_the_affected_outputs()
    {
        using var copy = new ExampleCopy();
        var orderLine = "models/entities/sales/OrderLine.yaml";
        copy.Write(orderLine, copy.Read(orderLine) + "  - name: note\n    type: string\n");

        Assert.Equal(0, copy.Run("validate").Code);
        Assert.Equal(1, copy.Run("check").Code);
        var generate = copy.Run("generate");

        Assert.Equal(0, generate.Code);
        Assert.Contains("update target/api/Generated/Entities/OrderLine.g.cs", generate.Out);
        Assert.Contains("update target/api/Generated/Dtos/OrderLineDto.g.cs", generate.Out);
        Assert.DoesNotContain("Entities/Customer.g.cs", generate.Out);
        Assert.DoesNotContain("Enums/", generate.Out);
        Assert.Contains("public string? Note { get; set; }", copy.Read("target/api/Generated/Entities/OrderLine.g.cs"));
        Assert.Equal(0, copy.Run("check").Code);
    }

    [Fact]
    public void Invalid_model_reports_diagnostics_and_generate_writes_nothing()
    {
        using var copy = new ExampleCopy();
        copy.Write(
            "models/entities/sales/Order.yaml",
            copy.Read("models/entities/sales/Order.yaml").Replace("inverse: Customer.orders", "inverse: Customer.referrals", StringComparison.Ordinal)
        );
        var before = copy.Snapshot();

        var generate = copy.Run("generate");
        var validate = copy.Run("validate", "models");

        Assert.Equal(1, generate.Code);
        Assert.Equal(1, validate.Code);
        Assert.Contains("models/entities/sales/Order.yaml", validate.Err);
        Assert.Contains("MOD006", validate.Err);
        Assert.Equal(before, copy.Snapshot());
    }

    [Fact]
    public void Validate_models_ignores_output_problems_and_validate_files_ignores_model_problems()
    {
        using var copy = new ExampleCopy();
        var output = "target/api/Generated/Entities/Order.g.cs";
        copy.Write(output, "edited\n");

        Assert.Equal(0, copy.Run("validate", "models").Code);
        var files = copy.Run("validate", "files");
        Assert.Equal(1, files.Code);
        Assert.Contains($"{output}: error GEN001", files.Err);
        Assert.Equal(1, copy.Run("validate").Code);

        copy.Write(output, new ExampleCopy().Read(output));
        copy.Write("models/enums/OrderStatus.yaml", "name: [broken\n");
        var before = copy.Snapshot();

        Assert.Equal(0, copy.Run("validate", "files").Code);
        Assert.Equal(1, copy.Run("validate", "models").Code);
        Assert.Equal(before, copy.Snapshot());
    }

    [Theory]
    [InlineData("KitchenSink.Generator/Templates/target/api/Generated/Enums/EnumTemplate.tt")]
    [InlineData("KitchenSink.Generator/KitchenSink.Generator.csproj")]
    [InlineData("Directory.Packages.props")]
    [InlineData("models/application.yaml")]
    [InlineData("schemas/entity.schema.json")]
    [InlineData(".modelwright/manifest.json")]
    public void Generator_inputs_models_and_schemas_are_protected_from_being_overwritten(string target)
    {
        using var copy = new ExampleCopy();
        var builder = KitchenSinkGenerator
            .CreateBuilder(FormattingOptions.None)
            .AddTransformation("rogue", (_, context) => context.Emit(target, "overwritten\n"));
        var before = copy.Snapshot();

        var generate = copy.Run(builder, "generate");

        Assert.Equal(1, generate.Code);
        Assert.Contains("GEN011", generate.Err);
        Assert.Equal(before, copy.Snapshot());
    }

    [Fact]
    public void Generated_csharp_compiles()
    {
        using var copy = new ExampleCopy();
        File.Delete(copy.Path_("target/api/Generated/Entities/Order.g.cs"));
        Assert.Equal(0, copy.Run("generate").Code);

        var build = Dotnet.Run(copy.Path_("target/api"), "build", "--nologo", "-v", "q");

        Assert.True(build.ExitCode == 0, build.Output);
    }

    [Fact]
    public void Entity_without_properties_generates_a_usable_dto()
    {
        using var copy = new ExampleCopy();
        copy.Write("models/entities/EmptyEntity.yaml", "name: EmptyEntity\nproperties: []\n");
        copy.Write(
            "target/api/EmptyEntityConsumer.cs",
            """
            namespace KitchenSink.App;

            internal static class EmptyEntityConsumer
            {
                public static EmptyEntityDto Create() => EmptyEntityDto.From(new EmptyEntity());
            }
            """
        );

        var generate = copy.Run("generate");
        Assert.True(generate.Code == 0, generate.Out + generate.Err);

        var build = Dotnet.Run(copy.Path_("target/api"), "build", "--nologo", "-v", "q");
        Assert.True(build.ExitCode == 0, build.Output);
    }
}
