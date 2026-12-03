# Exported JSON Schemas use draft-07

Schemas exported from the metamodel use the draft-07 dialect, because it is the dialect the common YAML and JSON editor integrations understand without configuration. Newer drafts add features the loader does not use, and a schema that an editor silently ignores gives no structural feedback. Schemas describe types only; they never list current model identifiers and the loader does not enforce descriptive constraints. Moving to a newer draft would change every committed schema, so it needs a new decision.
