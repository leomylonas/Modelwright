# Failure recovery and limits

## Failure recovery

Start with `validate`: it separates a model problem from an ownership problem without writing anything. Then match the code in the [diagnostic reference](diagnostics.md#diagnostic-reference):

| Situation | Do this |
|---|---|
| Model errors (`MOD…`, `YAML…`) | Fix the YAML at the reported file and position, then `validate models`. Nothing was generated. |
| `GEN001` on a file | Someone edited generated structure. Restore it from Git (`git restore <path>`), move your change into an enabled region or the models, run `validate files`, then `generate`. |
| `GEN001` on a schema | Never edit managed schemas. `git restore` it, change the metamodel, run `schema`. |
| `GEN002` | A disabled region was edited. To keep the code, set `enabled="true"` first. Otherwise `generate` resets it. |
| `GEN005` / `GEN010` warning | Enabled custom code is about to be removed. Run `generate --dry-run`; if it is wrong, undo the model or path change. Recover removed code from Git history. |
| `GEN006` | An owned file is missing. `generate` recreates it with default content; restore it from Git first if it held custom code. |
| `GEN008` | An unowned file blocks a destination. Move or delete it, or change the destination. |
| `GEN009` (`check`) | Outputs are stale. Run `generate` and commit, using the same formatter configuration as `check`. |
| `GEN011` | A path is unsafe or protected. Change the destination; do not exempt inputs. |
| `GEN012` | The manifest is damaged. Restore it with `git restore .modelwright/manifest.json`; it is never rebuilt from file names. |
| `GEN013` / `GEN015` | A filesystem failure, or another process changed a file while generating. Retry `generate` after checking the working tree. |
| `GEN017` | A formatter failed; run its command by hand on a copy to see why. |

Do not edit the manifest or schemas by hand. After editing inputs run `generate`; after editing generated files run `validate files`.

### Git recovery

Generated outputs, schemas and the manifest are meant to be committed. Git is the only backup: the manifest holds hashes, not content, and Modelwright keeps no history of custom code. Commit before running `generate`, so that `git diff` shows what it did and `git restore` can undo it.

`generate` preflights all files and writes through temporary files. If a write fails or the run is cancelled part-way, it rolls back on a best-effort basis: files already written are rewritten with their previous bytes, created files and the directories it created are removed, and the manifest (written last) keeps its previous content. A rollback step that fails is reported as an extra `GEN013` naming the file. The rollback cannot cover everything: file attributes and timestamps are not restored, another process editing a file during the run is not detected while rolling back, and a crash or killed process mid-run leaves whatever was written. After any `GEN013`, review `git status` and `git diff`, restore what is wrong, run `validate files` and then `generate` again. Run one `generate` at a time per workspace.

### Trusted extensions

Validators, transformations, templates, custom formatters and external formatter commands run with the user's own privileges, in-process or as child processes. They are trusted code, not sandboxed. Path protection and ownership checks guard against mistakes in the framework's own writes; they do not stop an extension from writing elsewhere or reading secrets. Review a consumer repository and its formatter configuration before running its generator, the same as for any build script.

## Limitations and non-goals

Limits of 0.1.0:

- YAML: one document per file; no anchors, aliases, merge keys, tags or directives; 64-level nesting limit. Serialisation does not preserve comments or layout.
- Schemas describe types only. They never list current model identifiers, and descriptive constraints are not enforced by the loader.
- `generate` always plans the whole workspace; there is no partial generation, dependency graph or formatter cache.
- Protected regions cannot nest. Renaming a region ID or an output without a stable ID is a removal plus an addition.
- Only best-effort rollback of a failed `generate` (no crash-safe transaction), no manifest reconstruction, no content backup, and no coordination of concurrent writers.
- No JSON diagnostics output, and no language server yet; source maps are ready for one.
- Formatters can change enabled bodies when run after the merge, and tool versions affect hashes.

Non-goals: a full metamodel framework or textual DSL, Ecore/XMI import, bidirectional synchronisation, lossless YAML round trips, runtime T4 compilation (T4 is recommended, not required), refactoring custom code automatically, a security sandbox, a ready-made application framework, an in-engine MCP server or AI integration, `dotnet new` templates, and publishing to nuget.org.
