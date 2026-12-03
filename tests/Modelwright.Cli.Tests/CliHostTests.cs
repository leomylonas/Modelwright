using Microsoft.Extensions.DependencyInjection;
using Modelwright.Core;
using Xunit;

namespace Modelwright.Cli.Tests;

public sealed class CliHostTests : IDisposable
{
    private readonly string temp = Directory.CreateTempSubdirectory("modelwright-cli-").FullName;

    public void Dispose() => Directory.Delete(temp, recursive: true);

    private string Repo(string name = "repo", string title = "Hobbit")
    {
        var root = Path.Combine(temp, name);
        Directory.CreateDirectory(Path.Combine(root, "models"));
        File.WriteAllText(Path.Combine(root, "models/shelf.yaml"), $"title: {title}\nbooks:\n  - name: {title}\n");
        return root;
    }

    private static CliBuilder Builder() => new CliBuilder().RegisterModel<Shelf>("models/*.yaml", "schemas/shelf.schema.json");

    private static (int Code, string Out, string Err) Run(CliHost host, params string[] args)
    {
        using StringWriter output = new(),
            error = new();
        var code = host.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Unregistered_commands_extra_arguments_and_misplaced_options_are_usage_errors()
    {
        var host = Builder().Build();

        foreach (var args in new string[][] { ["validate", "models", "extra"], ["generate", "now"], ["check", "--dry-run"], ["validate", "files", "a", "b"] })
            Assert.Equal(2, Run(host, args).Code);
        var dryRun = Run(host, "validate", "models", "--dry-run");
        Assert.Equal(2, dryRun.Code);
        Assert.Contains("Option --dry-run applies only to the generate command.", dryRun.Err);
    }

    [Theory]
    [InlineData("requires a value: auto, lf, or crlf", "--line-ending")]
    [InlineData("requires a value: auto, lf, or crlf", "--line-ending=")]
    [InlineData("requires a value: auto, lf, or crlf", "--line-ending", "--dry-run")]
    [InlineData("native", "--line-ending", "native")]
    [InlineData("LF", "--line-ending=LF")]
    [InlineData("more than once", "--line-ending", "lf", "--line-ending=crlf")]
    public void Bad_line_ending_options_report_usage_errors(string message, params string[] options)
    {
        var result = Run(Builder().Build(), ["generate", .. options, "--root", Repo()]);

        Assert.Equal(2, result.Code);
        Assert.Contains("--line-ending", result.Err);
        Assert.Contains(message, result.Err);
        Assert.Empty(result.Out);
    }

    [Fact]
    public void Validation_does_not_accept_line_ending_options_or_read_the_root_config()
    {
        var root = Repo();
        File.WriteAllText(Path.Combine(root, ".modelwright.json"), "invalid");
        var host = Builder().UseDefaultRoot(root).Build();

        Assert.Equal(0, Run(host, "validate").Code);
        var result = Run(host, "validate", "--line-ending=lf");
        Assert.Equal(2, result.Code);
        Assert.Contains("Option --line-ending applies only to schema, check and generate.", result.Err);
    }

    [Fact]
    public void Help_succeeds_without_prompting_and_usage_errors_exit_two()
    {
        var host = Builder().Build();

        var help = Run(host, "--help");
        Assert.Equal(0, help.Code);
        Assert.Empty(help.Err);
        const string expectedHelp = """
            Usage: <executable> <command> [options]

            Commands:
              schema                 Write registered JSON schemas whose content changed.
              validate               Validate models, then file ownership. Writes nothing.
              validate models        Load, resolve and validate models. Writes nothing.
              validate files [path]  Validate manifest ownership of all managed files, or one file. Writes nothing.
              check                  Plan generation and fail if any generated file or the manifest would change. Writes nothing.
              generate               Plan and apply generation, writing changed files only.
              generate --dry-run     Plan generation and list the operations and warnings. Writes nothing.

            Options:
              --root <path>          Repository root. Defaults to the configured root, then the working directory.
              --line-ending <value>  auto, lf, or crlf. Overrides .modelwright.json for schema, check and generate.
              -h, --help             Show this help.

            Exit codes: 0 success, 1 failure, 2 usage error.
            Summaries go to stdout; diagnostics go to stderr.
            """;
        Assert.Equal(expectedHelp + Environment.NewLine, help.Out);

        foreach (var args in new[] { Array.Empty<string>(), ["frobnicate"], ["schema", "--bogus"], ["schema", "--root"] })
        {
            var result = Run(host, args);
            Assert.Equal(2, result.Code);
            Assert.Empty(result.Out);
            Assert.Contains("--help", result.Err);
        }
    }

    [Fact]
    public void Explicit_root_overrides_default_root_and_working_directory()
    {
        var defaultRoot = Repo("default", "Wrong");
        File.WriteAllText(Path.Combine(defaultRoot, "models/shelf.yaml"), "title: Wrong\nunknown: 1\n");
        var explicitRoot = Repo("explicit");

        var host = Builder().UseDefaultRoot(defaultRoot).Build();

        Assert.Equal(0, Run(host, "validate", "models", "--root", explicitRoot).Code);
        Assert.Equal(0, Run(host, "validate", "--root=" + explicitRoot, "models").Code);
        Assert.Equal(1, Run(host, "validate", "models").Code);
    }

    [Fact]
    public void Default_root_applies_without_root_option()
    {
        var result = Run(Builder().UseDefaultRoot(Repo()).Build(), "validate", "models");

        Assert.Equal(0, result.Code);
        Assert.Contains("1 documents, 2 elements", result.Out);
    }

    [Fact]
    public void Validate_models_reports_diagnostics_on_stderr_and_writes_nothing()
    {
        var root = Repo();
        File.WriteAllText(Path.Combine(root, "models/shelf.yaml"), "title: T\nbooks:\n  - name: A\n    next: Missing\n");
        var before = Snapshot(root);

        var result = Run(Builder().Build(), "validate", "models", "--root", root);

        Assert.Equal(1, result.Code);
        Assert.Contains("models/shelf.yaml:4:11: error MOD001: ", result.Err);
        Assert.DoesNotContain("MOD001", result.Out);
        Assert.Contains("1 errors", result.Out);
        Assert.Equal(before, Snapshot(root));
    }

    [Fact]
    public void Validate_models_reports_custom_resolver_failures_at_the_reference()
    {
        var root = Repo();
        File.WriteAllText(Path.Combine(root, "models/shelf.yaml"), "title: T\nbooks:\n  - name: A\n    next: Invalid\n");
        var builder = Builder();
        builder
            .Yaml.Workspace.SetReferencePolicy<Book>(nameof(Book.Next), ReferencePolicy.Custom)
            .SetCustomReferenceResolver((_, _) => throw new FormatException("Invalid selector"));

        var result = Run(builder.Build(), "validate", "models", "--root", root);

        Assert.Equal(1, result.Code);
        Assert.Contains("models/shelf.yaml:4:11: error MOD008: ", result.Err);
        Assert.Contains("reference 'Invalid' on 'Next': FormatException: Invalid selector", result.Err);
        Assert.Contains("0 warnings, 1 errors", result.Out);
    }

    [Fact]
    public void Validate_models_exits_zero_with_warnings_only()
    {
        var builder = Builder().AddValidator<Book, WarningValidator>();

        var result = Run(builder.Build(), "validate", "models", "--root", Repo());

        Assert.Equal(0, result.Code);
        Assert.Contains("warning WARN001", result.Err);
        Assert.Contains("1 warnings, 0 errors", result.Out);
    }

    [Theory]
    [InlineData("validate", "models")]
    [InlineData("check")]
    [InlineData("generate", "--dry-run")]
    public void A_canceled_token_stops_model_loading_and_reports_cancellation(params string[] command)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using StringWriter output = new(),
            error = new();

        var code = Builder().Build().Run([.. command, "--root", Repo()], output, error, cancellation.Token);

        Assert.Equal(1, code);
        Assert.Contains("CLI002", error.ToString());
    }

    [Fact]
    public void Each_execution_creates_and_disposes_its_own_scope_for_validators()
    {
        List<string> events = [];
        var builder = Builder().AddValidator<Book, ScopedValidator>();
        builder.Services.AddScoped(_ => new Tracked(events));
        var host = builder.Build();
        var root = Repo();

        Run(host, "validate", "models", "--root", root);
        Run(host, "validate", "models", "--root", root);

        Assert.Equal(["created", "disposed", "created", "disposed"], events);
    }

    [Fact]
    public void Schema_writes_only_changed_schemas_without_loading_models_or_running_validators()
    {
        var root = Path.Combine(temp, "empty");
        Directory.CreateDirectory(root);
        List<string> events = [];
        var builder = Builder().AddWorkspaceValidator<ScopedWorkspaceValidator>();
        builder.Services.AddScoped(_ => new Tracked(events));
        var host = builder.Build();
        var schema = Path.Combine(root, "schemas/shelf.schema.json");

        var first = Run(host, "schema", "--root", root);
        Assert.Equal(0, first.Code);
        Assert.Contains("1 written", first.Out);
        Assert.Contains("\"$schema\"", File.ReadAllText(schema));
        File.SetLastWriteTimeUtc(schema, new(2001, 1, 1));

        var second = Run(host, "schema", "--root", root);
        Assert.Equal(0, second.Code);
        Assert.Contains("0 written, 1 unchanged", second.Out);
        Assert.Equal(new(2001, 1, 1), File.GetLastWriteTimeUtc(schema));

        var edited = "{\"$schema\":\"http://json-schema.org/draft-07/schema#\",\"edited\":true}";
        File.WriteAllText(schema, edited);
        var rejected = Run(host, "schema", "--root", root);
        Assert.Equal(1, rejected.Code);
        Assert.Contains("GEN001", rejected.Err);
        Assert.Equal(edited, File.ReadAllText(schema));
        Assert.Empty(events);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "schemas"), ".modelwright-*"));
    }

    [Fact]
    public void Schema_does_not_clobber_an_unrelated_file_or_a_protected_input()
    {
        var root = Repo();
        var schema = Path.Combine(root, "schemas/shelf.schema.json");
        Directory.CreateDirectory(Path.GetDirectoryName(schema)!);
        File.WriteAllText(schema, "not a schema");

        var unrelated = Run(Builder().Build(), "schema", "--root", root);
        Assert.Equal(1, unrelated.Code);
        Assert.Contains("GEN008", unrelated.Err);
        Assert.Equal("not a schema", File.ReadAllText(schema));

        var protectedInput = new CliBuilder().RegisterModel<Shelf>("models/*.yaml", "models/shelf.yaml").Build();
        var before = File.ReadAllText(Path.Combine(root, "models/shelf.yaml"));
        var result = Run(protectedInput, "schema", "--root", root);
        Assert.Equal(1, result.Code);
        Assert.Contains("GEN011", result.Err);
        Assert.Equal(before, File.ReadAllText(Path.Combine(root, "models/shelf.yaml")));
    }

    private static Dictionary<string, string> Snapshot(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllText);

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

    private sealed class WarningValidator : IModelValidator<Book>
    {
        public void Validate(Book element, ValidationContext context) => context.Warning(element, "WARN001", "Odd book.", element.Name);
    }

    private sealed class Tracked : IDisposable
    {
        private readonly List<string> events;

        public Tracked(List<string> events)
        {
            this.events = events;
            events.Add("created");
        }

        public void Dispose() => events.Add("disposed");
    }

    private sealed class ScopedValidator(Tracked tracked) : IModelValidator<Book>
    {
        public void Validate(Book element, ValidationContext context) => _ = tracked;
    }

    private sealed class ScopedWorkspaceValidator(Tracked tracked) : IWorkspaceValidator
    {
        public void Validate(ValidationContext context) => _ = tracked;
    }
}
