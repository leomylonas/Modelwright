---
name: modelwright-setup
description: Use when adding Modelwright to a repository or fixing its project setup, covering NuGet packages and package sources, the generator executable, repository root configuration, protected and allowed paths, and the T4 build. Not for writing models or transformations.
---

# Modelwright setup

Modelwright is a set of NuGet packages. A consumer owns a small **generator executable** that registers its metamodels, validators and transformations and hands its arguments to the standard CLI. Setup is done once; for models see `modelwright-modelling`, for output see `modelwright-generation`. Read the repository's own architecture notes first: they say what this consumer generates.

## Packages

Target .NET 10 (pin the SDK in `global.json`). Reference `Modelwright.Cli`; it brings `Modelwright.Core`, `Modelwright.Yaml` and `Modelwright.Generation` transitively. All four share one version: never mix versions.

Sources, in order of preference:

1. GitHub Packages, with a package source and credentials the consumer already has (public packages there still need authenticated access).
2. The `.nupkg` files attached to the public GitHub Release: download them into a directory and add it as a local feed in `nuget.config`. No credentials needed.
3. Source: from the Modelwright repository root, pack the four `src` projects individually: `for project in src/*/*.csproj; do dotnet pack "$project" --configuration Release --output artifacts; done`. Use `artifacts` as a local feed, or reference the projects directly.

Prefer central package management (`Directory.Packages.props`). Never commit credentials; read them from the environment.

## Generator executable

An `Exe` project with `Nullable` and `ImplicitUsings` enabled. `Program.cs` composes and runs:

```csharp
return new CliBuilder()
    .UseDefaultRoot("/path/to/repo")   // optional fallback
    .RegisterModel<Library>("models/**/*.yaml", "schemas/library.schema.json")
    .Build()
    .Run(args);
```

Keep composition in one static method that returns the `CliBuilder` (the kitchen-sink example's `KitchenSinkGenerator.CreateBuilder()`), so tests can reuse it. The exit code of `Run` must be the process exit code. Registration details belong to the other skills.

## Repository root and paths

- `--root <path>` is the repository root; otherwise `UseDefaultRoot`; otherwise the working directory. It is resolved once, and every configured path is relative to it, so the invocation directory does not matter. Nothing prompts.
- If the generator's output location differs from where it runs, make `UseDefaultRoot` find the repository from `AppContext.BaseDirectory` upwards (the example looks for its own project file) instead of hard-coding a machine path.
- `UsePaths(new GenerationPathOptions(CliBuilder.DefaultManifestPath) { ... })` configures protection. Model patterns and schema destinations are protected or reserved automatically; do not repeat them. Set:
  - `GeneratorSourceDirectories`: the generator's own source, metamodel and template folders. No output may overwrite them.
  - `ProtectedPaths`: other inputs and project files (`Directory.Build.props`, `Directory.Packages.props`, globs allowed).
  - `AllowedOutputs`: globs for every place generation may write. An empty list allows any otherwise safe path, so set it.
- The default manifest is `.modelwright/manifest.json`. Commit it with the schemas and generated output.
- Paths use forward slashes and are case-sensitive, root-relative, with no `..`, links or reserved device names.

## T4 templates (recommended renderer, not required)

Templates are precompiled at build time; the framework has no T4 dependency and accepts any text. Setup, as in `examples/KitchenSink/KitchenSink.Generator`:

```xml
<PropertyGroup>
  <T4DefaultNamespace>MyApp.Generator.Templates</T4DefaultNamespace>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="T4.BuildTools" PrivateAssets="all" />
  <PackageReference Include="System.CodeDom" />
  <T4Preprocess Include="Templates/**/*.tt" />
</ItemGroup>
<PropertyGroup>
  <BeforeTransform>$(BeforeTransform);CreateT4OutputDirectories</BeforeTransform>
</PropertyGroup>
<Target Name="CreateT4OutputDirectories">
  <MakeDir Directories="@(T4Preprocess->'$(IntermediateOutputPath)TextTransform/%(RelativeDir)')" />
</Target>
```

Add `T4.BuildTools` and `System.CodeDom` versions to `Directory.Packages.props`. The `MakeDir` target is needed for templates in subfolders. Each `.tt` becomes a partial class in `T4DefaultNamespace`; give it a companion partial class in the same folder for typed parameters. Edit the `.tt`, never the preprocessed output under `obj/`. Template authoring is covered by `modelwright-generation`.

## Verify setup

From the repository root: `dotnet restore`, `dotnet build -warnaserror`, then `dotnet run --project <Generator> -- validate --root .` and `... -- check --root .`. `check` exits 1 until schemas and output exist, so run `schema` or `generate` once, then `check` again.
