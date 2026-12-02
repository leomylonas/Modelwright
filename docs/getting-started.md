# Getting started

Modelwright is pre-release (0.1.0). The four packages share one version:

| Package | Purpose |
|---|---|
| `Modelwright.Core` | Metamodel metadata, workspace, references, validators, diagnostics |
| `Modelwright.Yaml` | YAML loading and saving, source maps, JSON Schema export |
| `Modelwright.Generation` | Planning, protected regions, manifest, formatters, safe writes |
| `Modelwright.Cli` | Command-line host. References the other three |

A consumer references `Modelwright.Cli` only. Nothing is published to nuget.org; choose one of the sources below.

## Package installation

Target .NET 10 (the SDK in `global.json`). Add the package once a source provides it:

```sh
dotnet add package Modelwright.Cli --version 0.1.0
```

### GitHub Packages

Tagged releases publish the packages to the repository's GitHub Packages NuGet feed at `https://nuget.pkg.github.com/leomylonas/index.json`. GitHub requires credentials even to read packages from this feed. Create a personal access token with the `read:packages` scope (or use the workflow's `GITHUB_TOKEN` in Actions), keep it in an environment variable or your credential store, and register the source from your own machine:

```sh
dotnet nuget add source https://nuget.pkg.github.com/leomylonas/index.json \
  --name modelwright-github --username <your GitHub user> --password "$GITHUB_PACKAGES_TOKEN" \
  --store-password-in-clear-text
```

`--store-password-in-clear-text` is needed on Linux and macOS, where NuGet cannot encrypt it; the entry lands in your user-level `NuGet.Config`. Never put the token in a `nuget.config` that is committed to a repository. In CI, add the source in the job with the workflow token instead of checking in credentials.

### Local feed from release assets

Each GitHub Release attaches every version-matched `.nupkg` for anonymous download. Download all four into one folder and use it as a feed. No credentials are involved:

```sh
mkdir -p ~/modelwright-feed        # put the four .nupkg release assets here
dotnet nuget add source ~/modelwright-feed --name modelwright-local
```

### Build and pack from source

Pack the four projects under `src` individually to exclude the kitchen-sink example.

```sh
git clone https://github.com/leomylonas/Modelwright
cd Modelwright
for project in src/*/*.csproj; do
  dotnet pack "$project" --configuration Release --output artifacts
done
dotnet nuget add source "$PWD/artifacts" --name modelwright-local
```

Build and test the repository with the commands in [CONTRIBUTING](../CONTRIBUTING.md).

## Consumer project build and run

A consumer is an ordinary console project: it references the package, registers its metamodel, validators, transformations and paths on a `CliBuilder`, and runs the host. The kitchen-sink entry point is the whole `Program.cs`:

<!-- example: examples/KitchenSink/KitchenSink.Generator/Program.cs -->
```csharp
using KitchenSink.Generator;

return KitchenSinkGenerator.CreateBuilder().Build().Run(args);
```

Build and run it like any project. From the example directory:

```sh
dotnet run --project KitchenSink.Generator -- generate --root .
dotnet run --project KitchenSink.Generator -- check --root .
```

Arguments after `--` go to Modelwright's [CLI](cli.md). The generator never prompts, so it runs unchanged in CI and from coding agents.

## Root configuration

The root is the repository directory that every configured path is relative to: model patterns, schema paths, the manifest, protected paths and outputs. It is resolved to a canonical absolute path once per invocation, in this order:

1. `--root <path>` on the command line;
2. the consumer default, `CliBuilder.UseDefaultRoot(path)`;
3. the current working directory.

The kitchen sink sets a default by walking up from the executable until it finds its own project, so it works from any working directory:

<!-- example: examples/KitchenSink/KitchenSink.Generator/KitchenSinkGenerator.cs -->
```csharp
        var builder = new CliBuilder()
            .UseDefaultRoot(FindRoot())
            .RegisterModel<Application>(
                "models/application.yaml",
                "schemas/application.schema.json",
                DocumentCardinality.Singleton
            )
            .RegisterModel<Entity>("models/entities/**/*.yaml", "schemas/entity.schema.json")
            .RegisterModel<Enumeration>("models/enums/*.yaml", "schemas/enumeration.schema.json")
            .AddValidator<Application, ApplicationValidator>()
            .AddValidator<Entity, EntityValidator>()
            .AddValidator<Enumeration, EnumerationValidator>()
            .AddTransformation("csharp", CSharpTransformation.Emit)
            .AddTransformation("web", WebTransformation.Emit)
```

The manifest lives at `CliBuilder.DefaultManifestPath` (`.modelwright/manifest.json`) unless you configure another path. See [path protection](generation.md#path-protection).
