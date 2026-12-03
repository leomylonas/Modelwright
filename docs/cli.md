# CLI

Your consumer project is the CLI: `CliBuilder.Build().Run(args)` ([getting started](getting-started.md#consumer-project-build-and-run)). Run it with `dotnet run --project <generator> -- <command>`, or run the built executable.

| Command | Does | Writes | Runs transformations |
|---|---|---|---|
| `schema` | Exports the static schemas | Schemas and their manifest entries only | No |
| `validate models` | Loads, resolves and validates the models | No | No |
| `validate files [path]` | Checks manifest ownership of every managed file, or of one file | No | No |
| `validate` | `validate models`, then `validate files` | No | No |
| `check` | Plans a full generation and fails if anything is out of date | No | Yes |
| `generate --dry-run` | Plans a full generation and prints the changes | No | Yes |
| `generate` | Plans and applies a full generation | Changed files only | Yes |

Options:

- `--root <path>` or `--root=<path>`, given at most once with a value, sets the [root](getting-started.md#root-configuration).
- `--dry-run` applies to `generate` only.
- `-h`, `--help` or `help` prints usage.

Generation is always for the whole workspace; there is no per-model or per-transformation filter, because out-of-date detection needs the full plan. `schema` never loads models or touches application outputs and preserves every other manifest entry. `validate files` reads only the manifest and owned files, so it works without the models and needs no transformations; an unowned selected path is reported as `path: not owned by the manifest`, not as an error.

## Output and exit codes

Diagnostics go to **stderr**, one per line, sorted:

```text
path:line:column: error CODE: message [identifier]
```

Positions are one-based; path and position are omitted when unknown. A one-line summary goes to stdout, for example `validate models: 14 documents, 23 elements, 0 warnings, 0 errors` or `generate: 1 documents, 2 elements, 2 outputs (2 created, 0 updated, 0 moved, 0 unchanged), 1 schemas changed, manifest created, 0 deleted, 0 warnings, 0 errors`. The output count covers emitted outputs only; schemas, the manifest and every deletion (including old paths of moves) are reported separately. Successful `generate` and `generate --dry-run` also list each changed file as `create`, `update`, `move a -> b` or `delete`. If `generate` or `schema` fails, it reports the diagnostics without a change summary. Generated code is never printed. There is no JSON output in 0.1.0.

| Exit code | Meaning |
|---|---|
| 0 | Success, warnings included. A valid dry run with pending changes is success |
| 1 | Validation, planning, formatting or I/O failure, or an out-of-date `check` |
| 2 | Usage error (`CLI001`) |

Warnings never fail a command. See the [diagnostic reference](diagnostics.md#diagnostic-reference) for the code and severity of each command, and [failure recovery](recovery.md#failure-recovery) for fixes.

For CI, run `generate` locally, commit the result, and run `check` in the pipeline with the same formatter configuration.
