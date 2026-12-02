using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace KitchenSink.Tests;

/// <summary>
/// Acceptance for the release packages: the four packages are packed as a consumer would get them, then the kitchen-sink example is restored from a local feed of those packages.
/// Set <c>MODELWRIGHT_PACKAGE_FEED</c> to a directory of already built packages (the release workflow points it at the release assets) to test those instead of packing from source.
/// </summary>
public sealed class PackageConsumptionTests
{
    private static readonly string[] PackageIds =
    [
        "Modelwright.Core",
        "Modelwright.Yaml",
        "Modelwright.Generation",
        "Modelwright.Cli",
    ];

    private static readonly Lazy<string> Feed = new(CreateFeed);

    [Fact]
    public void All_packages_share_one_version_and_carry_source_links_and_symbols()
    {
        var feed = Feed.Value;
        var versions = new HashSet<string>();

        foreach (var id in PackageIds)
        {
            var nupkg = Directory
                .EnumerateFiles(feed, $"{id}.*.nupkg")
                .Single(path => !path.EndsWith(".symbols.nupkg", StringComparison.Ordinal));
            var metadata = Nuspec(nupkg);
            var ns = metadata.Name.Namespace;
            string Value(string name) => metadata.Element(ns + name)?.Value ?? "";

            Assert.Equal(id, Value("id"));
            versions.Add(Value("version"));
            Assert.Equal("MIT", metadata.Element(ns + "license")?.Value);
            Assert.Equal("https://github.com/leomylonas/Modelwright", Value("projectUrl"));
            Assert.Equal("README.md", Value("readme"));
            Assert.NotEqual("", Value("authors"));
            Assert.NotEqual("", Value("description"));

            var repository = metadata.Element(ns + "repository")!;
            Assert.Equal("git", repository.Attribute("type")?.Value);
            Assert.Equal(
                "https://github.com/leomylonas/Modelwright",
                repository.Attribute("url")?.Value
            );
            Assert.Matches("^[0-9a-f]{40}$", repository.Attribute("commit")?.Value ?? "");

            foreach (
                var dependency in metadata
                    .Descendants(ns + "dependency")
                    .Where(d =>
                        d.Attribute("id")!
                            .Value.StartsWith("Modelwright.", StringComparison.Ordinal)
                    )
            )
                Assert.Equal(Value("version"), dependency.Attribute("version")?.Value);

            var symbols = Path.ChangeExtension(nupkg, ".snupkg");
            Assert.True(
                File.Exists(symbols),
                $"{Path.GetFileName(symbols)} is missing: symbol packages are part of the release."
            );
            using var archive = ZipFile.OpenRead(symbols);
            var pdb = archive.Entries.Single(entry =>
                entry.FullName.EndsWith($"{id}.pdb", StringComparison.Ordinal)
            );
            using var stream = pdb.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            Assert.Contains(
                "raw.githubusercontent.com/leomylonas/Modelwright",
                Encoding.UTF8.GetString(memory.ToArray())
            );
        }

        Assert.Single(versions);
    }

    [Fact]
    public void Kitchen_sink_restores_builds_and_checks_from_a_local_feed_of_the_packages()
    {
        var feed = Feed.Value;
        var version = Nuspec(
                Directory
                    .EnumerateFiles(feed, "Modelwright.Cli.*.nupkg")
                    .First(path => !path.EndsWith(".symbols.nupkg", StringComparison.Ordinal))
            )
            .Element(
                XNamespace.Get("http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd")
                    + "version"
            )!
            .Value;

        using var copy = new ExampleCopy();
        var project = copy.Path_("KitchenSink.Generator/KitchenSink.Generator.csproj");
        var text = File.ReadAllText(project);
        var reference = Regex.Match(
            text,
            @"<ProjectReference Include=""[^""]*Modelwright\.Cli\.csproj"" />"
        );
        Assert.True(
            reference.Success,
            "The example no longer references the Cli project, so there is nothing to swap for the package."
        );
        File.WriteAllText(
            project,
            text.Replace(reference.Value, "<PackageReference Include=\"Modelwright.Cli\" />")
        );

        var versions = copy.Path_("Directory.Packages.props");
        File.WriteAllText(
            versions,
            File.ReadAllText(versions)
                .Replace(
                    "<ItemGroup>",
                    $"<ItemGroup>\n    <PackageVersion Include=\"Modelwright.Cli\" Version=\"{version}\" />"
                )
        );

        // The framework packages come only from the local feed, everything else from nuget.org, so a leaked source-tree reference cannot satisfy the restore.
        copy.Write(
            "nuget.config",
            $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="local" value="{feed}" />
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
              <packageSourceMapping>
                <packageSource key="local"><package pattern="Modelwright.*" /></packageSource>
                <packageSource key="nuget.org"><package pattern="*" /></packageSource>
              </packageSourceMapping>
            </configuration>
            """
        );

        // A private package folder keeps a stale cached copy of the packages from satisfying the restore.
        var packages = Path.Combine(Directory.GetParent(copy.Root)!.FullName, "packages");
        var generator = copy.Path_("KitchenSink.Generator");
        var restore = Dotnet.Run(generator, "restore", "--packages", packages);
        Assert.True(restore.ExitCode == 0, restore.Output);
        var build = Dotnet.Run(generator, "build", "--no-restore", "--configuration", "Release");
        Assert.True(build.ExitCode == 0, build.Output);
        var check = Dotnet.Run(
            generator,
            "run",
            "--no-build",
            "--configuration",
            "Release",
            "--",
            "check",
            "--root",
            copy.Root
        );
        Assert.True(check.ExitCode == 0, check.Output);
    }

    [Fact]
    public void No_committed_configuration_or_document_embeds_a_credential()
    {
        var root = Directory.GetParent(ExampleCopy.Source)!.Parent!.FullName;
        var token = new Regex(@"gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}");
        var skipped = new[] { "bin", "obj", "node_modules", ".git" }
            .Select(name => $"{Path.DirectorySeparatorChar}{name}{Path.DirectorySeparatorChar}")
            .ToArray();
        var extensions = new[]
        {
            ".config",
            ".props",
            ".targets",
            ".csproj",
            ".yml",
            ".yaml",
            ".md",
            ".json",
            ".sh",
        };

        var files = Directory
            .EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(path =>
                !skipped.Any(path.Contains)
                && (
                    extensions.Contains(Path.GetExtension(path))
                    || Path.GetFileName(path)
                        .Equals("nuget.config", StringComparison.OrdinalIgnoreCase)
                )
            )
            .ToList();
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            var content = File.ReadAllText(file);
            Assert.False(
                token.IsMatch(content),
                $"{Path.GetRelativePath(root, file)} contains a token."
            );
            if (Path.GetFileName(file).Equals("nuget.config", StringComparison.OrdinalIgnoreCase))
                Assert.DoesNotMatch(
                    @"(?i)ClearTextPassword|<add key=""Password""|<packageSourceCredentials",
                    content
                );
        }
    }

    private static XElement Nuspec(string nupkg)
    {
        using var archive = ZipFile.OpenRead(nupkg);
        var entry = archive.Entries.Single(e =>
            e.FullName.EndsWith(".nuspec", StringComparison.Ordinal)
        );
        using var stream = entry.Open();
        return XDocument.Load(stream).Root!.Elements().Single(e => e.Name.LocalName == "metadata");
    }

    private static string CreateFeed()
    {
        var supplied = Environment.GetEnvironmentVariable("MODELWRIGHT_PACKAGE_FEED");
        if (!string.IsNullOrEmpty(supplied))
            return Path.GetFullPath(supplied);

        var root = Directory.GetParent(ExampleCopy.Source)!.Parent!.FullName;
        var feed = Directory.CreateTempSubdirectory("modelwright-feed-").FullName;
        foreach (var id in PackageIds)
        {
            var pack = Dotnet.Run(
                root,
                "pack",
                Path.Combine("src", id, $"{id}.csproj"),
                "--configuration",
                "Release",
                "--output",
                feed
            );
            Assert.True(pack.ExitCode == 0, pack.Output);
        }
        return feed;
    }
}
