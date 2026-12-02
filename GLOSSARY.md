# Modelwright

A .NET library for model-driven engineering: typed models are authored in YAML, validated, and turned into generated code through deterministic transformations.

## Language

### Modelling

**Metamodel**:
The C# types and attributes that define what a **Model** may contain.
_Avoid_: Schema (that is the exported **Schema**), meta-schema

**Model**:
The YAML documents and programmatic objects that instantiate a **Metamodel**.
_Avoid_: Spec, config

**Workspace**:
The registered root types, documents and programmatic models from which a **Snapshot** is built.
_Avoid_: Project, session

**Snapshot**:
The immutable result of building a **Workspace**: elements, documents, references, **Source Map** and diagnostics.
_Avoid_: Model state, result

**Element**:
An object in a **Snapshot** that is a root or is contained by another element.
_Avoid_: Node, entity (a consumer's own metamodel type)

**Containment**:
The relationship by which a domain member owns its child **Elements**; each element has one parent.
_Avoid_: Nesting, ownership (reserved for generated files)

**Identifier**:
The unique name of an **Element** within its **Scope**, used by references.
_Avoid_: ID, key (a **Stable ID** is different)

**Scope**:
The region in which an **Identifier** is visible, opened by a scoped element.
_Avoid_: Namespace

**Reference**:
A scalar in a **Model** that names another element by **Identifier** and is resolved to it.
_Avoid_: Foreign key, link

**Source Map**:
The mapping from elements, members and items back to a document and **Source Range**.
_Avoid_: Location index

**Source Range**:
A zero-based, UTF-16, end-exclusive span in a document.
_Avoid_: Span, position

**Diagnostic**:
A coded finding with severity, message and an optional location, such as `MOD004` or `GEN001`.
_Avoid_: Error message, warning

**Schema**:
The JSON Schema (draft-07) exported from a **Metamodel** for editor feedback, never listing model instances.
_Avoid_: Metamodel

### Generation

**Transformation**:
A registered function that reads a **Snapshot** and emits **Outputs**.
_Avoid_: Generator rule, script

**Template**:
A precompiled T4 file used by a consumer's **Transformation** to render text.
_Avoid_: View

**Output**:
A file a **Transformation** emits at a root-relative path with an **Output Mode**.
_Avoid_: Artefact file, target

**Output Mode**:
How an **Output** is written: overwrite, preserve regions, or create only.
_Avoid_: Strategy

**Generation Plan**:
The complete, validated set of creates, updates, moves and deletes computed before anything is written.
_Avoid_: Diff, job

**Protected Region**:
A marked part of a generated file whose body, once enabled, is kept across regeneration.
_Avoid_: Custom block, user section

**Ownership Manifest**:
The committed `.modelwright/manifest.json` of hashes that records which files the framework owns.
_Avoid_: Lock file, index

**Stable ID**:
An optional opaque string that keeps an **Output**'s identity, and its regions, when its path changes.
_Avoid_: GUID, **Identifier**

**Move**:
A write at a new path plus deletion of the old path for the same **Stable ID**.
_Avoid_: Rename

**Stale File**:
A previously owned output that no **Transformation** emits any more and is deleted.
_Avoid_: Orphan

**Formatter**:
An opt-in step that formats candidate text before it is merged or hashed.
_Avoid_: Linter

### Hosting

**Command**:
A named action of the CLI host, registered once in the command registry.
_Avoid_: Verb, subcommand
