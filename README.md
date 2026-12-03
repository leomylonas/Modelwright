# Modelwright

A lightweight, .NET-native framework for model-driven engineering (MDE), built for the age of AI coding agents.

> **Status:** pre-release. The four packages and the kitchen-sink example are implemented; see the documentation below. Target first release: 0.1.0. Licence: MIT.

Documentation: [docs/index.md](docs/index.md). The kitchen-sink consumer is in [examples/KitchenSink](examples/KitchenSink).

## Why

AI coding agents keep generating structurally similar application code. That burns tokens and produces inconsistent architectural decisions. Prompts and style guides describe the code you want but can't enforce it. Traditional MDE does enforce it, but its modelling frameworks and specialised languages are heavy to author, tool and maintain.

Modelwright keeps the useful ideas from Eclipse Epsilon in a small .NET library:

- model navigation
- validation
- scoped references
- model-to-text transformation
- orchestration
- protected regions

## What it is

Modelwright is a set of NuGet packages. You reference them from your own generator executable. You own the following:

- **Metamodels** are ordinary C# classes and records. No base class is required.
- **Models** are concise YAML files that humans and agents can write cheaply.
- **Validators** are typed C# rules over the live model graph.
- **Transformations** are plain C# that emit text.
- **Templates** can be anything that renders text. Precompiled T4 is the documented choice.

The framework supplies the machinery around those pieces:

- Loading and navigating models.
- Resolving scoped, typed references across files.
- Exporting JSON Schema from your C# metamodel, so editors and agents get early feedback on model files.
- Planning generation deterministically.
- Protecting hand-written code in regions that survive regeneration.
- Using an ownership manifest to move outputs and delete stale files safely.
- Optional formatting.
- Source-located diagnostics.
- A standard CLI.

Nothing in the framework is tied to a language or domain. The first consumers will generate C# and React/TypeScript apps, but the framework doesn't encode either.

## Design principles

- **Deterministic.** The same models produce the same output. No AI inference runs inside the framework. Agents author models and transformations, and the framework does the generating.
- **Regenerable.** Generated code can be overwritten, merged with protected regions, or scaffolded once, depending on the mode you pick.
- **Agent-friendly.** Models can be validated without generating code. Ownership checks don't need regeneration. Output is short summaries and stable diagnostic codes rather than large dumps of source.
- **Safe.** Conflicts are checked before anything is written. Hand-written and input files are protected from overwrite.
- **Simple.** Understandable public APIs, with no attempt to recreate EMF.

## Packages

| Package | Purpose |
|---|---|
| `Modelwright.Core` | Model registration, workspace, navigation, scoped references, diagnostics, validation |
| `Modelwright.Yaml` | YAML loading and saving, source mapping, JSON Schema export |
| `Modelwright.Generation` | Planning, protected regions, manifests, formatting, safe file writes |
| `Modelwright.Cli` | Standard command-line host that composes the above |

The shared modelling layer is designed so a language server can be added later. That server is not part of the initial scope.

### YAML model documents

Each source file holds one YAML document. Use mappings with string keys, sequences, and scalars. Plain JSON-style numbers and booleans are typed values; quote them when you mean text. An empty plain value, `null`, or `~` denotes null. Model members use camel case by default, and enums and model references use string names, not numeric enum values or embedded objects.

The loader rejects duplicate and unknown keys, missing required members, and values that do not match the registered type. Anchors, aliases, merge keys, explicit tags, directives, complex mapping keys, multiple documents in one file, and nesting beyond 64 levels are not supported.

Register each root type with a repository-relative discovery pattern and schema path. Patterns are case-sensitive: `*` and `?` match within a path segment and `**` matches directories recursively. A singleton registration requires exactly one document; a collection registration allows zero or more. A document provider can select a registered root type when patterns overlap. Its text is authoritative, so unsaved changes can be loaded without touching disk.

An invalid workspace retains the documents that loaded successfully. Loading diagnostics distinguish invalid YAML (`YAML001`), incompatible model data (`YAML002`), registration or identity conflicts (`YAML003`), singleton cardinality (`YAML004`), and file access failures (`YAML005`).

#### JSON Schema export

`ModelSchemaExporter.Export(typeof(Root))` returns a draft-07 JSON Schema for a registered root type, and `ModelSchemaExporter.Export(builder)` returns one `ModelSchema` (root type, registered schema path, text) per registration, ordered by schema path. `ModelSchemaExporter.Destinations(builder)` lists just the schema paths and root types, in ordinal order, without rendering any text; the builder overloads throw `InvalidOperationException` when different root types share a path. The schema comes from the CLR types and their metadata alone, never from model files or instances, so the same metadata always produces the same text: members follow declaration order, and the text is indented with LF line endings and a trailing newline. Write each `ModelSchema.Text` to its `Path`; the schemas are checked in and diffed like source.

The schema matches the loader's structure: camel-case names, required members, nullability of members, collection items and dictionary values, string enums, no unknown members at any level, and model references (including collections of them) as non-empty strings. Enum names are exported in camel case, while the loader also tolerates other casings. Point a YAML language server at the file with a modeline (`# yaml-language-server: $schema=../schemas/library.json`) or the `yaml.schemas` setting.

Some annotations are exported for editors only: `[Description]` (`description`), `[Range]` (`minimum`/`maximum`), `[MinLength]`, `[MaxLength]`, `[Length]` and `[StringLength]` (`minLength`/`maxLength` on strings, `minItems`/`maxItems` on collections), `[RegularExpression]` (`pattern`) and `[DefaultValue]` (`default`). The loader does not enforce them, so a document can load while the editor flags it. On positional record parameters, target the property: `[property: Range(1, 9)]`.

### Command line

A consumer executable composes its registrations with `CliBuilder` and passes its arguments to `CliHost.Run`:

```csharp
return new CliBuilder()
    .RegisterModel<Library>("models/**/*.yaml", "schemas/library.schema.json")
    .AddValidator<Book, BookValidator>()
    .UseDefaultRoot("/path/to/repo")      // optional fallback
    .Build()
    .Run(args);
```

| Command | Behaviour | Writes |
|---|---|---|
| `schema` | Writes registered schemas whose content changed and records only their ownership in the manifest. Loads no models and runs no validators or transformations. | Schemas, manifest |
| `validate models` | Loads, resolves and validates the models. Ignores ownership problems. | No |
| `validate files [path]` | Validates manifest ownership of all managed files, or of one file. Never parses models, renders or formats. A selected file absent from the manifest is reported as not owned, which is not an error. | No |
| `validate` | `validate models` followed by `validate files`. | No |
| `check` | Plans full generation and exits 1 if any output, schema or the manifest is out of date (`GEN009`) or planning fails. | No |
| `generate --dry-run` | Plans full generation and lists the create, update, move and delete operations and warnings. | No |
| `generate` | Plans, then applies the changed outputs only. | Changed outputs |

Register transformations with `AddTransformation` and formatters with `AddFormatter` on the builder. Schemas are candidates in the generation plan, so `generate`, `generate --dry-run` and `check` cover them and the manifest tracks them as derived outputs.

`--root <path>` is the repository root. If it is absent the builder's `UseDefaultRoot` applies, then the working directory. The root is resolved once and every configured relative path is read from it, so the invocation directory does not matter. Nothing prompts, so the commands suit CI and agents.

Exit codes are 0 for success (warnings included), 1 for failure and 2 for a usage error. Diagnostics go to stderr as `path:line:column: severity CODE: message`, with 1-based positions. Machine-readable (JSON) output is deferred. Generation commands share a DI scope between validators and transformations, including deferred rendering.

The stdout summary for generation counts emitted outputs created, updated, moved or unchanged. It reports schema changes, manifest state and deletions separately; deletions include both stale files and old paths of moves. Successful `generate` and `generate --dry-run` also list the changed paths, never their contents. If `generate` fails, it prints diagnostics rather than a change summary. `schema`, `generate` and `check` never overwrite an unowned file at a schema destination unless it is identical (`GEN008`), refuse protected inputs (`GEN011`), and treat an edited managed schema as an ownership error (`GEN001`). Fix those by restoring the schema or removing it and its manifest entry.

## Installing

The four packages (`Modelwright.Core`, `Modelwright.Yaml`, `Modelwright.Generation`, `Modelwright.Cli`) share one version and are published to GitHub Packages. They are not on nuget.org. Every [GitHub Release](https://github.com/leomylonas/Modelwright/releases) also carries the `.nupkg` files (and `.snupkg` symbol packages) as public assets.

Reference `Modelwright.Cli` for the whole framework, or the lower-level packages individually.

### From GitHub Packages

GitHub Packages requires credentials even to restore a public package. Create a personal access token (classic) with only the `read:packages` scope, keep it in an environment variable, and add the source to your **user-level** NuGet configuration. Never put the token in a `nuget.config` that you commit:

```sh
dotnet nuget add source https://nuget.pkg.github.com/leomylonas/index.json --name modelwright \
  --username <your-github-user> --password "$GITHUB_PACKAGES_TOKEN" --store-password-in-clear-text
```

`--store-password-in-clear-text` is needed on Linux and macOS and writes the token to your user config (`~/.nuget/NuGet/NuGet.Config`), not to the repository. A repository `nuget.config` may declare the source URL alone, with `<packageSourceMapping>` sending `Modelwright.*` to it, and no credentials. In GitHub Actions, add the same source with `${{ secrets.GITHUB_TOKEN }}` for a repository that is allowed to read the packages.

### From the release assets, without credentials

Download the `.nupkg` files from a release into a folder and use it as a local feed:

```sh
mkdir feed && gh release download v0.1.0 --repo leomylonas/Modelwright --pattern '*.nupkg' --dir feed
dotnet nuget add source "$PWD/feed" --name modelwright-local
```

Add `<PackageReference Include="Modelwright.Cli" Version="0.1.0" />` to your generator project. Restore takes the other dependencies from nuget.org. The release workflow runs exactly this against the kitchen-sink example (`examples/KitchenSink`) on Linux, macOS and Windows before it publishes.

### From source

```sh
dotnet pack src/Modelwright.Cli --configuration Release --output feed   # repeat for Core, Yaml and Generation
```

Then add `feed` as a local source as above, or reference the projects directly. See [CONTRIBUTING.md](CONTRIBUTING.md).

## Deliverables

- The packages above, targeting .NET 10 and distributed via GitHub Packages and release assets.
- A runnable "kitchen-sink" example consumer.
- Human documentation.
- Three agent skills covering setup, modelling and generation.
- Automated tests and GitHub release automation.

## Workflow, in brief

Modelwright always plans the whole workspace before touching disk. It validates the models, runs every transformation, and checks all paths and ownership. Only then does it write, and only the files that changed. Errors stop generation and warnings don't. You can validate models on their own, preview a plan without writing, or check that committed output is current.

## Non-goals

- A heavyweight metamodel framework, a custom DSL, or a recreation of EMF.
- Partial generation, or generating one model or transformation at a time.
- A language server or editor extension. The modelling layer is designed to support one later.
- Lossless YAML round-tripping. Comments and layout aren't preserved.
- A sandbox for consumer code or formatters. Extensions are trusted, and the safeguards protect against accidental misuse.
- A production-ready application framework. The example demonstrates the approach and doesn't prescribe an architecture.

## Licence

MIT

