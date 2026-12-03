# Generation

## Line endings

By default, generated files use CRLF on Windows and LF elsewhere. To pin one style on every platform, add `.modelwright.json` to the [repository root](getting-started.md#root-configuration). The kitchen sink pins LF for its committed outputs:

<!-- example: examples/KitchenSink/.modelwright.json -->
```json
{
  "lineEnding": "lf"
}
```

The `lineEnding` property accepts `lf`, `crlf`, or `auto`. A missing file or omitted property means `auto`. For `generate` (including `--dry-run`), `check`, and `schema`, pass `--line-ending <value>` or `--line-ending=<value>` to override the root setting. These commands reject invalid configuration even when an override is given. Validation commands do not read the file or accept the option.

Modelwright uses LF internally and applies the selected style after merging and formatting. This applies to managed outputs, schemas, and newly created `CreateOnly` files. Changing only the line endings makes a managed file stale in `check` and rewrites it on generation without changing ownership hashes. Enabled regions remain preserved subject to [formatter behaviour](#formatting); their line endings follow the selected style. Existing `CreateOnly` files are not rewritten. The [ownership manifest](#manifest-ownership) itself always uses LF.

## T4 setup and composition

T4 is recommended, not required: a transformation is any C# that calls `Emit`. The kitchen sink uses precompiled (build-time) T4 templates, so no template engine runs at generation time. The project references `T4.BuildTools` and `System.CodeDom` (preprocessed templates use its types) and preprocesses every template:

<!-- example: examples/KitchenSink/KitchenSink.Generator/KitchenSink.Generator.csproj -->
```xml
    <PackageReference Include="T4.BuildTools" PrivateAssets="all" />
    <!-- Preprocessed templates reference System.CodeDom types, which .NET no longer ships in the shared framework. -->
    <PackageReference Include="System.CodeDom" />
```

<!-- example: examples/KitchenSink/KitchenSink.Generator/KitchenSink.Generator.csproj -->
```xml
    <!-- Precompiled T4 classes get this namespace. -->
    <T4DefaultNamespace>KitchenSink.Generator.Templates</T4DefaultNamespace>
```

Each `.tt` becomes a partial class. Put its inputs in a hand-written partial companion in the same folder, so templates take typed parameters instead of a loose session dictionary:

<!-- example: examples/KitchenSink/KitchenSink.Generator/Templates/target/web/src/generated/components/FormTemplate.cs -->
```csharp
public partial class FormTemplate(Entity entity)
{
    /// <summary>Line-comment markers for TypeScript regions. JSX regions pass <see cref="ProtectedRegionStyle.Jsx"/> explicitly.</summary>
    private static readonly ProtectedRegionMarkers Markers = new();

    private Entity Entity { get; } = entity;
```

Compose output from fragment templates (file headers, doc comments) rendered to text and written with the current indentation. A fragment is itself a template with its own typed companion:

<!-- example: examples/KitchenSink/KitchenSink.Generator/Templates/Fragments/DocCommentFragment.tt -->
```
<# Write(CSharpDocComments.FormatSummary(Text)); #>
```

Templates in subfolders need their output directory created before preprocessing; the example's project file has a small target for it. Determinism is your job: avoid clocks, randomness, unordered iteration and environment input in templates, because `check` reports any difference as stale output.

## Generation API

A transformation is `Action<WorkspaceSnapshot, GenerationEmissionContext>`. It reads the model and calls `context.Emit(path, text, mode, template, stableId)` for each output file; `text` can be a string or a `Func<string>` that is run during planning. The CLI registers transformations by name in order. The kitchen sink's web transformation emits a TypeScript file for each enumeration:

<!-- example: examples/KitchenSink/KitchenSink.Generator/Transformations/WebTransformation.cs -->
```csharp
        foreach (var enumeration in workspace.GetRoots<Enumeration>())
            context.Emit(
                $"{types}/{enumeration.Name}.ts",
                () => TemplateText.Normalize(new TsEnumTemplate(enumeration).TransformText()),
                GenerationMode.Overwrite,
                "TsEnumTemplate.tt"
            );
```

Paths are root-relative with forward slashes. Render errors, duplicate destinations and unsafe paths fail planning before any file is touched (`GEN014`, `GEN007`, `GEN011`).

When the CLI runs a transformation, `context.Services` exposes the same scoped service provider that validators use. The scope stays open during planning, so deferred renderers can use those services too.

Outside the CLI, use `GenerationEngine(paths, defaultRoot)`: `RegisterTransformation`, `RegisterSchema`, `RegisterFormatter`, then `Plan(snapshot, root)` (or `PlanAsync`) which returns a `GenerationPlan` without touching disk. `plan.Changes` lists creates, updates, moves and deletes (the manifest is last); `plan.Diagnostics` and `plan.IsValid` report problems; `plan.Check()` returns diagnostics for anything stale; `plan.Apply()` writes only changed files and fails with `GEN015` if a file changed after planning. `GenerationEngine.PlanSchemas` plans schemas alone. `GenerationOwnershipValidator` validates the manifest against files without loading models.

When calling `Plan` or `PlanAsync` directly, pass `services:` to supply a service provider. Otherwise `GenerationEmissionContext.Services` is `null`.

For direct API calls, set `GenerationEngine.LineEnding` to `GenerationLineEnding.Lf`, `GenerationLineEnding.CrLf`, or `GenerationLineEnding.Auto` (the default) before planning. The engine does not read `.modelwright.json` itself.

## String literals

Use `Modelwright.Generation.StringLiteral.CSharp(string value)` or `StringLiteral.TypeScript(string value)` to insert text into generated source as a complete double-quoted string literal. Both reject `null` and preserve the input's UTF-16 code units, escaping double quotes, backslashes, controls, line separators and surrogate code units. For example, passing `"a\nb"` returns the source text `"a\nb"` with a backslash followed by `n`, not a physical line break.

These helpers produce ordinary source literals, not identifiers, comments, JSX attributes, or HTML-safe text. Quote the value before embedding it in the surrounding expression; do not add another pair of quotes.

## Protected marker syntax

A protected region is a block inside a generated file that a person may own. Markers are full-line comments; the marker text is the same in every language, and only the comment wrapper changes:

| Style | Wrapper | For |
|---|---|---|
| `Line` (default) | `// …` | C#, TypeScript, JavaScript |
| `Jsx` | `{/* … */}` | JSX/TSX element positions |
| `Xml` | `<!-- … -->` | XML, HTML |
| `Hash` | `# …` | YAML, shell, and similar |

```text
// <protected id="validate" enabled="false">
// </protected id="validate">
```

Names and attributes are case-sensitive, in that order, with double-quoted values; `enabled` is exactly `true` or `false`. An ID is nonempty and unique in the file, using ASCII letters, digits and `_ . : -`, never `--`. Both markers use the same wrapper and ID. Nesting, unmatched or mismatched markers and malformed reserved markers are `GEN003`; a repeated ID is `GEN004`. Other comments, including inline ones, are ignored.

Generate them with `ProtectedRegionMarkers` (`Open(id, enabled, style)`, `Close(id, style)`) rather than by hand. The template emits them, and a region is **disabled** (generator-owned) until a person changes it to `enabled="true"`:

<!-- example: examples/KitchenSink/KitchenSink.Generator/Templates/target/web/src/generated/components/FormTemplate.tt -->
```
<# WriteLine(Markers.Open("extra-fields", style: ProtectedRegionStyle.Jsx)); #>
```

<!-- example: examples/KitchenSink/target/web/src/generated/components/CustomerForm.tsx -->
```tsx
      {/* <protected id="extra-fields" enabled="false"> */}
      {/* Add custom fields here. */}
      {/* </protected id="extra-fields"> */}
```

The result of generation by region state:

| Existing region | New output has it | Result |
|---|---|---|
| Enabled | yes | Your body and `enabled="true"` are kept. |
| Disabled | yes | Body is reset to the generated default (`GEN002` warning if it differed). |
| Enabled | no | Removed with a `GEN005` warning. |
| Disabled | no | Removed silently. |

Put behaviour you own in enabled regions or in separate files; never edit generated text outside regions.

## Modes

Every `Emit` picks a mode:

| Mode | Behaviour | When the output goes stale |
|---|---|---|
| `Overwrite` | Replaces the whole file after an integrity check. Markers are rejected (`GEN003`). | The file is deleted. |
| `PreserveRegions` | Replaces generated structure and disabled bodies, keeps enabled bodies. | Deleted, with `GEN010` if enabled regions existed. |
| `CreateOnly` | Creates the file only if absent. Never owned, hashed, rendered or formatted again. | Never deleted. |

Switching an owned output to `CreateOnly` releases it and keeps the file as is, warning `GEN005` for each enabled region. Switching an existing unowned file to a managed mode is `GEN008`. The kitchen sink uses all three:

<!-- example: examples/KitchenSink/KitchenSink.Generator/Transformations/WebTransformation.cs -->
```csharp
            context.Emit(
                $"{KitchenSinkGenerator.WebOutputDirectory}/components/{entity.Name}Form.tsx",
                () => TemplateText.Normalize(new FormTemplate(entity).TransformText()),
                GenerationMode.PreserveRegions,
                "FormTemplate.tt",
                StableId(entity, "form")
            );

            context.Emit(
                $"{KitchenSinkGenerator.WebPagesDirectory}/{entity.Name}Page.tsx",
                () => TemplateText.Normalize(new PageTemplate(entity).TransformText()),
                GenerationMode.CreateOnly,
                "PageTemplate.tt"
            );
```

## Identity and move rules

A managed output is identified by its root-relative path unless it has a *stable ID*: a case-sensitive string unique among managed outputs, independent of model identifiers. A path change with the same stable ID is a **move**. Generation merges enabled regions from the old file into the new file and removes the old path. Without a stable ID, generation creates a new output and deletes the stale file, warning with `GEN010` if the stale file held enabled regions. Generation never infers moves from content. `CreateOnly` ignores stable IDs.

<!-- example: examples/KitchenSink/KitchenSink.Generator/Transformations/WebTransformation.cs -->
```csharp
    private static string? StableId(Entity entity, string output) => entity.Key is null ? null : $"{entity.Key}.{output}";
```

Renaming an entity that has a `key` keeps its custom form code; renaming one without a `key` does not. Two outputs claiming one ID or one path are `GEN007`; a repeated ID in the manifest is `GEN016`. Moves into a path owned by another identity (including swaps) are rejected. Renaming a region ID is a removal plus an addition. Stable IDs do not refactor your custom code.

## Manifest ownership

`.modelwright/manifest.json` records every managed file so the framework can tell generated structure from your edits. Commit it; do not edit it. It is deterministic JSON: no timestamps, absolute paths or machine data.

<!-- example: examples/KitchenSink/.modelwright/manifest.json -->
```json
      "path": "target/web/src/generated/components/CustomerForm.tsx",
      "mode": "preserveRegions",
      "transformation": "web",
      "template": "FormTemplate.tt",
      "structuralHash": "sha256:caf0d1d0cdb1852a7991ece404ceccbabc11f883649526e787c4175eff2351b5",
      "regionBaselines": {
        "extra-fields": "sha256:2a972fb8e5b68f6d596561ba197b24d84375638002898af58d08f807d9fcd32c",
        "validate": "sha256:fddc7037416eaea0850a886117275ee482f8b522442894d5c9ca893ee3bca910"
      },
      "stableId": "customer.form"
```

The hash is SHA-256 over the text with CRLF normalised to LF. For `PreserveRegions` it covers everything except region bodies (and the enabled flag), so editing an enabled body never touches the manifest; baselines hash the generated default of each region, so a disabled body that differs is detected. Schemas (`mode: "schema"`) are managed the same way. `CreateOnly` files are not in the manifest.

Consequences:

- An edit to generated structure is `GEN001`, and generation refuses to proceed rather than discard it.
- An unowned file at a managed destination is `GEN008`; the framework never adopts or overwrites it.
- A missing owned file is `GEN006` in `validate files`, but `generate` quietly recreates it (custom code in it cannot be restored from hashes).
- The manifest is written last and only if its bytes change. A missing manifest is valid for a fresh repository; a corrupt or unsupported one is `GEN012`.
- Formatters that change generated structure change the hashes; that is legitimate once the manifest is regenerated.

## Path protection

All paths are relative to the [root](getting-started.md#root-configuration). Generation refuses to write or delete a path that is protected input or unsafe (`GEN011`):

- Inputs are protected automatically: discovered model documents, registered model patterns (even with no matches yet) and the generator source directories you list. `GenerationPathOptions.GeneratorSourceDirectories` and `ProtectedPaths` add more.
- The CLI protects the root `.modelwright.json` even when it does not exist yet.
- Outputs must be relative, with no `..`, absolute path, invalid or ambiguous segments, case-insensitive collisions, or symlink/reparse-point components. `AllowedOutputs`, when set, restricts outputs to those locations.
- The manifest and schema destinations are the only exceptions to the output rules, never to input protection.

The kitchen sink protects every generator input:

<!-- example: examples/KitchenSink/KitchenSink.Generator/KitchenSinkGenerator.cs -->
```csharp
                    GeneratorSourceDirectories = [GeneratorDirectory],
```

This is an accident guard, not a sandbox: a trusted extension can still write anywhere with its own privileges ([trusted extensions](recovery.md#trusted-extensions)).

## Formatting

Nothing is formatted unless you register formatters. Implement `IGenerationFormatter` (`AppliesTo(path)`, `FormatAsync`) or use `ExternalProcessFormatter(executable, arguments, pathPattern, workingDirectory, timeout)`. External formatters run on an isolated temporary copy of the candidate; one argument must contain `{candidate}`; arguments are passed as discrete values, never through a shell; the default timeout is 30 seconds. A failure, timeout or marker corruption is `GEN017`.

Each formatter has a stage. `BeforeMerge` formats only template output and default bodies, leaving the text in enabled bodies intact apart from [line-ending conversion](#line-endings). `AfterMerge` (the default) formats the whole merged file, including enabled bodies, and exact preservation is then not guaranteed. Markers must survive formatting unchanged in identity, state, count and order. Formatters run during `check` and `generate --dry-run` too, so use identical formatter configuration for `check` and `generate`, with the same tool versions.

The kitchen sink is unformatted by default and opts in with `KITCHENSINK_FORMATTERS=csharpier,prettier,eslint` (or `all`), plus `KITCHENSINK_PRETTIER_STAGE=before-merge|after-merge`. It pins CSharpier 1.4.2 (`dotnet tool restore`; `--include-generated` is needed), Prettier 3.10.1 and ESLint 9.39.5 (`npm ci` in `examples/KitchenSink/target/web`). ESLint runs after the merge and applies fixes only.

<!-- example: examples/KitchenSink/KitchenSink.Generator/Formatting/FormattingOptions.cs -->
```csharp
    /// <summary>The environment variable listing enabled formatters: <c>csharpier</c>, <c>prettier</c>, <c>eslint</c>, or <c>all</c>.</summary>
    public const string FormattersVariable = "KITCHENSINK_FORMATTERS";
```
