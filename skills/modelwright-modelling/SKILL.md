---
name: modelwright-modelling
description: Use when defining or editing Modelwright metamodels, YAML model files, model schemas, scopes, references or validators, and when validating models after editing them. Not for transformations, generated output or project setup.
---

# Modelwright modelling

Prefer a model over hand-written code: if something follows a pattern, express it as model data and let generation produce the code. Change the metamodel only when the existing types cannot express the need, and extend a reusable abstraction (a base type, an existing validator) only when more than one model element needs it. Unique, one-off behaviour does not belong in the metamodel; see `modelwright-generation`.

## Metamodel (C#)

Ordinary classes and records; no base class. Use `required` and `init`, with non-nullable members required and nullable ones optional.

- Camel-case member names in YAML; enums and references are string names, not numbers or embedded objects.
- Collections: `IReadOnlyList<T>` initialised to `[]`; dictionaries with string keys.
- `[ModelIdentifier]` on a string property indexes the element by that name (case-sensitive, ordinal).
- `[ModelScope]` on a class makes it open a scope; its name is its identifier. Scopes group members for `Local`, `Ancestors` and `Qualified` references.
- `ModelReference<T>` is a named link to another element. Choose resolution with `[ReferenceScope(ReferencePolicy.X)]`: `Global`, `Local`, `Ancestors`, `Qualified` (dot-separated names through scopes) or `Custom`. Collections of references are allowed. On a record parameter, target the property: `[property: ReferenceScope(...)]`.
- Annotations for editors only (`[Description]`, `[Range]`, `[MinLength]`, `[MaxLength]`, `[Length]`, `[StringLength]`, `[RegularExpression]`, `[DefaultValue]`) end up in the schema but the loader does not enforce them.

Register in the generator builder:

```csharp
builder.RegisterModel<Library>("models/**/*.yaml", "schemas/library.schema.json");             // zero or more documents
builder.RegisterModel<Settings>("models/settings.yaml", "schemas/settings.schema.json",
    DocumentCardinality.Singleton);                                                             // exactly one
builder.Yaml.Workspace.RegisterModel<PrimitiveType>();                                         // programmatic only
builder.Yaml.Workspace.AddProgrammaticModel(() => new PrimitiveType { Name = "string" });      // built-in elements
```

Patterns are repository-relative and case-sensitive: `*`/`?` within a segment, `**` across directories. A root type per pattern; overlapping patterns need a document provider.

## YAML documents

One document per file; mappings with string keys, sequences, scalars. JSON-style numbers and booleans are typed, so quote text that looks like them. Empty, `null` and `~` are null. The loader rejects duplicate and unknown keys, missing required members and wrong types. Anchors, aliases, merge keys, explicit tags, directives, complex keys, multiple documents and nesting beyond 64 levels are unsupported. Comments and layout are not preserved by tooling, so do not rely on them.

Start each file with the schema modeline so editors flag mistakes early:

```yaml
# yaml-language-server: $schema=../schemas/library.schema.json
name: Main
books:
  - title: Dune
    author: Herbert
```

Loading diagnostics: `YAML001` invalid YAML, `YAML002` data incompatible with the type, `YAML003` registration or identity conflict, `YAML004` singleton cardinality, `YAML005` file access failure. Reference diagnostics are `MOD001` (no such identifier), `MOD003` (wrong target type) and `MOD005` (ambiguous); read each message, which carries the file, line and column.

## Schemas

Schemas are derived from the CLR types alone and are generated artefacts: change the C# type, never the `.schema.json` file. They are written by `schema` (or by `generate`) and checked in; see `modelwright-generation`. After a metamodel change, regenerate them before editing YAML that depends on the change.

## Validators

Semantic rules are typed C# over the resolved graph:

```csharp
public sealed class BookValidator : IModelValidator<Book>
{
    public void Validate(Book book, ValidationContext context)
    {
        if (book.Title.Length > 80)
            context.Error(book, "LIB001", "Title is too long.");
    }
}
builder.AddValidator<Book, BookValidator>();
builder.AddWorkspaceValidator<UniqueIsbnValidator>();   // once per workspace build
builder.Services.AddSingleton<MyNaming>();               // resolved from a per-build DI scope
```

Validators run for every element assignable to `T`, with references resolved (maybe unresolved, so check `TryGetValue`). Navigate with `context.Workspace`: `GetAll<T>()`, `GetRoots<T>()`, `GetParent`, `GetChildren`, `GetAncestors`, `GetDescendants<T>`. Report with `Error`, `Warning` or `Info`; the element's source location is attached automatically. Use a stable code per rule, in the consumer's own prefix, not `YAML`, `MOD` or `GEN`.

## After every source edit

After editing any model file, metamodel or validator, validate before doing anything else:

```
dotnet run --project <Generator> -- validate models --root .
```

This loads, resolves and validates; it does not generate and ignores ownership. Diagnostics go to stderr as `path:line:column: severity CODE: message` (1-based); fix them at the reported location and re-run. Exit 0 is success (warnings included), 1 is failure, 2 is a usage error. Once valid, follow `modelwright-generation` to regenerate.
