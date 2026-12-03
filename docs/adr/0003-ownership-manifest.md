# Ownership is recorded in a committed manifest of hashes

`.modelwright/manifest.json` lists each managed output and schema with its mode, optional stable ID, a structural hash and, for preserve-regions files, baseline hashes of disabled region bodies. It holds hashes, never content, and has no timestamps, so identical generation gives an identical file. Ownership validation therefore needs no model load or regeneration, and enabled custom bodies are excluded from the hashes so legitimate edits cause no churn.

## Consequences

- Git is the only backup of custom code; the manifest cannot restore it.
- A damaged manifest is an error (`GEN012`, or `GEN016` for a stable ID repeated in the manifest) and is never rebuilt from file names.
- Create-only files are never in the manifest, so they are never validated or deleted.
- Formatters that change generated structure change the hashes, so use the same formatters for `check` and `generate`.
