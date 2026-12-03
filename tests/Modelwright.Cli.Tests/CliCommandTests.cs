using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Modelwright.Core;
using Modelwright.Generation;
using Xunit;

namespace Modelwright.Cli.Tests;

public sealed class CliCommandTests : IDisposable
{
    private const string Manifest = ".modelwright/manifest.json";
    private const string Secret = "SECRET-GENERATED-BODY";
    private const string RootConfig = ".modelwright.json";
    private readonly string temp = Directory.CreateTempSubdirectory("modelwright-cli-cmd-").FullName;
    private int renders;
    private int validations;

    public void Dispose() => Directory.Delete(temp, recursive: true);

    private string Repo(string title = "Hobbit")
    {
        var root = Path.Combine(temp, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "models"));
        File.WriteAllText(Path.Combine(root, "models/shelf.yaml"), $"title: {title}\nbooks:\n  - name: {title}\n");
        return root;
    }

    private CliBuilder Builder()
    {
        var builder = new CliBuilder().RegisterModel<Shelf>("models/*.yaml", "schemas/shelf.schema.json");
        builder.Services.AddSingleton(this);
        return builder
            .AddValidator<Book, CountingValidator>()
            .AddTransformation("shelves", (workspace, output) =>
            {
                renders++;
                foreach (var shelf in workspace.Elements.OfType<Shelf>())
                {
                    output.Emit($"out/{shelf.Title}.txt", $"{Secret} {shelf.Title}\n");
                    output.Emit($"custom/{shelf.Title}.txt", $"// <region id=\"x\" enabled=\"false\">\n{Secret}\n// </region>\n", OutputMode.PreserveRegions);
                }
            });
    }

    private static (int Code, string Out, string Err) Run(CliBuilder builder, params string[] args)
    {
        using StringWriter output = new(),
            error = new();
        var code = builder.Build().Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private static Dictionary<string, (string Text, DateTime Time)> Snapshot(string root) =>
        Directory
            .EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(root, path), path => (File.ReadAllText(path), File.GetLastWriteTimeUtc(path)));

    [Fact]
    public void Check_and_generate_take_the_cli_line_ending_over_the_resolved_roots_config()
    {
        var defaultRoot = Repo();
        File.WriteAllText(Path.Combine(defaultRoot, RootConfig), "invalid");
        var root = Repo();
        File.WriteAllText(Path.Combine(root, RootConfig), """{"lineEnding":"crlf"}""");
        var output = Path.Combine(root, "out/Hobbit.txt");
        var builder = Builder().UseDefaultRoot(defaultRoot);

        Assert.Equal(0, Run(builder, "generate", "--root", root).Code);
        Assert.Equal($"{Secret} Hobbit\r\n", File.ReadAllText(output));
        Assert.Equal(0, Run(builder, "check", "--root", root).Code);

        var stale = Run(builder, "check", "--root", root, "--line-ending=lf");
        Assert.Equal(1, stale.Code);
        Assert.Contains("out/Hobbit.txt: error GEN009", stale.Err);
        var dryRun = Run(builder, "generate", "--dry-run", "--root", root, "--line-ending=lf");
        Assert.Equal(0, dryRun.Code);
        Assert.Contains("update out/Hobbit.txt", dryRun.Out);
        Assert.Equal($"{Secret} Hobbit\r\n", File.ReadAllText(output));

        Assert.Equal(0, Run(builder, "generate", "--root", root, "--line-ending", "lf").Code);
        Assert.Equal($"{Secret} Hobbit\n", File.ReadAllText(output));
        Assert.Equal(0, Run(builder, "check", "--root", root, "--line-ending=lf").Code);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("{}", false)]
    [InlineData("""{"lineEnding":"auto"}""", false)]
    [InlineData(null, true)]
    public void Auto_uses_the_platform_line_ending(string? config, bool explicitAuto)
    {
        var root = Repo();
        if (explicitAuto)
            config = OperatingSystem.IsWindows() ? """{"lineEnding":"lf"}""" : """{"lineEnding":"crlf"}""";
        if (config is not null)
            File.WriteAllText(Path.Combine(root, RootConfig), config);
        var result = Run(Builder(), explicitAuto ? ["generate", "--root", root, "--line-ending=auto"] : ["generate", "--root", root]);

        Assert.Equal(0, result.Code);
        Assert.Equal($"{Secret} Hobbit{Environment.NewLine}", File.ReadAllText(Path.Combine(root, "out/Hobbit.txt")));
    }

    [Fact]
    public void Schema_uses_the_configured_line_endings_but_writes_the_manifest_in_lf()
    {
        var root = Repo();
        File.WriteAllText(Path.Combine(root, RootConfig), """{"lineEnding":"crlf"}""");
        var builder = Builder();
        var schemaPath = Path.Combine(root, "schemas/shelf.schema.json");

        Assert.Equal(0, Run(builder, "schema", "--root", root).Code);
        var schema = File.ReadAllText(schemaPath);
        Assert.Contains("\r\n", schema);
        Assert.DoesNotContain("\n", schema.Replace("\r\n", "", StringComparison.Ordinal));
        var manifestPath = Path.Combine(root, Manifest);
        var manifest = File.ReadAllText(manifestPath);
        Assert.Contains("\n", manifest);
        Assert.DoesNotContain("\r", manifest);

        Assert.Equal(0, Run(builder, "schema", "--root", root, "--line-ending=lf").Code);
        Assert.Equal(schema.Replace("\r\n", "\n", StringComparison.Ordinal), File.ReadAllText(schemaPath));
        Assert.Equal(manifest, File.ReadAllText(manifestPath));
    }

    [Theory]
    [InlineData("{", "Invalid JSON")]
    [InlineData("[]", "JSON object")]
    [InlineData("""{"line-ending":"lf"}""", "line-ending")]
    [InlineData("""{"lineEnding":null}""", "auto, lf, or crlf")]
    [InlineData("""{"lineEnding":"native"}""", "auto, lf, or crlf")]
    [InlineData("""{"lineEnding":"lf","lineEnding":"crlf"}""", "more than once")]
    public void Invalid_root_config_fails_before_writing_even_with_a_cli_override(string config, string message)
    {
        var root = Repo();
        File.WriteAllText(Path.Combine(root, RootConfig), config);
        var before = Snapshot(root);

        var result = Run(Builder(), "generate", "--root", root, "--line-ending=lf");

        Assert.Equal(1, result.Code);
        Assert.Contains(RootConfig, result.Err);
        Assert.Contains(message, result.Err);
        Assert.Equal(before, Snapshot(root));
    }

    [Theory]
    [InlineData("generate")]
    [InlineData("schema")]
    public void Root_config_path_is_protected_even_if_it_does_not_exist(string command)
    {
        var root = Repo();
        var builder = new CliBuilder()
            .RegisterModel<Shelf>("models/*.yaml", command == "schema" ? RootConfig : "schemas/shelf.schema.json")
            .AddTransformation("config", (_, output) => output.Emit(RootConfig, "{}"));

        var result = Run(builder, command, "--root", root);

        Assert.Equal(1, result.Code);
        Assert.Contains("GEN011", result.Err);
        Assert.Contains("protected input", result.Err);
        Assert.False(File.Exists(Path.Combine(root, RootConfig)));
    }

    [Fact]
    public void Generate_applies_changed_outputs_only_and_summarises_without_generated_code()
    {
        var root = Repo();

        var first = Run(Builder(), "generate", "--root", root);

        Assert.Equal(0, first.Code);
        Assert.Contains("out/Hobbit.txt", first.Out);
        Assert.Contains(Manifest, first.Out);
        Assert.Contains("1 documents, 2 elements", first.Out);
        Assert.Contains("2 outputs (2 created, 0 updated, 0 moved, 0 unchanged), 1 schemas changed, manifest created, 0 deleted", first.Out);
        Assert.DoesNotContain(Secret, first.Out + first.Err);
        Assert.StartsWith(Secret, File.ReadAllText(Path.Combine(root, "out/Hobbit.txt")));
        Assert.True(File.Exists(Path.Combine(root, "schemas/shelf.schema.json")));

        var old = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            File.SetLastWriteTimeUtc(file, old);
        var second = Run(Builder(), "generate", "--root", root);

        Assert.Equal(0, second.Code);
        Assert.DoesNotContain("out/Hobbit.txt", second.Out);
        Assert.Contains("0 created, 0 updated", second.Out);
        Assert.Contains("2 outputs (0 created, 0 updated, 0 moved, 2 unchanged), 0 schemas changed, manifest unchanged, 0 deleted", second.Out);
        Assert.All(Snapshot(root), pair => Assert.Equal(old, pair.Value.Time));
    }

    [Fact]
    public void Summary_counts_emitted_outputs_only_and_reports_deletions_separately()
    {
        var root = Repo();
        Assert.Equal(0, Run(Builder(), "generate", "--root", root).Code);
        File.WriteAllText(Path.Combine(root, "models/shelf.yaml"), "title: Dune\nbooks:\n  - name: Dune\n");

        var result = Run(Builder(), "generate", "--dry-run", "--root", root);

        Assert.Contains("2 outputs (2 created, 0 updated, 0 moved, 0 unchanged), 0 schemas changed, manifest updated, 2 deleted", result.Out);
    }

    [Fact]
    public void Generate_shares_scoped_services_between_validation_and_rendering()
    {
        var root = Repo();
        var builder = new CliBuilder()
            .RegisterModel<Shelf>("models/*.yaml", "schemas/shelf.schema.json")
            .AddValidator<Book, RememberBookValidator>()
            .AddTransformation("catalogue", (_, output) =>
            {
                var book = output.Services!.GetRequiredService<ValidatedBook>();
                output.Emit("catalogue.txt", book.Render);
            });
        builder.Services.AddScoped<ValidatedBook>();

        var result = Run(builder, "generate", "--root", root);

        Assert.Equal(0, result.Code);
        Assert.Equal("Validated book: Hobbit", File.ReadAllText(Path.Combine(root, "catalogue.txt")));
    }

    [Fact]
    public void Generate_injects_shared_scoped_services_into_typed_transformations_and_formatters_in_registration_order()
    {
        var root = Repo();
        var builder = new CliBuilder()
            .RegisterModel<Shelf>("models/*.yaml", "schemas/shelf.schema.json")
            .AddValidator<Book, RememberBookValidator>()
            .AddTransformation("prepare-catalogue", (_, output) => output.Services!.GetRequiredService<ValidatedBook>().Name += " (prepared)")
            .AddTransformation<CatalogueTransformation>()
            .AddFormatter(new AppendFormatter(" | before"))
            .AddFormatter<CatalogueFormatter>()
            .AddFormatter(new AppendFormatter(" | after"));
        builder.Services.AddScoped<ValidatedBook>();

        var result = Run(builder, "generate", "--root", root);

        Assert.Equal(0, result.Code);
        Assert.Equal(
            "Validated book: Hobbit (prepared) | before | formatted: Hobbit (prepared) | after",
            File.ReadAllText(Path.Combine(root, "catalogue.txt"))
        );
    }

    [Theory]
    [InlineData("generate")]
    [InlineData("generate", "--dry-run")]
    [InlineData("check")]
    public void Formatter_constructor_failure_blocks_generation_with_formatter_diagnostic(params string[] command)
    {
        var root = Repo();
        var before = Snapshot(root);
        var builder = new CliBuilder()
            .AddTransformation("catalogue", (_, output) => output.Emit("catalogue.txt", "candidate"))
            .AddFormatter<FailingFormatter>(FormatterStage.BeforeMerge);

        var result = Run(builder, [.. command, "--root", root]);

        Assert.Equal(1, result.Code);
        Assert.Contains("GEN017", result.Err);
        Assert.Contains("catalogue.txt", result.Err);
        Assert.Contains("BeforeMerge formatter 'FailingFormatter' failed: Formatter configuration is unavailable.", result.Err);
        Assert.DoesNotContain("CLI003", result.Err);
        Assert.Equal(before, Snapshot(root));
    }

    [Fact]
    public void Apply_failure_does_not_print_uncompleted_changes_as_success()
    {
        var root = Repo();
        var builder = new CliBuilder()
            .UsePaths(new(Manifest) { ProtectedPaths = ["output/.modelwright-*.tmp"] })
            .AddTransformation("books", (_, output) => output.Emit("output/book.txt", "candidate"));

        var result = Run(builder, "generate", "--root", root);

        Assert.Equal(1, result.Code);
        Assert.Contains("GEN011", result.Err);
        Assert.Contains("protected input", result.Err);
        Assert.Empty(result.Out);
        Assert.False(File.Exists(Path.Combine(root, "output/book.txt")));
        Assert.False(File.Exists(Path.Combine(root, Manifest)));
    }

    [Fact]
    public void A_move_is_not_reported_as_a_stale_deletion()
    {
        var root = Repo();
        var path = "old.txt";
        var builder = new CliBuilder().AddTransformation("books", (_, output) => output.Emit(path, "book", stableId: "book"));
        Assert.Equal(0, Run(builder, "generate", "--root", root).Code);
        path = "new.txt";

        var result = Run(builder, "generate", "--dry-run", "--root", root);

        Assert.Equal(0, result.Code);
        Assert.Contains("move old.txt -> new.txt", result.Out);
        Assert.Contains("1 moved, 0 unchanged", result.Out);
        Assert.Contains("1 deleted", result.Out);
        Assert.DoesNotContain("stale", result.Out);
    }

    [Fact]
    public void Dry_run_and_check_never_write_and_check_fails_only_when_out_of_date()
    {
        var root = Repo();
        var empty = Snapshot(root);

        var dry = Run(Builder(), "generate", "--dry-run", "--root", root);
        Assert.Equal(0, dry.Code);
        Assert.Contains("create out/Hobbit.txt", dry.Out);
        Assert.DoesNotContain(Secret, dry.Out + dry.Err);
        Assert.Equal(empty, Snapshot(root));

        var stale = Run(Builder(), "check", "--root", root);
        Assert.Equal(1, stale.Code);
        Assert.Contains("GEN009", stale.Err);
        Assert.Contains("out/Hobbit.txt", stale.Err);
        Assert.Equal(empty, Snapshot(root));

        Assert.Equal(0, Run(Builder(), "generate", "--root", root).Code);
        var generated = Snapshot(root);
        var fresh = Run(Builder(), "check", "--root", root);
        Assert.Equal(0, fresh.Code);
        Assert.Empty(fresh.Err);
        Assert.Equal(0, Run(Builder(), "generate", "--dry-run", "--root", root).Code);
        Assert.Equal(generated, Snapshot(root));
    }

    [Fact]
    public void Model_change_without_generation_passes_validation_but_fails_check()
    {
        var root = Repo();
        Assert.Equal(0, Run(Builder(), "generate", "--root", root).Code);
        File.WriteAllText(Path.Combine(root, "models/shelf.yaml"), "title: Hobbit\nbooks:\n  - name: Hobbit\n  - name: Silmarillion\n");
        File.WriteAllText(Path.Combine(root, "models/other.yaml"), "title: Other\n");

        Assert.Equal(0, Run(Builder(), "validate", "--root", root).Code);
        Assert.Equal(1, Run(Builder(), "check", "--root", root).Code);
    }

    [Fact]
    public void Validate_files_neither_parses_models_nor_renders()
    {
        var root = Repo();
        Assert.Equal(0, Run(Builder(), "generate", "--root", root).Code);
        renders = validations = 0;
        File.WriteAllText(Path.Combine(root, "models/shelf.yaml"), "title: [broken\n");
        var before = Snapshot(root);

        var all = Run(Builder(), "validate", "files", "--root", root);
        var one = Run(Builder(), "validate", "files", "out/Hobbit.txt", "--root", root);

        Assert.Equal(0, all.Code);
        Assert.Equal(0, one.Code);
        Assert.Empty(all.Err + one.Err);
        Assert.Equal((0, 0), (renders, validations));
        Assert.Equal(before, Snapshot(root));
    }

    [Fact]
    public void Validate_files_reports_ownership_problems_and_unowned_selections()
    {
        var root = Repo();
        Assert.Equal(0, Run(Builder(), "validate", "files", "--root", root).Code);
        Assert.Equal(0, Run(Builder(), "generate", "--root", root).Code);
        File.WriteAllText(Path.Combine(root, "unowned.txt"), "mine");
        File.WriteAllText(Path.Combine(root, "out/Hobbit.txt"), "edited");

        var all = Run(Builder(), "validate", "files", "--root", root);
        Assert.Equal(1, all.Code);
        Assert.Contains("out/Hobbit.txt: error GEN001", all.Err);
        Assert.Equal($"validate files: 0 warnings, 1 errors{Environment.NewLine}", all.Out);

        var one = Run(Builder(), "validate", "files", "out/Hobbit.txt", "--root", root);
        Assert.Equal(1, one.Code);
        Assert.Equal($"validate files out/Hobbit.txt: 0 warnings, 1 errors{Environment.NewLine}", one.Out);
        var unowned = Run(Builder(), "validate", "files", "unowned.txt", "--root", root);
        Assert.Equal(0, unowned.Code);
        Assert.Contains("unowned.txt", unowned.Out);
        Assert.Contains("not owned", unowned.Out);
        Assert.Equal(1, Run(Builder(), "validate", "files", "../escape.txt", "--root", root).Code);
        File.Delete(Path.Combine(root, "custom/Hobbit.txt"));
        Assert.Contains("GEN006", Run(Builder(), "validate", "files", "--root", root).Err);
    }

    [Fact]
    public void Validate_files_checks_an_owned_file_selected_with_different_casing()
    {
        var root = Repo();
        Assert.Equal(0, Run(Builder(), "generate", "--root", root).Code);
        File.WriteAllText(Path.Combine(root, "out/Hobbit.txt"), "edited");
        if (!File.Exists(Path.Combine(root, "OUT/HOBBIT.TXT")))
            return; // On a case-sensitive filesystem the alias names a different file, so there is nothing to resolve.

        var selected = Run(Builder(), "validate", "files", "OUT/HOBBIT.TXT", "--root", root);

        Assert.Equal(1, selected.Code);
        Assert.Contains("out/Hobbit.txt: error GEN001", selected.Err);
        Assert.DoesNotContain("not owned", selected.Out);
    }

    [Fact]
    public void Validate_models_ignores_ownership_problems_but_validate_reports_both()
    {
        var root = Repo();
        Assert.Equal(0, Run(Builder(), "generate", "--root", root).Code);
        File.WriteAllText(Path.Combine(root, "out/Hobbit.txt"), "edited");

        var models = Run(Builder(), "validate", "models", "--root", root);
        Assert.Equal(0, models.Code);
        Assert.Equal($"validate models: 1 documents, 2 elements, 0 warnings, 0 errors{Environment.NewLine}", models.Out);
        var both = Run(Builder(), "validate", "--root", root);
        Assert.Equal(1, both.Code);
        Assert.Contains("GEN001", both.Err);
        Assert.Contains("1 documents, 2 elements", both.Out);

        File.WriteAllText(Path.Combine(root, "models/shelf.yaml"), "title: T\nbooks:\n  - name: A\n    next: Missing\n");
        var modelError = Run(Builder(), "validate", "--root", root);
        Assert.Equal(1, modelError.Code);
        Assert.Contains("MOD001", modelError.Err);
        Assert.Contains("GEN001", modelError.Err);
    }

    [Fact]
    public void Generate_is_blocked_by_ownership_or_model_errors_and_writes_nothing()
    {
        var root = Repo();
        Assert.Equal(0, Run(Builder(), "generate", "--root", root).Code);
        File.WriteAllText(Path.Combine(root, "out/Hobbit.txt"), "edited");
        File.WriteAllText(Path.Combine(root, "models/shelf.yaml"), "title: Hobbit\nbooks:\n  - name: Changed\n");
        var before = Snapshot(root);
        renders = 0;

        var blocked = Run(Builder(), "generate", "--root", root);
        Assert.Equal(1, blocked.Code);
        Assert.Contains("GEN001", blocked.Err);
        Assert.Equal(before, Snapshot(root));
        Assert.Equal(1, Run(Builder(), "check", "--root", root).Code);

        File.WriteAllText(Path.Combine(root, "models/shelf.yaml"), "title: Hobbit\nunknown: 1\n");
        before = Snapshot(root);
        renders = 0;
        Assert.Equal(1, Run(Builder(), "generate", "--root", root).Code);
        Assert.Equal(0, renders);
        Assert.Equal(before, Snapshot(root));
    }

    [Fact]
    public void Warnings_are_summarised_and_generate_errors_are_diagnostic_only()
    {
        var root = Repo();
        var builder = Builder().AddValidator<Book, WarningValidator>();

        var result = Run(builder, "generate", "--root", root);

        Assert.Equal(0, result.Code);
        Assert.Contains("warning WARN001", result.Err);
        Assert.Contains("1 warnings, 0 errors", result.Out);
        Assert.Equal(0, Run(builder, "check", "--root", root).Code);
        Assert.Equal(0, Run(builder, "validate", "--root", root).Code);

        File.WriteAllText(Path.Combine(root, "out/Hobbit.txt"), "edited");
        var failed = Run(builder, "generate", "--root", root);
        Assert.Equal(1, failed.Code);
        Assert.Contains("error GEN001", failed.Err);
        Assert.Empty(failed.Out);
    }

    [Fact]
    public void Schema_records_ownership_without_touching_application_outputs_or_their_manifest_entries()
    {
        var root = Repo();
        Assert.Equal(0, Run(Builder(), "generate", "--root", root).Code);
        File.WriteAllText(Path.Combine(root, "out/Hobbit.txt"), "edited");
        File.Delete(Path.Combine(root, "schemas/shelf.schema.json"));
        var manifest = ReadEntries(root).OrderBy(path => path, StringComparer.Ordinal).ToArray();

        var result = Run(Builder(), "schema", "--root", root);

        Assert.Equal(0, result.Code);
        Assert.Equal("schema: 1 schemas, 1 written, 0 unchanged, 0 errors", result.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)[^1]);
        Assert.Equal("edited", File.ReadAllText(Path.Combine(root, "out/Hobbit.txt")));
        Assert.Equal(manifest, ReadEntries(root).OrderBy(path => path, StringComparer.Ordinal).ToArray());

        File.Delete(Path.Combine(root, Manifest));
        Assert.Equal(0, Run(Builder(), "schema", "--root", root).Code);
        Assert.Equal(["schemas/shelf.schema.json"], ReadEntries(root));
    }

    [Fact]
    public void Schema_staging_conflict_is_reported_before_any_write()
    {
        var root = Repo();
        var builder = new CliBuilder()
            .RegisterModel<Book>("books/*.yaml", "a/book.schema.json")
            .RegisterModel<Shelf>("shelves/*.yaml", "b/shelf.schema.json")
            .UsePaths(new(Manifest) { ProtectedPaths = ["b/.modelwright-*.tmp"] });

        var result = Run(builder, "schema", "--root", root);

        Assert.Equal(1, result.Code);
        Assert.Contains("GEN011", result.Err);
        Assert.Empty(result.Out);
        Assert.False(File.Exists(Path.Combine(root, "a/book.schema.json")));
        Assert.False(File.Exists(Path.Combine(root, "b/shelf.schema.json")));
        Assert.False(File.Exists(Path.Combine(root, Manifest)));
    }

    private static string[] ReadEntries(string root)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, Manifest)));
        return document.RootElement.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("path").GetString()!).ToArray();
    }

    public sealed class Shelf
    {
        [ModelIdentifier]
        public required string Title { get; init; }
        public IReadOnlyList<Book> Books { get; init; } = [];
    }

    public sealed class Book
    {
        [ModelIdentifier]
        public required string Name { get; init; }
        public ModelReference<Book>? Next { get; init; }
    }

    private sealed class ValidatedBook : IDisposable
    {
        public string? Name { get; set; }
        private bool disposed;

        public string Render()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return $"Validated book: {Name}";
        }

        public void Dispose() => disposed = true;
    }

    private sealed class RememberBookValidator(ValidatedBook book) : IModelValidator<Book>
    {
        public void Validate(Book element, ValidationContext context) => book.Name = element.Name;
    }

    private sealed class CatalogueTransformation(ValidatedBook book) : IGenerationTransformation
    {
        public void Emit(WorkspaceSnapshot workspace, GenerationEmissionContext context) => context.Emit("catalogue.txt", book.Render());
    }

    private sealed class CatalogueFormatter(ValidatedBook book) : IGenerationFormatter
    {
        public ValueTask<string> FormatAsync(string text, GenerationFormattingContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult($"{text} | formatted: {book.Name}");
    }

    private sealed class AppendFormatter(string suffix) : IGenerationFormatter
    {
        public ValueTask<string> FormatAsync(string text, GenerationFormattingContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(text + suffix);
    }

    private sealed class FailingFormatter : IGenerationFormatter
    {
        public FailingFormatter() => throw new InvalidOperationException("Formatter configuration is unavailable.");

        public ValueTask<string> FormatAsync(string text, GenerationFormattingContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class CountingValidator(CliCommandTests tests) : IModelValidator<Book>
    {
        public void Validate(Book element, ValidationContext context) => tests.validations++;
    }

    private sealed class WarningValidator : IModelValidator<Book>
    {
        public void Validate(Book element, ValidationContext context) => context.Warning(element, "WARN001", "Odd book.", element.Name);
    }
}
