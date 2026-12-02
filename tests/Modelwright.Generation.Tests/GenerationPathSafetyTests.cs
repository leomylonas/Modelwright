using Xunit;

namespace Modelwright.Generation.Tests;

public sealed class GenerationPathSafetyTests : IDisposable
{
    private readonly string _sandbox = Directory
        .CreateTempSubdirectory("modelwright-paths-")
        .FullName;

    [Fact]
    public void RootUsesCommandLineThenProgrammaticDefaultThenWorkingDirectory()
    {
        var commandLine = Directory.CreateDirectory(Path.Combine(_sandbox, "cli")).FullName;
        var programmatic = Directory.CreateDirectory(Path.Combine(_sandbox, "default")).FullName;
        var cwd = Directory.GetCurrentDirectory();

        Assert.EndsWith(
            $"{Path.DirectorySeparatorChar}cli",
            GenerationRoot.Resolve(Path.GetRelativePath(cwd, commandLine), programmatic)
        );
        Assert.EndsWith(
            $"{Path.DirectorySeparatorChar}default",
            GenerationRoot.Resolve(defaultRoot: programmatic + Path.DirectorySeparatorChar)
        );
        Assert.Equal(Path.TrimEndingDirectorySeparator(cwd), GenerationRoot.Resolve());
    }

    [Theory]
    [InlineData("../elsewhere.cs")]
    [InlineData("out/../renamed.cs")]
    [InlineData(@"out\..\renamed.cs")]
    [InlineData("out/./file.cs")]
    [InlineData("out//file.cs")]
    [InlineData("/elsewhere.cs")]
    [InlineData(@"C:\elsewhere.cs")]
    [InlineData(@"C:elsewhere.cs")]
    [InlineData(@"\\server\share\elsewhere.cs")]
    [InlineData("out/file.cs:stream")]
    [InlineData("out/file.cs.")]
    [InlineData("out/ trailing-space-alias")]
    [InlineData("out/nume\u0301ro.cs")]
    [InlineData("out/CON.cs")]
    public void UnsafeDestinationsAreRejected(string path)
    {
        var policy = CreatePolicy();

        Assert.False(
            policy.TryValidate(path, GenerationDestinationKind.Output, out _, out var diagnostic)
        );
        Assert.Equal("GEN011", diagnostic!.Code);
        Assert.Equal(path, diagnostic.Path);
    }

    [Fact]
    public void AcceptedDestinationHasSeparatePersistedAndFilesystemPaths()
    {
        var policy = CreatePolicy();

        Assert.True(
            policy.TryValidate(
                @"out\nested\file.cs",
                GenerationDestinationKind.Output,
                out var path,
                out var diagnostic
            ),
            diagnostic?.Message
        );
        Assert.Equal("out/nested/file.cs", path!.RelativePath);
        Assert.Equal(
            Path.Combine(GenerationRoot.Resolve(_sandbox), "out", "nested", "file.cs"),
            path.FullPath
        );
    }

    [UnixFact]
    public void AnExplicitRootLinkIsResolvedButAReplacementDestinationLinkIsRejected()
    {
        var root = Directory.CreateDirectory(Path.Combine(_sandbox, "root")).FullName;
        var outside = Directory.CreateDirectory(Path.Combine(_sandbox, "outside")).FullName;
        var alias = Path.Combine(_sandbox, "alias");
        Directory.CreateSymbolicLink(alias, root);
        var canonicalRoot = GenerationRoot.Resolve(alias);
        Assert.EndsWith($"{Path.DirectorySeparatorChar}root", canonicalRoot);
        Assert.True(
            GenerationPathPolicy.TryCreate(
                canonicalRoot,
                new("manifest.json"),
                out var policy,
                out _
            )
        );

        Assert.True(
            policy!.TryValidate(
                "out/file.cs",
                GenerationDestinationKind.Output,
                out var planned,
                out _
            )
        );
        Directory.CreateSymbolicLink(Path.Combine(root, "out"), outside);

        Assert.False(
            policy.TryValidate(
                planned!.RelativePath,
                GenerationDestinationKind.Output,
                out _,
                out var diagnostic
            )
        );
        Assert.Equal("GEN011", diagnostic!.Code);
        File.CreateSymbolicLink(
            Path.Combine(root, "dangling.cs"),
            Path.Combine(outside, "missing.cs")
        );
        Assert.False(
            policy.TryValidate("dangling.cs", GenerationDestinationKind.Output, out _, out _)
        );
    }

    [Fact]
    public void ExistingFilesCannotBeTraversedAndDirectoriesCannotBeFileDestinations()
    {
        File.WriteAllText(Path.Combine(_sandbox, "file"), "untouched");
        Directory.CreateDirectory(Path.Combine(_sandbox, "directory"));
        var policy = CreatePolicy();

        Assert.False(
            policy.TryValidate(
                "file/child.cs",
                GenerationDestinationKind.Output,
                out _,
                out var parentError
            )
        );
        Assert.False(
            policy.TryValidate(
                "directory",
                GenerationDestinationKind.Output,
                out _,
                out var destinationError
            )
        );
        Assert.Equal("GEN011", parentError!.Code);
        Assert.Equal("GEN011", destinationError!.Code);
    }

    [Theory]
    [InlineData("models/new.model.yaml")]
    [InlineData("models/domains/new.model.yaml")]
    [InlineData("models/domains/new.model.yaml/generated.txt")]
    [InlineData("models")]
    [InlineData("fixtures/selected.txt")]
    [InlineData("GENERATOR/Metamodel/Entity.cs")]
    [InlineData("config/secrets/a.json")]
    [InlineData("assets/input.toml")]
    public void ProtectedInputsAreRejectedEvenWhenMissingAndClaimedByOldOwnership(string path)
    {
        var policy = CreatePolicy(
            new("manifest.json")
            {
                ModelPatterns = ["models/**/*.model.yaml"],
                ModelDocuments = ["fixtures/selected.txt"],
                GeneratorSourceDirectories = ["generator"],
                ProtectedPaths = ["config/secrets/?.json", "assets/input.toml"],
            }
        );

        // Stale manifest entries go through exactly the same policy as new output.
        Assert.False(
            policy.TryValidate(path, GenerationDestinationKind.Output, out _, out var diagnostic)
        );
        Assert.Equal("GEN011", diagnostic!.Code);
        Assert.True(
            policy.TryValidate("models/notes.txt", GenerationDestinationKind.Output, out _, out _)
        );
    }

    [Fact]
    public void OnlyRegisteredSchemasAndManifestBypassOutputSelectionAndNeitherBypassesInputs()
    {
        var policy = CreatePolicy(
            new(".modelwright/manifest.json")
            {
                AllowedOutputs = ["out/**"],
                SchemaPaths = ["schemas/entity.json", "models/blocked.json"],
                ModelPatterns = ["models/*.json"],
            }
        );

        Assert.True(
            policy.TryValidate("out/file.cs", GenerationDestinationKind.Output, out _, out _)
        );
        Assert.True(
            policy.TryValidate(
                "schemas/entity.json",
                GenerationDestinationKind.Schema,
                out _,
                out _
            )
        );
        Assert.True(
            policy.TryValidate(
                ".modelwright/manifest.json",
                GenerationDestinationKind.Manifest,
                out _,
                out _
            )
        );
        AssertRejected(policy, "schemas/entity.json", GenerationDestinationKind.Output);
        AssertRejected(policy, "schemas", GenerationDestinationKind.Output);
        AssertRejected(policy, "schemas/unregistered.json", GenerationDestinationKind.Schema);
        AssertRejected(policy, "models/blocked.json", GenerationDestinationKind.Schema);
        AssertRejected(policy, ".modelwright/manifest.json", GenerationDestinationKind.Output);
        AssertRejected(policy, "elsewhere/file.cs", GenerationDestinationKind.Output);
        AssertRejected(
            CreatePolicy(new("models/manifest.json") { ModelPatterns = ["models/*.json"] }),
            "models/manifest.json",
            GenerationDestinationKind.Manifest
        );
    }

    [Theory]
    [InlineData("out/File.cs", "out/file.cs")]
    [InlineData("out", "out/nested/file.cs")]
    [InlineData("Out/first.cs", "out/second.cs")]
    public void ConflictingDestinationsAreRejectedBeforeTheyExistRegardlessOfOrder(
        string first,
        string second
    )
    {
        var policy = CreatePolicy();
        Assert.True(policy.TryValidate(first, GenerationDestinationKind.Output, out var a, out _));
        Assert.True(policy.TryValidate(second, GenerationDestinationKind.Output, out var b, out _));

        Assert.Equal("GEN011", GenerationPathPolicy.ValidateDistinct([a!, b!])!.Code);
        Assert.Equal("GEN011", GenerationPathPolicy.ValidateDistinct([b!, a!])!.Code);
    }

    [Fact]
    public void SharedDirectoriesAreValidButAnIdenticalOutputIsADuplicate()
    {
        var policy = CreatePolicy();
        Assert.True(
            policy.TryValidate("out/a.cs", GenerationDestinationKind.Output, out var a, out _)
        );
        Assert.True(
            policy.TryValidate("out/b.cs", GenerationDestinationKind.Output, out var b, out _)
        );

        Assert.Null(GenerationPathPolicy.ValidateDistinct([a!, b!]));
        Assert.Equal("GEN007", GenerationPathPolicy.ValidateDistinct([a!, a!])!.Code);
    }

    [Fact]
    public void DifferentSpellingsOfOneCanonicalPathAreADuplicateReportedAtTheCanonicalPath()
    {
        var policy = CreatePolicy();
        Assert.True(
            policy.TryValidate(@"out\file.cs", GenerationDestinationKind.Output, out var a, out _)
        );
        Assert.True(
            policy.TryValidate("out/file.cs", GenerationDestinationKind.Output, out var b, out _)
        );

        var diagnostic = GenerationPathPolicy.ValidateDistinct([a!, b!])!;
        Assert.Equal(("GEN007", "out/file.cs"), (diagnostic.Code, diagnostic.Path));
    }

    [Fact]
    public void ExistingAlternateCaseSpellingIsRejectedWhenTheFilesystemResolvesIt()
    {
        File.WriteAllText(Path.Combine(_sandbox, "File.cs"), "existing");
        var policy = CreatePolicy();
        if (File.Exists(Path.Combine(_sandbox, "file.cs")))
            AssertRejected(policy, "file.cs", GenerationDestinationKind.Output);
        else
            Assert.True(
                policy.TryValidate("file.cs", GenerationDestinationKind.Output, out _, out _)
            );
    }

    private static void AssertRejected(
        GenerationPathPolicy policy,
        string path,
        GenerationDestinationKind kind
    )
    {
        Assert.False(policy.TryValidate(path, kind, out _, out var diagnostic));
        Assert.Equal("GEN011", diagnostic!.Code);
    }

    private GenerationPathPolicy CreatePolicy(GenerationPathOptions? options = null)
    {
        Assert.True(
            GenerationPathPolicy.TryCreate(
                GenerationRoot.Resolve(_sandbox),
                options ?? new(".modelwright/manifest.json"),
                out var policy,
                out var diagnostic
            ),
            diagnostic?.Message
        );
        return policy!;
    }

    public void Dispose() => Directory.Delete(_sandbox, recursive: true);

    private sealed class UnixFactAttribute : FactAttribute
    {
        public UnixFactAttribute()
        {
            if (OperatingSystem.IsWindows())
                Skip = "Creating symbolic links on Windows requires privilege or developer mode.";
        }
    }
}
