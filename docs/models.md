# Models

## Metamodel attributes

A metamodel is plain C# (classes or records, no base class). Four attributes from `Modelwright.Core` describe it; everything else is inferred from the CLR types.

| Attribute | On | Effect |
|---|---|---|
| `[ModelIdentifier]` | string property | The element's name in the symbol index. Must be a nonempty string without `.` (`MOD007`). |
| `[ModelScope]` | class | Opens a scope named by the element's identifier. Contained elements are indexed inside it. Documents themselves open no scope. |
| `[ReferenceScope(ReferencePolicy.…)]` | `ModelReference<T>` property, or a collection of them | How that reference searches for its target. |
| `[ModelContainment(bool)]` | property holding model objects | Declares whether the property holds contained elements. `[ModelContainment(false)]` excludes the property from containment. |

Containment determines each element's parent, element order and scope in the workspace. By default every serialisable property holding model objects (or a collection of them) participates in containment; references and scalar values never do. To exclude a domain relationship from containment, use `[ModelContainment(false)]` or call `SetContainment<T>(nameof(T.Member), false)` on the workspace builder. A workspace override takes precedence over the attribute, which takes precedence over the default. Only properties that can hold model objects qualify; marking a reference or scalar as containment throws. Containment never changes YAML or schemas: an excluded property is still read, written and exported, but the objects it holds are not indexed or included in the snapshot unless they are also contained elsewhere.

A member of type `ModelReference<T>` is written in YAML as a plain identifier string and resolved after loading. Nested objects and collections are *contained*: an element can have one parent, and cycles are errors (`MOD004`). The kitchen-sink `Entity` opens a scope. Its identifier, `Name`, is declared with `[ModelIdentifier]` on the `DataType` base class; members inherited from a base class are part of the model like any other:

<!-- example: examples/KitchenSink/KitchenSink.Generator/Metamodel/Entity.cs -->
```csharp
[ModelScope]
[Description("A domain entity, generated as a partial C# class with a DTO.")]
public sealed class Entity : DataType
{
    /// <summary>An optional stable key that identifies this entity's web outputs across renames.</summary>
```

## Registration

Register each root type with a repository-relative pattern, a schema path and a cardinality. `*` and `?` match inside a path segment, `**` matches directories, and patterns are case-sensitive. A `Singleton` registration needs exactly one document (`YAML004` otherwise); the default `Collection` allows zero or more. Register validators and transformations in the same chain:

<!-- example: examples/KitchenSink/KitchenSink.Generator/KitchenSinkGenerator.cs -->
```csharp
            .RegisterModel<Application>("models/application.yaml", "schemas/application.schema.json", DocumentCardinality.Singleton)
            .RegisterModel<Entity>("models/entities/**/*.yaml", "schemas/entity.schema.json")
            .RegisterModel<Enumeration>("models/enums/*.yaml", "schemas/enumeration.schema.json")
```

Two registrations may not share a root type, and one document may not match two patterns unless a document provider selects the type (`YAML003`). Models that do not come from files, such as built-in types, are added programmatically; the factory's type needs no `RegisterModel` call first.

Embedders can bypass files: `YamlWorkspaceBuilder.Build(sourceIdentity, text)` and `Build(IEnumerable<ModelDocument>)` load text the caller supplies (unsaved buffers included), and `BuildFromDirectory(root)` discovers files by pattern.

### Primitive defaults

`ModelDataTypes.AddDefaultModelDataTypes<T>` is an opt-in workspace extension from `Modelwright.Generation`. It registers language-neutral identifiers as programmatic roots. Your factory receives only the identifier and must return a fresh root of the metamodel type your references expect. The workspace calls it once per identifier on each build and stores no target language mappings.

<!-- example: examples/KitchenSink/KitchenSink.Generator/KitchenSinkGenerator.cs -->
```csharp
        builder.Yaml.Workspace.AddDefaultModelDataTypes(name => new PrimitiveType { Name = name });
```

The identifiers are case-sensitive and are available as named constants on `ModelDataTypes`. `ModelDataTypes.ToCSharp(name)` returns the C# spelling and the CLR `Type`; `ModelDataTypes.ToTypeScript(name)` returns the TypeScript spelling. Neither helper requires a workspace or registers anything.

| Model identifier | C# spelling | TypeScript spelling |
|---|---|---|
| `string` | `string` | `string` |
| `int` | `int` | `number` |
| `long` | `long` | `number` |
| `decimal` | `decimal` | `number` |
| `bool` | `bool` | `boolean` |
| `date` | `DateOnly` | `Date` |
| `datetime` | `DateTime` | `Date` |
| `guid` | `Guid` | `string` |

Use the model identifiers from the table in YAML, not target spellings like `number` or `boolean`.

The C# spellings `DateOnly`, `DateTime`, and `Guid` assume `System` is in scope. TypeScript's `number` is a floating-point type: it cannot represent every 64-bit integer exactly or preserve decimal precision. If exact representation is required, choose a different spelling and a matching value representation in your transformation.

The model `date` means a calendar date with no time; `datetime` includes a time of day without specifying a time zone. Both TypeScript mappings name JavaScript `Date` objects. A `Date` represents an instant, so the consumer must decide how to interpret a calendar date or a date and time as an instant. The helpers return type spellings only; they do not parse strings or convert any values. The kitchen sink's TypeScript transformation explicitly uses `string` for dates and date/times because its web client consumes JSON strings.

For custom identifiers, register your own roots with `AddProgrammaticModel` and handle their spellings in your transformation. The helpers throw `NotSupportedException` for identifiers outside the table rather than passing them through as target code. Ordinary workspace reference rules, including duplicate-identifier diagnostics, still apply.

## YAML serialisation limits

Each file holds one YAML document: mappings with string keys, sequences and scalars. Member names are camel case by default; enums and references are strings. For a non-flags enum value, use the exact spelling shown in the schema (for example, `extraLarge`, not `ExtraLarge`).

The loader rejects duplicate and unknown keys, missing required members, and values of the wrong type. It does not support anchors, aliases, merge keys, explicit tags, directives, complex mapping keys, several documents per file, or nesting deeper than 64 levels. Plain JSON-style numbers and booleans are typed values; quote them to mean text. An empty value, `null` and `~` are null.

`YamlModelSerializer.Serialize(model)` writes a model back as YAML. Output is *semantic*: it reloads to the same values, but comments, anchors, ordering and layout of any earlier text are not preserved. This is independent of generation.

A document is a root mapping of the registered type. Put the YAML language server modeline on the first line and resolve the schema path relative to the YAML file, not the workspace root. The modeline is a comment; the loader ignores it.

<!-- example: examples/KitchenSink/models/entities/crm/Customer.yaml -->
```yaml
# yaml-language-server: $schema=../../../schemas/entity.schema.json
name: Customer
key: customer
```

## Static schemas

`ModelSchemaExporter.Export(builder)` returns one draft-07 JSON Schema per registration (root type, schema path, text), ordered by path. `ModelSchemaExporter.Export(typeof(Root))` returns one. `ModelSchemaExporter.Destinations(builder)` lists the registered schema paths and root types in ordinal order without rendering any text. Both builder overloads (and `Destinations`) throw `InvalidOperationException` when different root types share a schema path. The schema comes from the CLR types alone, never from model files, so identical metadata always produces identical text (declaration order, LF newlines, trailing newline). It matches the loader: camel-case names, required members, nullability, string enums, no unknown members, references as non-empty strings.

`modelwright schema` (see [CLI](cli.md#cli)) writes the schemas whose bytes changed and records them in the manifest as managed files; editing a managed schema by hand is an ownership error (`GEN001`). Point editors at a schema with a modeline or the `yaml.schemas` setting.

### Tooling-only schema metadata

Some attributes are exported to the schema for editors and agents only: `[Description]`, `[Range]`, `[MinLength]`, `[MaxLength]`, `[Length]`, `[StringLength]`, `[RegularExpression]` and `[DefaultValue]`. The loader does **not** enforce them, so a document can load while the editor flags it. Enforce a rule that matters in a validator. On positional record parameters target the property: `[property: Range(1, 9)]`. Schemas never list the values of current models (for example valid reference targets).

## References and scopes

A reference resolves to an element of a compatible type by identifier. The element that declares the reference determines where the search starts; `[ReferenceScope]` selects the search policy:

| Policy | Searches |
|---|---|
| `Global` | Only the workspace's global scope, across all files. The default. |
| `Local` | Only the innermost scope of the element that declares the reference. |
| `Ancestors` | Outward from the innermost scope, stopping at the first match. |
| `Qualified` | A dot-separated path of named scopes from the global scope, such as `Order.customer`. |
| `Custom` | The strategy set with `WorkspaceBuilder.SetCustomReferenceResolver`. |

The kitchen sink uses three of them:

<!-- example: examples/KitchenSink/KitchenSink.Generator/Metamodel/Entity.cs -->
```csharp
    [ReferenceScope(ReferencePolicy.Global)]
    public required ModelReference<Entity> Target { get; init; }
```

<!-- example: examples/KitchenSink/KitchenSink.Generator/Metamodel/Entity.cs -->
```csharp
    [ReferenceScope(ReferencePolicy.Qualified)]
    [Description("The inverse relationship as Entity.relationship.")]
    public ModelReference<Relationship>? Inverse { get; init; }
```

<!-- example: examples/KitchenSink/KitchenSink.Generator/Metamodel/Entity.cs -->
```csharp
    [ReferenceScope(ReferencePolicy.Local)]
    [Description("Names of properties of this entity.")]
    public required IReadOnlyList<ModelReference<Property>> Properties { get; init; }
```

and writes them as strings in YAML, here the qualified `inverse`:

<!-- example: examples/KitchenSink/models/entities/crm/Customer.yaml -->
```yaml
relationships:
  - name: orders
    target: Order
    many: true
    inverse: Order.customer
```

Resolution failures are errors with the source range of the reference: unresolved (`MOD001`), duplicate identifier in a scope (`MOD002`), a visible symbol of the wrong type (`MOD003`), several compatible targets (`MOD005`). Extra identifiers and index strategies (`AddIndexAliases`, `AddIndexStrategy`) and the default policy (`SetDefaultReferencePolicy`) are set on `WorkspaceBuilder`, exposed to a consumer as `CliBuilder.Yaml.Workspace`.

## DI and validators

Validators are typed rules over the loaded graph. Implement `IModelValidator<T>` for one element type, or `IWorkspaceValidator` for whole-workspace rules, and register them on the builder. The builder resolves validators from `Services`, so you can use constructor injection for any dependencies you register there. The kitchen-sink entity validator uses the shared naming checks directly:

<!-- example: examples/KitchenSink/KitchenSink.Generator/Validation/Validators.cs -->
```csharp
public sealed class EntityValidator : IModelValidator<Entity>
```

<!-- example: examples/KitchenSink/KitchenSink.Generator/Validation/Validators.cs -->
```csharp
    public void Validate(Entity entity, ValidationContext context)
    {
        if (!NamingConventions.IsAsciiPascalCase(entity.Name))
            context.Error(entity, ValidationDiagnostics.InvalidName, ValidationDiagnostics.EntityName(entity.Name));
```

For strict whole-string checks in your own validators, `Modelwright.Core.NamingConventions` provides `IsAsciiPascalCase`, `IsAsciiCamelCase`, and `IsAsciiKebabCase`. These check naming conventions, not whether text is a valid identifier in a particular language.

`context.Error`, `Warning` and `Info` take the offending element, so the diagnostic carries its file and source range. Codes are yours; use your own prefix (the example uses `KSK`). Only errors make a workspace invalid. A validator that throws is reported as `MOD008`.

## Source navigation

`WorkspaceSnapshot` is the immutable result of loading. Query it by type and relationship: `GetRoots<T>()`, `GetAll<T>()`, `GetParent`, `GetRoot`, `GetChildren`, `GetAncestors`, `GetDescendants`. Resolved references are available through `ModelReference<T>.TryGetValue` (or `Value`, which throws when unresolved). Transformations start from the snapshot:

<!-- example: examples/KitchenSink/KitchenSink.Generator/Transformations/CSharpTransformation.cs -->
```csharp
        var application = workspace.GetRoots<Application>().Single();
```

The snapshot also carries `Registry` (symbols, scopes, incoming references and candidates) and `SourceMap`, which maps loaded elements, members and items back to their file and zero-based UTF-16 source range. A set item retained from duplicate YAML entries points to the first occurrence. Validators use the source map implicitly; the inverse-relationship check combines reference and containment navigation:

<!-- example: examples/KitchenSink/KitchenSink.Generator/Validation/Validators.cs -->
```csharp
        var pointsBack =
            inverse.Target.TryGetValue(out var inverseTarget)
            && ReferenceEquals(inverseTarget, entity)
            && inverse.Inverse is not null
            && inverse.Inverse.TryGetValue(out var backReference)
            && ReferenceEquals(backReference, relationship)
            && ReferenceEquals(context.Workspace.GetParent(inverse), target);
```

Diagnostics print as `path:line:column: severity CODE: message [identifier]` with one-based line and column numbers; see the [diagnostic reference](diagnostics.md#diagnostic-reference).
