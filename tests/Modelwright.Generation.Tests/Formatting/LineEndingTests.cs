using Modelwright.Core;
using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class LineEndingTests : IDisposable
{
    private const string Manifest = ".modelwright/manifest.json";
    private const string Schema = "schema.json";
    private const string Output = "output.txt";
    private const string Scaffold = "scaffold.txt";
    private static readonly ProtectedRegionMarkers Markers = new();
    private readonly string root = Directory.CreateTempSubdirectory("modelwright-line-endings-").FullName;
    private readonly WorkspaceSnapshot workspace = new WorkspaceBuilder().Build();
    private readonly GenerationPathOptions options = new(Manifest) { SchemaPaths = [Schema] };

    [Theory]
    [InlineData(GenerationLineEnding.Lf)]
    [InlineData(GenerationLineEnding.CrLf)]
    [InlineData(GenerationLineEnding.Auto)]
    public void WritesOutputsSchemasAndNewScaffoldsInTheSelectedStyle(GenerationLineEnding style)
    {
        var engine = CreateEngine();
        if (style != GenerationLineEnding.Auto)
            engine.LineEnding = style;

        var newline = style switch
        {
            GenerationLineEnding.Lf => "\n",
            GenerationLineEnding.CrLf => "\r\n",
            _ => Environment.NewLine,
        };
        Assert.Empty(engine.Plan(workspace).Apply());
        Assert.Equal($"first{newline}second{newline}third\u2028fourth{newline}last", Read(Output));
        Assert.Equal($"scaffold{newline}initial{newline}", Read(Scaffold));
        Assert.Equal($"{{{newline}  \"value\": 1{newline}}}{newline}", Read(Schema));
        var manifest = Read(Manifest);
        Assert.DoesNotContain('\r', manifest);
        Assert.EndsWith("\n", manifest);
    }

    [Theory]
    [InlineData(GenerationLineEnding.Lf, GenerationLineEnding.CrLf, "\n", "\r\n")]
    [InlineData(GenerationLineEnding.CrLf, GenerationLineEnding.Lf, "\r\n", "\n")]
    public void ChangingStyleMakesManagedFilesOutOfDateWithoutChangingOwnership(
        GenerationLineEnding before,
        GenerationLineEnding after,
        string previousNewline,
        string nextNewline
    )
    {
        var engine = CreateEngine();
        engine.LineEnding = before;
        Assert.Empty(engine.Plan(workspace).Apply());
        var manifest = File.ReadAllBytes(Absolute(Manifest));

        engine.LineEnding = after;
        var plan = engine.Plan(workspace);
        var diagnostics = plan.Check();
        Assert.Equal(2, diagnostics.Count);
        Assert.Contains(diagnostics, diagnostic => diagnostic is { Code: "GEN009", Path: Output });
        Assert.Contains(diagnostics, diagnostic => diagnostic is { Code: "GEN009", Path: Schema });
        Assert.Equal($"first{previousNewline}second{previousNewline}third\u2028fourth{previousNewline}last", Read(Output));
        Assert.Empty(plan.Apply());

        Assert.Equal($"first{nextNewline}second{nextNewline}third\u2028fourth{nextNewline}last", Read(Output));
        Assert.Equal($"scaffold{previousNewline}initial{previousNewline}", Read(Scaffold));
        Assert.Equal(manifest, File.ReadAllBytes(Absolute(Manifest)));
        Assert.True(new GenerationOwnershipValidator(options, root).ValidateOwnership().IsValid);
        Assert.Empty(engine.Plan(workspace).Check());
    }

    [Fact]
    public void SchemaOnlyPlanningAdoptsEquivalentContentAndWritesSelectedEndings()
    {
        File.WriteAllText(Absolute(Schema), "{\r\n  \"value\": 1\r}\n");
        var engine = CreateEngine();
        engine.LineEnding = GenerationLineEnding.CrLf;
        var plan = engine.PlanSchemas();

        Assert.Contains(new GenerationChange(Schema, GenerationChangeKind.Update), plan.Changes);
        Assert.Empty(plan.Apply());
        Assert.Equal("{\r\n  \"value\": 1\r\n}\r\n", Read(Schema));
        Assert.False(File.Exists(Absolute(Output)));
        Assert.False(File.Exists(Absolute(Scaffold)));
        Assert.Empty(engine.PlanSchemas().Check());
    }

    [Theory]
    [InlineData(GenerationLineEnding.Lf, "\n")]
    [InlineData(GenerationLineEnding.CrLf, "\r\n")]
    public void RewritesGeneratedLinesWithoutChangingExistingEnabledBodyEndings(GenerationLineEnding style, string newline)
    {
        var engine = new GenerationEngine(options, root) { LineEnding = GenerationLineEnding.CrLf };
        var heading = "before";
        engine.RegisterTransformation("test", (_, output) => output.Emit(Output, () => heading + "\n" + Region("default\n"), OutputMode.PreserveRegions));
        Assert.Empty(engine.Plan(workspace).Apply());
        const string customBody = "custom one\r\ncustom two\ncustom three\r";
        File.WriteAllText(Absolute(Output), "before\r\n" + Region(customBody, enabled: true, newline: "\r\n"));

        heading = "after";
        engine.LineEnding = style;
        Assert.Empty(engine.Plan(workspace).Apply());

        Assert.Equal("after" + newline + Region(customBody, enabled: true, newline), Read(Output));
        Assert.Empty(engine.Plan(workspace).Check());
    }

    [Fact]
    public void EditingOnlyAnEnabledBodyToCrLfDoesNotMakeAnLfOutputStale()
    {
        var engine = new GenerationEngine(options, root) { LineEnding = GenerationLineEnding.Lf }.RegisterTransformation("test", (_, output) =>
            output.Emit(Output, Region("default\n"), OutputMode.PreserveRegions)
        );
        Assert.Empty(engine.Plan(workspace).Apply());
        var edited = Region("  custom one\r\n\r\ncustom two  \r\n", enabled: true);
        File.WriteAllText(Absolute(Output), edited);

        var plan = engine.Plan(workspace);
        Assert.Empty(plan.Check());
        Assert.Empty(plan.Apply());
        Assert.Equal(edited, Read(Output));
    }

    [Fact]
    public void FormatsCanonicalTextBeforeWritingWithoutLosingAnEnabledRegion()
    {
        var engine = new GenerationEngine(options, root) { LineEnding = GenerationLineEnding.CrLf };
        engine
            .RegisterTransformation("test", (_, output) => output.Emit(Output, "untidy\r\n" + Region("default\r"), OutputMode.PreserveRegions))
            .RegisterFormatter(new TestFormatter(text => text.Replace("untidy\n", "formatted\r", StringComparison.Ordinal)), FormatterStage.BeforeMerge)
            .RegisterFormatter(
                new TestFormatter(text =>
                    text.Replace("formatted\n", "final\r\n", StringComparison.Ordinal)
                        .Replace("custom one\ncustom two\n", "custom one\r\ncustom two!\r", StringComparison.Ordinal)
                )
            );
        Assert.Empty(engine.Plan(workspace).Apply());
        Assert.Equal($"final\r\n{Markers.Open("body", false)}\r\ndefault\r\n{Markers.Close("body")}\r\n", Read(Output));
        var manifest = File.ReadAllBytes(Absolute(Manifest));

        File.WriteAllText(Absolute(Output), "final\r\n" + Region("custom one\rcustom two\n", enabled: true));
        engine.LineEnding = GenerationLineEnding.Lf;
        Assert.Empty(engine.Plan(workspace).Apply());

        Assert.Equal("final\n" + Region("custom one\ncustom two!\n", enabled: true), Read(Output));
        Assert.Equal(manifest, File.ReadAllBytes(Absolute(Manifest)));
        Assert.Empty(engine.Plan(workspace).Check());
    }

    private GenerationEngine CreateEngine() =>
        new GenerationEngine(options, root)
            .RegisterTransformation("test", (_, output) =>
            {
                output.Emit(Output, "first\r\nsecond\rthird\u2028fourth\nlast");
                output.Emit(Scaffold, "scaffold\rinitial\n", OutputMode.CreateOnly);
            })
            .RegisterSchema(Schema, "{\r\n  \"value\": 1\r}\n");

    private static string Region(string body, bool enabled = false, string newline = "\n") =>
        $"{Markers.Open("body", enabled)}{newline}{body}{Markers.Close("body")}{newline}";

    private string Read(string path) => File.ReadAllText(Absolute(path));

    private string Absolute(string path) => Path.Combine(root, path);

    public void Dispose() => Directory.Delete(root, recursive: true);

    private sealed class TestFormatter(Func<string, string> format) : IGenerationFormatter
    {
        public ValueTask<string> FormatAsync(string text, GenerationFormattingContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(format(text));
    }
}
