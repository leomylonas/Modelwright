using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using Modelwright.Core;
using Modelwright.Generation;
using Xunit;

namespace Modelwright.Cli.Tests;

public sealed class CliCommandTests : IDisposable
{
    private const string Manifest = ".modelwright/manifest.json";
    private const string Secret = "SECRET-GENERATED-BODY";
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
                    output.Emit($"custom/{shelf.Title}.txt", $"// <region id=\"x\" enabled=\"false\">\n{Secret}\n// </region>\n", GenerationMode.PreserveRegions);
                }
            });
    }

    private static (int Code, string Out, string Err) Run(CliBuilder builder, params string[] args)
    {
        using StringWriter output = new(), error = new();
        var code = builder.Build().Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private static Dictionary<string, (string Text, DateTime Time)> Snapshot(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(root, path), path => (File.ReadAllText(path), File.GetLastWriteTimeUtc(path)));

    [Fact]
    public void Generate_applies_changed_artefacts_only_and_summarises_without_generated_code()
    {
        var root = Repo();

        var first = Run(Builder(), "generate", "--root", root);

        Assert.Equal(0, first.Code);
        Assert.Contains("out/Hobbit.txt", first.Out);
        Assert.Contains(Manifest, first.Out);
        Assert.Contains("1 documents, 2 models", first.Out);
        Assert.Contains("2 artefacts (2 created, 0 updated, 0 moved, 0 unchanged), 1 schemas changed, manifest created, 0 stale deleted", first.Out);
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
        Assert.Contains("2 artefacts (0 created, 0 updated, 0 moved, 2 unchanged), 0 schemas changed, manifest unchanged, 0 stale deleted", second.Out);
        Assert.All(Snapshot(root), pair => Assert.Equal(old, pair.Value.Time));
    }

    [Fact]
    public void Summary_counts_emitted_artefacts_only_and_reports_stale_deletions_separately()
    {
        var root = Repo();
        Assert.Equal(0, Run(Builder(), "generate", "--root", root).Code);
        File.WriteAllText(Path.Combine(root, "models/shelf.yaml"), "title: Dune\nbooks:\n  - name: Dune\n");

        var result = Run(Builder(), "generate", "--dry-run", "--root", root);

        Assert.Contains("2 artefacts (2 created, 0 updated, 0 moved, 0 unchanged), 0 schemas changed, manifest updated, 2 stale deleted", result.Out);
    }

    [Fact]
    public void Dry_run_and_check_never_write_and_check_fails_only_when_stale()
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

        Assert.Equal(1, Run(Builder(), "validate", "files", "out/Hobbit.txt", "--root", root).Code);
        var unowned = Run(Builder(), "validate", "files", "unowned.txt", "--root", root);
        Assert.Equal(0, unowned.Code);
        Assert.Contains("unowned.txt", unowned.Out);
        Assert.Contains("not owned", unowned.Out);
        Assert.Equal(1, Run(Builder(), "validate", "files", "../escape.txt", "--root", root).Code);
        File.Delete(Path.Combine(root, "custom/Hobbit.txt"));
        Assert.Contains("GEN006", Run(Builder(), "validate", "files", "--root", root).Err);
    }

    [Fact]
    public void Validate_models_ignores_ownership_problems_but_validate_reports_both()
    {
        var root = Repo();
        Assert.Equal(0, Run(Builder(), "generate", "--root", root).Code);
        File.WriteAllText(Path.Combine(root, "out/Hobbit.txt"), "edited");

        Assert.Equal(0, Run(Builder(), "validate", "models", "--root", root).Code);
        var both = Run(Builder(), "validate", "--root", root);
        Assert.Equal(1, both.Code);
        Assert.Contains("GEN001", both.Err);
        Assert.Contains("1 documents, 2 models", both.Out);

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
    public void Warnings_exit_zero_and_errors_exit_nonzero_with_counts()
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
        Assert.Contains("1 errors", Run(builder, "generate", "--root", root).Out);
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
        Assert.Contains("1 written", result.Out);
        Assert.Equal("edited", File.ReadAllText(Path.Combine(root, "out/Hobbit.txt")));
        Assert.Equal(manifest, ReadEntries(root).OrderBy(path => path, StringComparer.Ordinal).ToArray());

        File.Delete(Path.Combine(root, Manifest));
        Assert.Equal(0, Run(Builder(), "schema", "--root", root).Code);
        Assert.Equal(["schemas/shelf.schema.json"], ReadEntries(root));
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

    private sealed class CountingValidator(CliCommandTests tests) : IModelValidator<Book>
    {
        public void Validate(Book element, ValidationContext context) => tests.validations++;
    }

    private sealed class WarningValidator : IModelValidator<Book>
    {
        public void Validate(Book element, ValidationContext context) => context.Warning(element, "WARN001", "Odd book.", element.Name);
    }
}
