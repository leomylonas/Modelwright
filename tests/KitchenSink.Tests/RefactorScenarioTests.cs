using Xunit;

namespace KitchenSink.Tests;

/// <summary>Model refactors and file-level accidents against the committed kitchen-sink outputs, driven through the CLI.</summary>
public sealed class RefactorScenarioTests
{
    private const string AddressForm = "web/src/generated/components/AddressForm.tsx";
    private const string PostalAddressForm = "web/src/generated/components/PostalAddressForm.tsx";
    private const string CustomFields = "{/* Postal code lookup goes here. */}";

    /// <summary>Enables the JSX region of a form and gives it a custom body.</summary>
    private static string Customised(string form) =>
        form.Replace(
                "<protected id=\"extra-fields\" enabled=\"false\">",
                "<protected id=\"extra-fields\" enabled=\"true\">"
            )
            .Replace("{/* Add custom fields here. */}", CustomFields);

    private static void RenameAddress(ExampleCopy copy, bool keepKey)
    {
        var address = copy.Read("models/entities/crm/Address.yaml")
            .Replace("name: Address\n", "name: PostalAddress\n");
        if (!keepKey)
            address = string.Join(
                '\n',
                address.Split('\n').Where(line => !line.StartsWith("key:"))
            );
        copy.Write("models/entities/crm/Address.yaml", address);
        copy.Write(
            "models/entities/crm/Customer.yaml",
            copy.Read("models/entities/crm/Customer.yaml")
                .Replace("type: Address\n", "type: PostalAddress\n")
        );
    }

    [Fact]
    public void Renaming_an_entity_with_a_key_moves_its_web_files_and_keeps_custom_regions()
    {
        using var copy = new ExampleCopy();
        copy.Write(AddressForm, Customised(copy.Read(AddressForm)));
        RenameAddress(copy, keepKey: true);

        var generate = copy.Run("generate");

        Assert.Equal(0, generate.Code);
        Assert.Contains($"move {AddressForm} -> {PostalAddressForm}", generate.Out);
        Assert.Contains(
            "move web/src/generated/types/Address.ts -> web/src/generated/types/PostalAddress.ts",
            generate.Out
        );
        Assert.DoesNotContain("GEN010", generate.Err);
        Assert.False(File.Exists(copy.Path_(AddressForm)));
        var moved = copy.Read(PostalAddressForm);
        Assert.Contains(CustomFields, moved);
        Assert.Contains("export function PostalAddressForm(", moved);
        Assert.Equal(0, copy.Run("check").Code);
    }

    [Fact]
    public void Renaming_an_entity_without_a_key_deletes_the_old_files_and_warns_about_their_custom_regions()
    {
        using var copy = new ExampleCopy();
        copy.Write(AddressForm, Customised(copy.Read(AddressForm)));
        RenameAddress(copy, keepKey: false);

        var generate = copy.Run("generate");

        Assert.Equal(0, generate.Code);
        Assert.DoesNotContain("move ", generate.Out);
        Assert.Contains($"delete {AddressForm}", generate.Out);
        Assert.Contains($"create {PostalAddressForm}", generate.Out);
        Assert.Contains("GEN010", generate.Err);
        Assert.DoesNotContain(CustomFields, copy.Read(PostalAddressForm));
    }

    private const string OrderForm = "web/src/generated/components/OrderForm.tsx";
    private const string ValidateOpen = "// <protected id=\"validate\" enabled=\"false\">";

    private static string Committed(string path)
    {
        using var reference = new ExampleCopy();
        return reference.Read(path);
    }

    [Fact]
    public void A_missing_generated_file_is_reported_and_silently_recreated()
    {
        using var copy = new ExampleCopy();
        var committed = copy.Read(OrderForm);
        File.Delete(copy.Path_(OrderForm));

        var files = copy.Run("validate", "files");
        var check = copy.Run("check");
        var generate = copy.Run("generate");

        Assert.Equal(1, files.Code);
        Assert.Contains($"{OrderForm}: error GEN006", files.Err);
        Assert.Equal(1, check.Code);
        Assert.Equal(0, generate.Code);
        Assert.Contains($"create {OrderForm}", generate.Out);
        Assert.Equal("", generate.Err);
        Assert.Equal(committed, copy.Read(OrderForm));
    }

    private static void RemoveAddress(ExampleCopy copy)
    {
        File.Delete(copy.Path_("models/entities/crm/Address.yaml"));
        copy.Write(
            "models/entities/crm/Customer.yaml",
            copy.Read("models/entities/crm/Customer.yaml")
                .Replace("  - name: billingAddress\n    type: Address\n", "")
        );
    }

    [Fact]
    public void Removing_an_entity_deletes_its_stale_outputs_but_never_its_create_only_page()
    {
        using var copy = new ExampleCopy();
        RemoveAddress(copy);
        var page = copy.Read("web/src/pages/AddressPage.tsx");

        var generate = copy.Run("generate");

        Assert.Equal(0, generate.Code);
        Assert.Contains($"delete {AddressForm}", generate.Out);
        Assert.Contains("delete web/src/generated/types/Address.ts", generate.Out);
        Assert.Contains("delete app/KitchenSink.App/Generated/Entities/Address.g.cs", generate.Out);
        Assert.DoesNotContain("pages/", generate.Out);
        Assert.Equal("", generate.Err);
        Assert.False(File.Exists(copy.Path_(AddressForm)));
        Assert.Equal(page, copy.Read("web/src/pages/AddressPage.tsx"));
        Assert.Equal(0, copy.Run("check").Code);
    }

    [Fact]
    public void A_stale_file_with_an_enabled_region_is_deleted_with_a_warning()
    {
        using var copy = new ExampleCopy();
        copy.Write(AddressForm, Customised(copy.Read(AddressForm)));
        RemoveAddress(copy);

        var generate = copy.Run("generate");

        Assert.Equal(0, generate.Code);
        Assert.Contains($"delete {AddressForm}", generate.Out);
        Assert.Contains($"{AddressForm}: warning GEN010", generate.Err);
        Assert.False(File.Exists(copy.Path_(AddressForm)));
    }

    /// <summary>Makes every Address property optional, so its form no longer has a validate region.</summary>
    private static void DropRequiredFromAddress(ExampleCopy copy) =>
        copy.Write(
            "models/entities/crm/Address.yaml",
            copy.Read("models/entities/crm/Address.yaml").Replace("    required: true\n", "")
        );

    [Fact]
    public void Removing_an_enabled_region_warns_and_removing_a_disabled_one_is_silent()
    {
        using var enabled = new ExampleCopy();
        enabled.Write(
            AddressForm,
            enabled
                .Read(AddressForm)
                .Replace(
                    "<protected id=\"validate\" enabled=\"false\">",
                    "<protected id=\"validate\" enabled=\"true\">"
                )
                .Replace("  return errors;", "  return errors.slice(0, 1);")
        );
        DropRequiredFromAddress(enabled);
        using var disabled = new ExampleCopy();
        DropRequiredFromAddress(disabled);

        var warned = enabled.Run("generate");
        var silent = disabled.Run("generate");

        Assert.Equal(0, warned.Code);
        Assert.Contains($"{AddressForm}: warning GEN005", warned.Err);
        Assert.Contains("validate", warned.Err);
        Assert.DoesNotContain("protected id=\"validate\"", enabled.Read(AddressForm));
        Assert.Equal(0, silent.Code);
        Assert.Equal("", silent.Err);
        Assert.DoesNotContain("protected id=\"validate\"", disabled.Read(AddressForm));
    }

    [Fact]
    public void Editing_a_disabled_region_fails_validation_and_generate_resets_it_with_a_warning()
    {
        using var copy = new ExampleCopy();
        var committed = copy.Read(OrderForm);
        copy.Write(OrderForm, committed.Replace("  return errors;", "  return [];"));

        var files = copy.Run("validate", "files");
        var check = copy.Run("check");
        var generate = copy.Run("generate");

        Assert.Equal(1, files.Code);
        Assert.Contains($"{OrderForm}", files.Err);
        Assert.Contains("GEN002", files.Err);
        Assert.Equal(1, check.Code);
        Assert.Equal(0, generate.Code);
        Assert.Contains("GEN002", generate.Err);
        Assert.Equal(committed, copy.Read(OrderForm));
        Assert.Equal(0, copy.Run("check").Code);
    }

    [Fact]
    public void Disabling_a_customised_region_resets_its_body_with_a_warning()
    {
        using var copy = new ExampleCopy();
        copy.Write(OrderForm, Customised(copy.Read(OrderForm)));
        Assert.Equal(0, copy.Run("check").Code);
        copy.Write(
            OrderForm,
            copy.Read(OrderForm)
                .Replace(
                    "<protected id=\"extra-fields\" enabled=\"true\">",
                    "<protected id=\"extra-fields\" enabled=\"false\">"
                )
        );

        var generate = copy.Run("generate");

        Assert.Equal(0, generate.Code);
        Assert.Contains("GEN002", generate.Err);
        Assert.DoesNotContain(CustomFields, copy.Read(OrderForm));
        Assert.Equal(Committed(OrderForm), copy.Read(OrderForm));
    }

    [Fact]
    public void An_enabled_custom_region_survives_regeneration_and_model_changes()
    {
        using var copy = new ExampleCopy();
        const string orderLineForm = "web/src/generated/components/OrderLineForm.tsx";
        copy.Write(orderLineForm, Customised(copy.Read(orderLineForm)));
        copy.Write(
            "models/entities/sales/OrderLine.yaml",
            copy.Read("models/entities/sales/OrderLine.yaml") + "  - name: note\n    type: string\n"
        );

        var generate = copy.Run("generate");

        Assert.Equal(0, generate.Code);
        Assert.Equal("", generate.Err);
        var form = copy.Read(orderLineForm);
        Assert.Contains(CustomFields, form);
        Assert.Contains("        Note\n", form);
        Assert.Equal(0, copy.Run("check").Code);
    }

    [Fact]
    public void Editing_generated_structure_fails_ownership_until_the_file_is_repaired()
    {
        using var copy = new ExampleCopy();
        var committed = copy.Read(OrderForm);
        copy.Write(OrderForm, committed.Replace("<form>", "<form className=\"hand-edited\">"));

        var files = copy.Run("validate", "files");
        var blocked = copy.Run("generate");

        Assert.Equal(1, files.Code);
        Assert.Contains($"{OrderForm}: error GEN001", files.Err);
        Assert.Equal(1, blocked.Code);
        Assert.Contains("hand-edited", copy.Read(OrderForm));

        copy.Write(OrderForm, committed);

        Assert.Equal(0, copy.Run("validate", "files").Code);
        Assert.Equal(0, copy.Run("check").Code);
    }

    [Fact]
    public void Dry_run_reports_refactor_operations_without_writing()
    {
        using var copy = new ExampleCopy();
        copy.Write(AddressForm, Customised(copy.Read(AddressForm)));
        RenameAddress(copy, keepKey: true);
        var before = copy.Snapshot();

        var dryRun = copy.Run("generate", "--dry-run");

        Assert.Equal(0, dryRun.Code);
        Assert.Contains($"move {AddressForm} -> {PostalAddressForm}", dryRun.Out);
        Assert.Equal(before, copy.Snapshot());
    }

    [Fact]
    public void Regenerating_unchanged_models_is_a_no_op()
    {
        using var copy = new ExampleCopy();
        var before = copy.Snapshot();

        var generate = copy.Run("generate");

        Assert.Equal(0, generate.Code);
        Assert.Contains(
            "27 outputs (0 created, 0 updated, 0 moved, 27 unchanged), 0 schemas changed, manifest unchanged, 0 deleted",
            generate.Out
        );
        Assert.Equal(before, copy.Snapshot());
    }

    [Fact]
    public void Create_only_pages_are_untouched_when_edited_recreated_when_missing_and_never_owned()
    {
        using var copy = new ExampleCopy();
        const string page = "web/src/pages/OrderPage.tsx";
        var committed = copy.Read(page);
        copy.Write(page, "export const edited   =   true\n");
        var customerPage = "web/src/pages/CustomerPage.tsx";
        File.Delete(copy.Path_(customerPage));

        Assert.Equal(0, copy.Run("validate", "files").Code);
        var generate = copy.Run("generate");

        Assert.Equal(0, generate.Code);
        Assert.Equal("export const edited   =   true\n", copy.Read(page));
        Assert.Contains($"create {customerPage}", generate.Out);
        Assert.Equal(Committed(customerPage), copy.Read(customerPage));
        Assert.DoesNotContain("pages/", copy.Read(".modelwright/manifest.json"));
        Assert.Equal(0, copy.Run("check").Code);
        Assert.NotEqual(committed, copy.Read(page));
    }
}
