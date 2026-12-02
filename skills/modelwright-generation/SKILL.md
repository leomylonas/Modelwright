---
name: modelwright-generation
description: Use when writing or changing Modelwright transformations, templates, generation modes, protected regions, formatters or stable output IDs, when running the CLI to generate, check or validate output, and before completing a task that touched models or generators. Not for metamodels or project setup.
---

# Modelwright generation

Generation turns validated models into text deterministically: the same models give the same output, and no AI runs inside the framework. It always plans the whole workspace first (validate, run every transformation, check paths and ownership) and then writes only changed files. Errors stop it; warnings do not. Metamodels and YAML are in `modelwright-modelling`; project setup is in `modelwright-setup`.

## Rules

- **Prefer models.** Add or change model data before adding code. Extend a reusable template or transformation only when several outputs need it.
- **Unique behaviour goes in enabled regions or independent files.** Never put one-off logic into generated structure.
- **Never hand-edit generated structure, the manifest or schemas.** Edit models, metamodel, templates or transformations and regenerate. Only enabled-region bodies and create-only files are yours.
- **Validate after source edits** (`validate models`); **generate after input edits** (models, metamodel, validators, templates, transformations, formatter settings).
- **Before finishing a task:** run `check`, then build and test. You do not need to read generated output; rely on the summary.

## Transformations

A transformation reads the validated `WorkspaceSnapshot` and emits text; it never touches disk. Register in registration order:

```csharp
builder.AddTransformation("csharp", (workspace, output) =>
{
    foreach (var entity in workspace.GetAll<Entity>())
        output.Emit($"src/Generated/{entity.Name}.g.cs", renderer.Entity(entity),
            GenerationMode.Overwrite, template: "EntityTemplate.tt", stableId: $"{entity.Key}.type");
});
```

`Emit(path, text | Func<string>, mode, template, stableId)`. Paths are root-relative and distinct (`GEN007` on duplicates; case-only differences conflict). Keep rendering pure and deterministic: sort inputs, use LF, no timestamps, randomness or environment reads. Share naming, type mapping and queries in C# helpers or DI services, and compose templates from fragments with native `Write`, `WriteLine`, `PushIndent`, `PopIndent`. T4 is the documented renderer (setup is in `modelwright-setup`); anything returning a string works. Edit the `.tt`, never its preprocessed output.

## Modes

| Mode | Behaviour |
| --- | --- |
| `Overwrite` (default) | Replaces the whole owned file. Must contain no region markers (`GEN003`). |
| `PreserveRegions` | Regenerates structure and disabled bodies; keeps enabled region bodies. |
| `CreateOnly` | Creates the file if absent, then it is yours and never tracked. A missing file is recreated. |

## Protected regions

Emit markers with `ProtectedRegionMarkers` (default style `ProtectedRegionStyle.Line`; also `Jsx`, `Xml`, `Hash`):

```
// <protected id="validate" enabled="false">
...default body...
// </protected id="validate">
```

`markers.Open(id, enabled: false, style)` and `markers.Close(id, style)`. IDs are ASCII letters, digits, `_ . : -`, without `--`, and unique per file. To customise: in the generated file set `enabled="true"` on that region and edit only the body. Disabled regions are reset to the default on regeneration (`GEN002` warns if you edited one; enable it first). A removed enabled region warns (`GEN005`); a deleted file with enabled regions warns (`GEN010`).

## Identity and moves

Give outputs a `stableId` when their paths can change (for example after renaming a model element). A changed path with the same ID is a **move**, which keeps enabled region bodies. Without an ID, generation creates a new output and deletes the stale file, dropping the regions. IDs are case-sensitive and unique; duplicate IDs in the manifest are `GEN016`. Create-only outputs ignore stable IDs.

## Manifest and ownership

`.modelwright/manifest.json` records every managed file (path, mode, transformation, template, structural hash, region baselines), so stale files are deleted and edits to generated structure are detected. It is written by the tool: never edit it. Ownership errors: `GEN001` structure edited, `GEN002` disabled region edited, `GEN006` owned file missing, `GEN008` file exists but is not owned, `GEN011` path is protected or outside `AllowedOutputs`, `GEN012` invalid manifest. Fix by restoring the file, or by removing it with its manifest entry, then regenerate. `GEN009` means output is stale: run `generate`.

## Formatters

`builder.AddFormatter(formatter, FormatterStage.AfterMerge)` (default) formats the complete output including enabled bodies; `BeforeMerge` formats only template output and keeps enabled bodies verbatim. Implement `IGenerationFormatter` or reuse `ExternalProcessFormatter`. Formatters run during planning, so `check` and `--dry-run` apply them too; formatter failure is `GEN017`. Committed output must be generated with the same formatter configuration that `check` uses, so choose one per repository.

## CLI

Run with `dotnet run --project <Generator> -- <command> --root .`.

| Command | Does | Writes |
| --- | --- | --- |
| `schema` | Writes changed schemas and records their ownership. Loads no models. | schemas, manifest |
| `validate models` | Loads, resolves, validates. | no |
| `validate files [path]` | Manifest ownership of all managed files, or one. Never parses models, renders or formats. An unlisted file is reported as not owned, which is not an error. | no |
| `validate` | `validate models` then `validate files`. | no |
| `check` | Plans full generation; exit 1 if anything is stale (`GEN009`) or planning fails. | no |
| `generate --dry-run` | Plans and lists create, update, move and delete operations and warnings. | no |
| `generate` | Plans, then applies changed files only. | changed files |

Output is a one-line summary plus one line per changed path (never file contents); diagnostics go to stderr as `path:line:column: severity CODE: message`. Exit 0 success (warnings included), 1 failure, 2 usage error. Schemas are plan candidates, so `generate` and `check` cover them. JSON output is not available.

## Workflow

1. Edit models or generator source. 2. `validate models`. 3. `generate --dry-run` when the effect is unclear. 4. `generate`. 5. `check` (must exit 0), then build and test. If `GEN015` appears (file changed after planning), run `generate` again.
