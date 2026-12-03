# Contributing to Modelwright

Install the .NET 10 SDK specified in [global.json](global.json). From the repository root, run:

```sh
dotnet restore
dotnet build --no-restore --configuration Release -warnaserror
dotnet test --no-build --configuration Release
```

Pass `-nodeReuse:false -p:UseSharedCompilation=false` to every `dotnet build` and `dotnet test` and run `dotnet build-server shutdown` afterwards, so no compiler or MSBuild workers outlive the run. Run the tests once, from the root, and do not start other builds or test runs against the same tree meanwhile. `KitchenSink.Tests` `FormatterTests` run the real formatters and take about a minute, so allow at least two minutes before assuming a run has hung. To narrow a run, filter by class, for example `dotnet test tests/KitchenSink.Tests --filter FullyQualifiedName~FormatterTests`.

To build the four NuGet packages locally, run `dotnet pack` on each of the four projects under `src` with `--configuration Release --output artifacts` (a bare `dotnet pack` at the root would also pack the example). `dotnet test tests/KitchenSink.Tests --filter PackageConsumptionTests` packs them into a temporary feed and restores the kitchen-sink example from it.

## Releasing

Maintainers release by pushing a tag `vMAJOR.MINOR.PATCH` (for example `v0.1.0`; a suffix such as `-rc.1` makes a pre-release). The `Release` workflow:

1. runs the full CI matrix and stops if any test fails;
2. checks the four package IDs on nuget.org and warns without blocking GitHub distribution if any ID is taken or the check fails (`scripts/check-package-ids.sh`; run it before claiming availability);
3. packs every package with the tag's version, restores the kitchen-sink example from a feed of those exact files on Linux, macOS and Windows;
4. pushes the `.nupkg` files to GitHub Packages using the workflow's `GITHUB_TOKEN` (only that job holds `packages: write` and `contents: write`) and creates a public GitHub Release with all packages attached.

Set each package's visibility to public in the repository's package settings after the first publish so that the packages are linked to the repository. No personal access token or API key is stored anywhere.
