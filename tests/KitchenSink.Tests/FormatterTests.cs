using KitchenSink.Generator;
using KitchenSink.Generator.Formatting;
using Modelwright.Generation;
using Xunit;

namespace KitchenSink.Tests;

/// <summary>
/// The opt-in formatter stages against the real tools. Tests that need a tool are skipped, naming the command that installs it,
/// when it is missing; the rest of the suite and generation itself never need any of them.
/// </summary>
public sealed class FormatterTests
{
    private const string OrderForm = "target/web/src/generated/components/OrderForm.tsx";
    private const string UglyBody = "<span   className=\"x\" >custom</span>";

    private static FormattingOptions Options(
        bool csharpier = false,
        bool prettier = false,
        bool eslint = false,
        FormatterStage stage = FormatterStage.AfterMerge
    ) =>
        new()
        {
            CSharpier = csharpier,
            Prettier = prettier,
            Eslint = eslint,
            PrettierStage = stage,
            ToolsDirectory = Path.Combine(ExampleCopy.Source, "target/web"),
        };

    private static (int Code, string Out, string Err) Run(ExampleCopy copy, FormattingOptions options, params string[] args) =>
        copy.Run(KitchenSinkGenerator.CreateBuilder(options), args);

    private static void AssertSuccess((int Code, string Out, string Err) result) =>
        Assert.True(result.Code == 0, $"Command exited with code {result.Code}.\n{result.Out}{result.Err}");

    private static void UseRepositorySdk(ExampleCopy copy)
    {
        // The isolated copy is outside global.json's scope but uses the tool restored by the repository SDK.
        File.Copy(Path.GetFullPath("../../global.json", ExampleCopy.Source), copy.Path_("global.json"));
    }

    /// <summary>Enables the JSX region of the order form with a deliberately badly formatted custom body.</summary>
    private static void CustomiseOrderForm(ExampleCopy copy) =>
        copy.Write(
            OrderForm,
            copy.Read(OrderForm)
                .Replace("<protected id=\"extra-fields\" enabled=\"false\">", "<protected id=\"extra-fields\" enabled=\"true\">")
                .Replace("{/* Add custom fields here. */}", UglyBody)
        );

    [Fact]
    public void Formatters_are_off_unless_the_environment_names_them()
    {
        Assert.Equal(FormattingOptions.None, FormattingOptions.Parse(null, null));
        Assert.Equal(FormattingOptions.None, FormattingOptions.Parse("", ""));
        Assert.Equal(
            new FormattingOptions
            {
                CSharpier = true,
                Prettier = true,
                Eslint = true,
            },
            FormattingOptions.Parse("ALL", null)
        );
        Assert.Equal(
            new FormattingOptions { Prettier = true, PrettierStage = FormatterStage.BeforeMerge },
            FormattingOptions.Parse("prettier", "before-merge")
        );
        Assert.Throws<InvalidOperationException>(() => FormattingOptions.Parse("prettier,tidy", null));
        Assert.Throws<InvalidOperationException>(() => FormattingOptions.Parse("prettier", "sometime"));
    }

    [Fact]
    public void Generation_with_formatting_disabled_needs_no_tools_and_leaves_output_unformatted()
    {
        using var copy = new ExampleCopy();
        Directory.Delete(copy.Path_("target/web/src"), recursive: true);
        Directory.Delete(copy.Path_("target/api/Generated"), recursive: true);
        var tools = Path.Combine(copy.Root, "no-tools-here");
        var options = FormattingOptions.None with { ToolsDirectory = tools };

        var generate = Run(copy, options, "generate");

        AssertSuccess(generate);
        Assert.Equal("", generate.Err);
        Assert.Contains("<input type=\"text\" value={value.number} onChange=", copy.Read(OrderForm));
        AssertSuccess(Run(copy, options, "check"));
    }

    [ToolFact(Tool.Npm)]
    public void A_failing_formatter_fails_generation_without_writing_anything()
    {
        using var copy = new ExampleCopy();
        File.Delete(copy.Path_(OrderForm));
        var before = copy.Snapshot();
        var options = Options(prettier: true) with { ToolsDirectory = Path.Combine(copy.Root, "target/web") };

        var generate = Run(copy, options, "generate");

        Assert.Equal(1, generate.Code);
        Assert.Contains("GEN017", generate.Err);
        Assert.Equal(before, copy.Snapshot());
    }

    [ToolFact(Tool.Npm)]
    public void Prettier_before_merge_formats_template_output_but_keeps_enabled_bodies_verbatim()
    {
        using var copy = new ExampleCopy();
        CustomiseOrderForm(copy);
        var options = Options(prettier: true, stage: FormatterStage.BeforeMerge);

        var generate = Run(copy, options, "generate");

        AssertSuccess(generate);
        var form = copy.Read(OrderForm);
        Assert.Contains($"      {UglyBody}\n", form);
        Assert.Contains("        <input\n          type=\"text\"\n          value={value.number}\n", form);
        Assert.Empty(ProtectedRegionParser.Parse(form, OrderForm).Diagnostics);
        AssertSuccess(Run(copy, options, "check"));
    }

    [ToolFact(Tool.Npm)]
    public void Prettier_after_merge_formats_enabled_bodies_too()
    {
        using var copy = new ExampleCopy();
        CustomiseOrderForm(copy);
        var options = Options(prettier: true, stage: FormatterStage.AfterMerge);

        var generate = Run(copy, options, "generate");

        AssertSuccess(generate);
        var form = copy.Read(OrderForm);
        Assert.Contains("      <span className=\"x\">custom</span>\n", form);
        Assert.DoesNotContain(UglyBody, form);
        Assert.Empty(ProtectedRegionParser.Parse(form, OrderForm).Diagnostics);
        AssertSuccess(Run(copy, options, "check"));
    }

    [ToolFact(Tool.Npm)]
    public void Eslint_applies_its_fixes_after_prettier_and_stays_optional()
    {
        using var eslintOnly = new ExampleCopy();
        using var both = new ExampleCopy();
        using var prettierOnly = new ExampleCopy();

        AssertSuccess(Run(eslintOnly, Options(eslint: true), "generate"));
        AssertSuccess(Run(both, Options(prettier: true, eslint: true), "generate"));
        AssertSuccess(Run(prettierOnly, Options(prettier: true), "generate"));

        Assert.Contains("  let errors: string[] = [];", prettierOnly.Read(OrderForm));
        Assert.Contains("  const errors: string[] = [];", eslintOnly.Read(OrderForm));
        Assert.Contains("<input type=\"text\" value={value.number} onChange=", eslintOnly.Read(OrderForm));
        var combined = both.Read(OrderForm);
        Assert.Contains("  const errors: string[] = [];", combined);
        Assert.Contains("        <input\n          type=\"text\"\n", combined);
        AssertSuccess(Run(both, Options(prettier: true, eslint: true), "check"));
    }

    [ToolFact(Tool.Npm)]
    public void Formatted_regeneration_is_repeatable_and_create_only_pages_are_formatted_only_when_created()
    {
        using var copy = new ExampleCopy();
        var options = Options(prettier: true, eslint: true);
        const string orderPage = "target/web/src/pages/OrderPage.tsx";
        const string customerPage = "target/web/src/pages/CustomerPage.tsx";
        var edited = copy.Read(orderPage);
        File.Delete(copy.Path_(customerPage));

        var first = Run(copy, options, "generate");

        AssertSuccess(first);
        Assert.Contains("update target/web/src/generated/components/CustomerForm.tsx", first.Out);
        Assert.Contains($"create {customerPage}", first.Out);
        Assert.DoesNotContain(orderPage, first.Out);
        Assert.Equal(edited, copy.Read(orderPage));
        var second = Run(copy, options, "generate");
        AssertSuccess(second);
        Assert.Contains("27 outputs (0 created, 0 updated, 0 moved, 27 unchanged), 0 schemas changed, manifest unchanged, 0 deleted", second.Out);
        Assert.Contains("      <h1>Customer</h1>\n", copy.Read(customerPage));
        AssertSuccess(Run(copy, options, "check"));
        AssertSuccess(copy.Run("validate", "files"));
    }

    [ToolFact(Tool.CSharpier)]
    public void CSharpier_formats_generated_csharp_including_files_with_an_auto_generated_header()
    {
        using var copy = new ExampleCopy();
        UseRepositorySdk(copy);
        var options = Options(csharpier: true);
        var builder = KitchenSinkGenerator
            .CreateBuilder(options)
            .AddTransformation("rogue", (_, context) => context.Emit("target/api/Generated/Messy.g.cs", "// <auto-generated>\nclass Messy{int x;}\n"));

        var generate = copy.Run(builder, "generate");

        AssertSuccess(generate);
        Assert.Equal("// <auto-generated>\nclass Messy\n{\n    int x;\n}\n", copy.Read("target/api/Generated/Messy.g.cs"));
        Assert.Contains("update target/api/Generated/Dtos/CustomerDto.g.cs", generate.Out);
    }

    [ToolFact(Tool.Npm, Tool.CSharpier)]
    public void All_three_formatters_produce_stable_output_that_check_accepts_and_that_still_compiles_and_type_checks()
    {
        using var copy = new ExampleCopy();
        UseRepositorySdk(copy);
        var options = Options(csharpier: true, prettier: true, eslint: true);

        AssertSuccess(Run(copy, options, "generate"));
        var again = Run(copy, options, "generate");
        AssertSuccess(again);
        Assert.Contains("27 outputs (0 created, 0 updated, 0 moved, 27 unchanged), 0 schemas changed, manifest unchanged, 0 deleted", again.Out);
        AssertSuccess(Run(copy, options, "check"));
        AssertSuccess(Run(copy, options, "validate", "files"));
        TypeScriptCheck.AssertPasses(copy);
    }
}
