using Modelwright.Core;
using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class GenerationOwnershipValidatorTests : IDisposable
{
    private const string Manifest = ".modelwright/manifest.json";
    private const string Output = "generated/output.txt";
    private readonly string root = Directory.CreateTempSubdirectory("modelwright-ownership-").FullName;

    [Fact]
    public void EnabledBodyEditsAndModelChangesDoNotAffectOwnershipOrWriteFiles()
    {
        const string modelPath = "model.yaml";
        var options = new GenerationPathOptions(Manifest) { ModelPatterns = ["*.yaml"] };
        File.WriteAllText(Absolute(modelPath), "name: original\n");
        Generate(options, output => output.Emit(Output, "before\n" + Region("default\n") + "after\n", OutputMode.PreserveRegions));
        File.WriteAllText(Absolute(Output), "before\r\n" + Region("custom\r\n", enabled: true) + "after\r\n");
        File.WriteAllText(Absolute(modelPath), "not even valid: [yaml\n");
        var paths = new[] { Absolute(Manifest), Absolute(Output), Absolute(modelPath) };
        foreach (var path in paths)
            File.SetLastWriteTimeUtc(path, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var before = paths.Select(path => (File.ReadAllText(path), File.GetLastWriteTimeUtc(path))).ToArray();

        var validator = new GenerationOwnershipValidator(options, defaultRoot: root);
        var workspace = validator.ValidateOwnership();
        var selected = validator.ValidateOwnership(file: Output);

        Assert.True(workspace.IsValid);
        Assert.Empty(workspace.Diagnostics);
        Assert.Equal(workspace.Diagnostics, selected.Diagnostics);
        Assert.Null(selected.UnownedPath);
        Assert.Equal(before, paths.Select(path => (File.ReadAllText(path), File.GetLastWriteTimeUtc(path))));
        Assert.Equal(paths.Order(StringComparer.Ordinal), Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void WorkspaceReportsEachInvalidFileAndSelectionReportsOnlyThatFile()
    {
        var options = new GenerationPathOptions(Manifest);
        Generate(options, output =>
        {
            output.Emit("missing.txt", "default");
            output.Emit("structure.txt", "default");
            output.Emit("malformed.txt", Region("default\n"), OutputMode.PreserveRegions);
            output.Emit("disabled.txt", Region("default\n"), OutputMode.PreserveRegions);
        });
        File.Delete(Absolute("missing.txt"));
        File.WriteAllText(Absolute("structure.txt"), "edited");
        File.WriteAllText(Absolute("malformed.txt"), "// <protected id=\"body\" enabled=\"invalid\">\n");
        File.WriteAllText(Absolute("disabled.txt"), Region("edited\n"));
        var validator = new GenerationOwnershipValidator(options, root);

        var workspace = validator.ValidateOwnership();

        Assert.False(workspace.IsValid);
        Assert.Equal(
            [("disabled.txt", "GEN002", "body"), ("malformed.txt", "GEN003", null), ("missing.txt", "GEN006", null), ("structure.txt", "GEN001", null)],
            workspace.Diagnostics.Select(error => (error.Path, error.Code, error.Identifier))
        );
        foreach (var error in workspace.Diagnostics)
        {
            var selected = validator.ValidateOwnership(file: error.Path);
            Assert.Equal(DiagnosticSeverity.Error, error.Severity);
            Assert.Equal(error, Assert.Single(selected.Diagnostics));
            Assert.Null(selected.UnownedPath);
        }
        Assert.False(File.Exists(Absolute("missing.txt")));
        Assert.Equal(Region("edited\n"), File.ReadAllText(Absolute("disabled.txt")));
    }

    [Fact]
    public void CaseAliasSelectionReportsOwnershipErrorsAgainstTheManifestPath()
    {
        var options = new GenerationPathOptions(Manifest);
        Generate(options, output => output.Emit(Output, "generated"));
        File.WriteAllText(Absolute(Output), "edited");
        if (!File.Exists(Absolute("GENERATED/Output.txt")))
            return; // On a case-sensitive filesystem the alias names a different file, so there is nothing to resolve.

        var selected = new GenerationOwnershipValidator(options, root).ValidateOwnership(file: "GENERATED/Output.txt");

        Assert.Null(selected.UnownedPath);
        var error = Assert.Single(selected.Diagnostics);
        Assert.Equal("GEN001", error.Code);
        Assert.Equal(Output, error.Path);
    }

    [Fact]
    public void MalformedMarkersAddedToAnOverwriteFileAreReported()
    {
        var options = new GenerationPathOptions(Manifest);
        Generate(options, output => output.Emit(Output, "default"));
        File.WriteAllText(Absolute(Output), "// <protected id=\"body\" enabled=\"invalid\">\n");

        var error = Assert.Single(new GenerationOwnershipValidator(options, root).ValidateOwnership().Diagnostics);

        Assert.Equal(("GEN003", DiagnosticSeverity.Error, Output), (error.Code, error.Severity, error.Path));
    }

    [Fact]
    public void AnAbsentManifestAndUnownedFilesDoNotRequireGeneration()
    {
        var validator = new GenerationOwnershipValidator(new(Manifest) { AllowedOutputs = ["generated/**"] }, root);
        File.WriteAllText(Absolute("manual.txt"), "// <protected id=\"broken\">");

        var all = validator.ValidateOwnership();
        var manual = validator.ValidateOwnership(file: "manual.txt");
        var absent = validator.ValidateOwnership(file: Output);

        Assert.True(all.IsValid);
        Assert.True(manual.IsValid);
        Assert.Equal("manual.txt", manual.UnownedPath);
        Assert.True(absent.IsValid);
        Assert.Equal(Output, absent.UnownedPath);
        Assert.False(File.Exists(Absolute(Manifest)));
    }

    [Fact]
    public void ADistinctFileDifferingOnlyByCaseIsNotTheOwnedFile()
    {
        var options = new GenerationPathOptions(Manifest);
        Generate(options, output => output.Emit(Output, "managed"));
        const string lookalike = "generated/OUTPUT.txt";
        if (!File.Exists(Absolute(lookalike)))
            File.WriteAllText(Absolute(lookalike), "user content");
        else if (!string.Equals(Directory.GetFiles(Absolute("generated"), "OUTPUT.txt").Single(), Absolute(lookalike), StringComparison.Ordinal))
            return; // The filesystem ignores case, so both spellings name the owned file.

        var result = new GenerationOwnershipValidator(options, defaultRoot: root).ValidateOwnership(file: lookalike);

        Assert.Equal(lookalike, result.UnownedPath);
    }

    [Fact]
    public void ReleasedCreateOnlyFileIsUnownedEvenWithAnExistingManifest()
    {
        var options = new GenerationPathOptions(Manifest);
        Generate(options, output => output.Emit(Output, "managed"));
        Generate(options, output => output.Emit(Output, "scaffold", OutputMode.CreateOnly));
        const string edited = "// <protected id=\"broken\">";
        File.WriteAllText(Absolute(Output), edited);
        var validator = new GenerationOwnershipValidator(options, root);

        var selected = validator.ValidateOwnership(file: Output);

        Assert.True(selected.IsValid);
        Assert.Equal(Output, selected.UnownedPath);
        Assert.True(validator.ValidateOwnership().IsValid);
        Assert.Equal(edited, File.ReadAllText(Absolute(Output)));
    }

    [Theory]
    [InlineData("not JSON")]
    [InlineData("""{"version":2,"entries":[]}""")]
    [InlineData("""{"version":1,"entries":[{ENTRY},{ENTRY}]}""")]
    [InlineData(
        """{"version":1,"entries":[{"path":"../outside.txt","mode":"overwrite","transformation":"sample","structuralHash":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"}]}"""
    )]
    [InlineData(
        """{"version":1,"entries":[{"path":"owned\\file.txt","mode":"overwrite","transformation":"sample","structuralHash":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"}]}"""
    )]
    public void InvalidManifestIsRejectedEvenWhenCheckingAnUnlistedFile(string json)
    {
        const string entry =
            """{"path":"owned.txt","mode":"overwrite","transformation":"sample","structuralHash":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"}""";
        Directory.CreateDirectory(Path.GetDirectoryName(Absolute(Manifest))!);
        File.WriteAllText(Absolute(Manifest), json.Replace("{ENTRY}", entry, StringComparison.Ordinal));
        var options = new GenerationPathOptions(Manifest);
        var validator = new GenerationOwnershipValidator(options, root);

        var all = validator.ValidateOwnership();
        var selected = validator.ValidateOwnership(file: "unlisted.txt");
        var error = Assert.Single(all.Diagnostics);

        Assert.Equal(("GEN012", DiagnosticSeverity.Error, Manifest), (error.Code, error.Severity, error.Path));
        Assert.Equal(error, Assert.Single(new GenerationEngine(options, root).Plan(new WorkspaceBuilder().Build()).Diagnostics));
        Assert.Equal(error, Assert.Single(selected.Diagnostics));
        Assert.Null(selected.UnownedPath);
    }

    [Fact]
    public void DuplicateStableIdInTheManifestIsReportedForBothWorkspaceAndFileValidation()
    {
        var options = new GenerationPathOptions(Manifest);
        Generate(options, output =>
        {
            output.Emit(Output, "first", stableId: "identity:one");
            output.Emit("generated/second.txt", "second", stableId: "identity:two");
        });
        var corrupt = File.ReadAllText(Absolute(Manifest)).Replace("identity:two", "identity:one", StringComparison.Ordinal);
        File.WriteAllText(Absolute(Manifest), corrupt);
        var validator = new GenerationOwnershipValidator(options, root);

        var all = validator.ValidateOwnership();
        var selected = validator.ValidateOwnership(file: Output);

        Assert.False(all.IsValid);
        Assert.False(selected.IsValid);
        var error = Assert.Single(all.Diagnostics);
        Assert.Equal(("GEN016", DiagnosticSeverity.Error, Manifest, "identity:one"), (error.Code, error.Severity, error.Path, error.Identifier));
        Assert.Equal(error, Assert.Single(selected.Diagnostics));
        Assert.Equal(corrupt, File.ReadAllText(Absolute(Manifest)));
    }

    [Fact]
    public void RegionBaselineIdsMustMatchTheIntactStructureEvenForEnabledRegions()
    {
        var options = new GenerationPathOptions(Manifest);
        Generate(options, output => output.Emit(Output, Region("default\n", enabled: true), OutputMode.PreserveRegions));
        var manifest = File.ReadAllText(Absolute(Manifest));
        File.WriteAllText(Absolute(Manifest), manifest.Replace("\"body\":", "\"other\":", StringComparison.Ordinal));
        var validator = new GenerationOwnershipValidator(options, root);

        var error = Assert.Single(validator.ValidateOwnership(file: Output).Diagnostics);

        Assert.Equal(("GEN012", DiagnosticSeverity.Error, Manifest), (error.Code, error.Severity, error.Path));
        Assert.Equal(error, Assert.Single(validator.ValidateOwnership().Diagnostics));
    }

    private void Generate(GenerationPathOptions options, Action<GenerationEmissionContext> emit)
    {
        var engine = new GenerationEngine(options, defaultRoot: root) { LineEnding = GenerationLineEnding.Lf }.RegisterTransformation("models", (_, output) =>
            emit(output)
        );
        Assert.Empty(engine.Plan(new WorkspaceBuilder().Build()).Apply());
    }

    private static string Region(string body, bool enabled = false) =>
        $"// <protected id=\"body\" enabled=\"{(enabled ? "true" : "false")}\">\n{body}// </protected id=\"body\">\n";

    private string Absolute(string relativePath) => Path.GetFullPath(relativePath, root);

    public void Dispose() => Directory.Delete(root, recursive: true);
}
