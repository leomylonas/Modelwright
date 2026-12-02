using Modelwright.Generation;
using Xunit;

namespace KitchenSink.Tests;

/// <summary>The TypeScript interfaces and React components generated from the same models as the C#.</summary>
public sealed class WebOutputTests
{
    [Fact]
    public void Entities_and_enums_generate_typescript_types()
    {
        using var copy = new ExampleCopy();

        var generate = copy.Run("generate");

        Assert.Equal(0, generate.Code);
        var order = copy.Read("web/src/generated/types/Order.ts");
        Assert.Contains("import type { Customer } from \"./Customer\";", order);
        Assert.Contains("import type { OrderStatus } from \"./OrderStatus\";", order);
        Assert.Contains(
            "export interface Order {\n  number: string;\n  placedOn: string;\n  total: number;\n  status: OrderStatus;\n  lines?: OrderLine[];\n  customer?: Customer;\n}",
            order
        );
        var status = copy.Read("web/src/generated/types/OrderStatus.ts");
        Assert.Contains(
            "export const OrderStatusValues = [\"Draft\", \"Placed\", \"Shipped\", \"Cancelled\"] as const;",
            status
        );
        Assert.Contains("export type OrderStatus = (typeof OrderStatusValues)[number];", status);
    }

    [Fact]
    public void React_components_mix_line_and_jsx_protected_regions_that_start_disabled()
    {
        using var copy = new ExampleCopy();

        var generate = copy.Run("generate", "--dry-run");
        var form = copy.Read("web/src/generated/components/OrderForm.tsx");
        var regions = ProtectedRegionParser.Parse(form, "OrderForm.tsx");

        Assert.Equal(0, generate.Code);
        Assert.Empty(regions.Diagnostics);
        Assert.Collection(
            regions.Regions,
            region =>
                Assert.Equal(
                    ("validate", false, ProtectedRegionStyle.Line),
                    (region.Id, region.Enabled, region.Style)
                ),
            region =>
                Assert.Equal(
                    ("extra-fields", false, ProtectedRegionStyle.Jsx),
                    (region.Id, region.Enabled, region.Style)
                )
        );
        Assert.Contains("      {/* <protected id=\"extra-fields\" enabled=\"false\"> */}\n", form);
        Assert.Contains("export function OrderForm({ value, onChange }: OrderFormProps) {", form);
    }

    [Fact]
    public void Components_only_edit_scalar_and_enumeration_properties_with_matching_inputs()
    {
        using var copy = new ExampleCopy();

        var form = copy.Read("web/src/generated/components/OrderForm.tsx");

        Assert.Contains(
            "<input type=\"number\" value={value.total} onChange={(event) => onChange({ ...value, total: Number(event.target.value) })} />",
            form
        );
        Assert.Contains(
            "<select value={value.status} onChange={(event) => onChange({ ...value, status: event.target.value as OrderStatus })}>",
            form
        );
        Assert.Contains("{OrderStatusValues.map((option) => (", form);
        Assert.DoesNotContain("lines", form.Replace("OrderLine", ""));
    }

    [ToolFact(Tool.Npm)]
    public void Regenerated_typescript_and_tsx_type_check_under_strict_mode()
    {
        using var copy = new ExampleCopy();
        Directory.Delete(copy.Path_("web/src"), recursive: true);

        Assert.Equal(0, copy.Run("generate").Code);

        TypeScriptCheck.AssertPasses(copy);
    }

    [ToolFact(Tool.Npm)]
    public void Customised_regions_and_pages_still_type_check_after_a_keyed_rename()
    {
        using var copy = new ExampleCopy();
        copy.Write(
            "web/src/generated/components/AddressForm.tsx",
            copy.Read("web/src/generated/components/AddressForm.tsx")
                .Replace(
                    "<protected id=\"validate\" enabled=\"false\">",
                    "<protected id=\"validate\" enabled=\"true\">"
                )
                .Replace("  return errors;", "  return errors.slice(0, 1);")
        );

        Assert.Equal(0, copy.Run("check").Code);
        TypeScriptCheck.AssertPasses(copy);
    }
}
