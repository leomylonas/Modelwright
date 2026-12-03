# Diagnostic reference

The framework emits the codes below. Each row gives the severity per command: `error`, `warning`, or `-` when the command never reports it. `validate` runs `validate models` then `validate files`. Warnings never change the exit code; errors give exit code 1 ([CLI](cli.md#output-and-exit-codes)).

Columns: **models** = `validate models`, **schema** = `schema`, **files** = `validate files`, **check**, **dry-run** = `generate --dry-run`, **generate**.

| Code | models | schema | files | check | dry-run | generate | Meaning |
|---|---|---|---|---|---|---|---|
| `MOD001` | error | - | - | error | error | error | A reference does not resolve to any visible model |
| `MOD002` | error | - | - | error | error | error | An identifier is duplicated within a scope |
| `MOD003` | error | - | - | error | error | error | Visible symbols exist but none has the reference's target type |
| `MOD004` | error | - | - | error | error | error | A containment cycle, or an element with more than one parent |
| `MOD005` | error | - | - | error | error | error | Several compatible targets are visible, or a shared wrapper resolves differently |
| `MOD007` | error | - | - | error | error | error | An identifier is empty or contains `.` |
| `MOD008` | error | - | - | error | error | error | A consumer validator or custom reference resolver threw an exception |
| `YAML001` | error | - | - | error | error | error | The YAML is invalid or uses an unsupported feature |
| `YAML002` | error | - | - | error | error | error | The data is incompatible with the registered type (unknown, duplicate or missing member, wrong type) |
| `YAML003` | error | - | - | error | error | error | A registration or identity conflict |
| `YAML004` | error | - | - | error | error | error | A singleton registration does not match exactly one document |
| `YAML005` | error | - | - | error | error | error | A model file could not be read or discovered |
| `GEN001` | - | error | error | error | error | error | An owned file, or a managed schema, differs from its generated structure |
| `GEN002` | - | - | error | warning | warning | warning | A disabled region differs from its generated default; generation resets it |
| `GEN003` | - | - | error | error | error | error | A malformed or mismatched marker, or markers in an `Overwrite` output |
| `GEN004` | - | - | error | error | error | error | A region ID is duplicated in a file |
| `GEN005` | - | - | - | warning | warning | warning | An enabled region is removed, or released by switching to `CreateOnly` |
| `GEN006` | - | - | error | - | - | - | An owned file is missing (`generate` recreates it silently) |
| `GEN007` | - | error | - | error | error | error | Duplicate destination, or a conflicting path or schema destination |
| `GEN008` | - | error | - | error | error | error | A destination exists and is not owned |
| `GEN009` | - | - | - | error | - | - | An output, schema or the manifest is out of date (`check` only) |
| `GEN010` | - | - | - | warning | warning | warning | A stale file with enabled regions will be deleted |
| `GEN011` | - | error | error | error | error | error | An unsafe or protected path |
| `GEN012` | - | error | error | error | error | error | The manifest is corrupt or an unsupported version |
| `GEN013` | - | error | error | error | error | error | A filesystem read or write failed |
| `GEN014` | - | - | - | error | error | error | A transformation or template threw |
| `GEN015` | - | error | - | - | - | error | A file changed between planning and applying |
| `GEN016` | - | error | error | error | error | error | A stable ID is claimed twice, by two emitted outputs or in the manifest |
| `GEN017` | - | - | - | error | error | error | A formatter failed, timed out or damaged a marker |
| `CLI001` | error | error | error | error | error | error | A usage error (exit code 2): unknown command, bad or repeated option |
| `CLI002` | error | error | error | error | error | error | The operation was cancelled |
| `CLI003` | error | error | error | error | error | error | An unexpected I/O, access or invalid-operation failure |

Notes:

- `CLI` errors are written to stderr as `error CLIxxx: message`, without a path or position, before or instead of a command result.
- In `check`, a `GEN002` warning comes with a `GEN009` error for the file that would be rewritten, so a changed disabled body fails `check` although `generate` resets it.
- `GEN013` and `GEN015` can also surface while applying `generate` or `schema`. Apply stops at the first error and leaves completed changes on disk. The manifest is written only after the other changes succeed. See [failure recovery](recovery.md#git-recovery).
- Model errors (`MOD`, `YAML`) stop `check`, `generate --dry-run` and `generate` before any transformation runs. `schema` and `validate files` never load models.

## Consumer-defined codes

Validators report their own codes with their own severity: `Error`, `Warning` or `Info`. Only errors fail a command. The kitchen sink uses `KSK001`–`KSK003` and `MOD006` (an inverse relationship must point back) as such rules. The framework itself never emits `MOD006`; the `MOD` prefix is reserved but consumers may use any prefix, and should use their own to avoid collisions.
