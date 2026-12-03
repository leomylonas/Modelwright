# Modelwright — implementation specification

Status: ready for implementation (greenfield). Target initial release: 0.1.0. Product and package prefix: Modelwright. Licence: MIT.

## Problem Statement

AI coding agents repeatedly generate structurally similar application code, consuming tokens and introducing inconsistent architectural decisions. Conventional prompts and style guides describe desired behaviour but cannot reliably enforce it. Traditional MDE provides deterministic generation and formal modelling, but heavyweight modelling frameworks and specialised languages impose additional authoring, tooling and maintenance costs.

The developer wants to retain the useful concepts of Eclipse Epsilon (model navigation, validation, scoped references, model-to-text transformations, orchestration and protected regions) in a lightweight .NET-native framework. Initial consumers will generate C# and React/TypeScript applications, but the generic engine must stay language- and domain-agnostic: it must not require or encode those domains or target languages. `Modelwright.Generation` additionally ships optional, overridable convenience helpers for common target languages (C# and TypeScript) that consumers may use or ignore.

Models must be easy for humans and agents to author, validate and navigate. Generated code must remain regenerable while allowing custom behaviour. Refactoring must be routine, including removal and renaming of generated artefacts. Agents must receive deterministic ownership and model diagnostics without having to regenerate or inspect large quantities of source code.

## Solution

Build an open-source, composable .NET 10 MDE framework consumed as NuGet dependencies by application-specific generator executables. Consumers define C# metamodels, YAML models, semantic validators, transformation rules and templates. The framework supplies model loading and navigation, scoped reference resolution, static code-first JSON Schema export, deterministic generation planning, protected regions, ownership manifests, configurable formatting, diagnostics and CLI hosting.

Use precompiled T4 as the documented consumer-side template engine, not as a dependency of the generic generation engine. AI authors models, reusable transformations and custom implementations; no AI inference is involved in framework execution. JSON Schema is a derived static tooling artefact for structural editor/agent feedback, never a model-instance catalogue. Semantic validation uses the live model graph. Design shared modelling APIs and source mapping for a future language server without implementing that server now.

Deliver a documented kitchen-sink consumer, three agent skills, automated tests and GitHub release automation. Optimise for understandable public APIs and deterministic behaviour rather than speculative abstractions or a recreation of EMF.

## User Stories

### Consumption and modelling

1. As an application developer, I want to consume framework packages from my own generator executable, so that I can own my metamodel and transformations independently.
2. As a framework consumer, I want standard C# classes and records as metamodels, so that ordinary compiler and IDE tooling applies.
3. As a metamodel author, I want no mandatory framework base class, so that existing domain types can be adapted.
4. As a developer, I want to register model root types and file discovery patterns, so that the framework loads my application's models without domain-specific code.
5. As a developer, I want singleton and collection model registrations, so that application settings and multiple entity definitions can coexist.
6. As an AI agent, I want concise YAML models, so that I can specify application intent with few tokens.
7. As a developer, I want models split across files or nested in one file, so that physical organisation does not constrain the semantic graph.
8. As a consumer, I want typed YAML deserialisation, so that transformations operate on ordinary C# objects.
9. As a consumer, I want YAML serialisation, so that I can explicitly persist model objects when needed.
10. As a model author, I want unknown members, duplicate keys and missing required members rejected, so that mistakes fail early.
11. As a model author, I want nullability and enum values checked, so that invalid data is rejected before generation.
12. As a developer, I want to register programmatically supplied model instances, so that built-in types and other non-YAML symbols participate in resolution.
13. As a developer, I want programmatic models scoped to each workspace build, so that repeated loads do not leak state.
14. As an agent, I want model validation independent of generation, so that I can repair model mistakes without touching application code.
15. As a developer, I want typed semantic validators, so that application-specific constraints remain in ordinary C#.
16. As a validator author, I want access to the workspace and DI services, so that cross-model rules can be expressed cleanly.
17. As a model author, I want precise source-located diagnostics, so that invalid values are easy to find.

### Model graph and references

18. As a metamodel author, I want declarative identifier metadata, so that the registry can index model elements automatically.
19. As a metamodel author, I want declarative scope metadata, so that nested identifiers can be resolved in their intended context.
20. As a metamodel author, I want declarative reference scope metadata, so that reference resolution is normally boilerplate-free.
21. As a consumer, I want programmatic indexing and resolution extensions, so that unusual scoping and identifier rules remain possible.
22. As a model author, I want references written as scalar names, so that YAML stays readable.
23. As a transformation author, I want strongly typed resolved reference wrappers, so that I can navigate target objects without string lookup.
24. As a model author, I want references within one document, so that I can group related elements together.
25. As a model author, I want cross-file references, so that I can split models naturally.
26. As a model author, I want forward references independent of loading order, so that file and declaration ordering do not constrain references.
27. As a model author, I want ordinary cyclic references supported, so that bidirectional relationships are possible.
28. As a model author, I want local references to contained elements, so that an index can refer to properties of its own entity.
29. As a model author, I want ancestor scope resolution, so that nested objects can reference enclosing model symbols.
30. As a model author, I want global references, so that shared types and entities can be found anywhere in the workspace.
31. As a model author, I want qualified references, so that I can explicitly reference elements in another scope.
32. As a model author, I want polymorphic reference targets, so that a type reference can resolve to a built-in type or a modelled enum.
33. As a model author, I want duplicate and ambiguous identifiers diagnosed, so that resolution never silently chooses an arbitrary target.
34. As a model author, I want unresolved and wrong-type references diagnosed, so that invalid relationships do not reach transformations.
35. As a transformation author, I want root and all-instance queries, so that I can select model elements regardless of document layout.
36. As a transformation author, I want parent, root, child, ancestor and descendant queries, so that containment navigation is straightforward.
37. As a framework consumer, I want containment traversal to exclude resolved reference targets, so that cycles do not cause recursion or incorrect parent ownership.
38. As a developer, I want source models logically read-only during generation, so that transformations are independent of execution order.
39. As a developer, I want explicit derived models or normalisation logic, so that repeated calculations need not be encoded in YAML.

### Schema and editor tooling

40. As a model author, I want JSON Schemas derived from C# metamodels, so that I do not maintain duplicate schemas.
41. As an agent, I want generated schemas checked into source control, so that I can validate models before building the generator.
42. As an IDE user, I want YAML schema association and autocomplete, so that model authoring is discoverable.
43. As an IDE user, I want descriptions exported from C# metadata, so that model semantics are visible in hover documentation.
44. As a metamodel author, I want required members, nullability, enums and collection types represented in schema, so that structural errors are detected early.
45. As a metamodel author, I want generic references exported as strings, so that schema matches their YAML representation.
46. As a developer, I want schemas independent of model instances, so that changing an entity does not change the metamodel artefact.
47. As a future LSP implementer, I want model loading from arbitrary text, so that unsaved editor buffers can be validated.
48. As a future LSP implementer, I want document-provider abstraction, so that disk and live editor content use the same semantics.
49. As a future LSP implementer, I want object, property and reference source ranges, so that diagnostics and navigation can target exact occurrences.
50. As a future LSP implementer, I want scope and target metadata recorded for references, so that completion and navigation can reuse the registry.
51. As a future LSP implementer, I want invalid workspace snapshots representable, so that transient editing errors do not require crashing the server.
52. As a future LSP implementer, I want workspace building independent of templates and CLI hosting, so that semantic tooling does not generate code.

### Transformations and generation

53. As a transformation author, I want ordinary C# orchestration, so that I do not need a specialised EGX-like DSL.
54. As a transformation author, I want a text-rendering contract independent of template engines, so that I can use T4 or another renderer.
55. As a C# developer, I want precompiled T4 templates, so that parameter and utility errors are caught by compilation.
56. As a template author, I want strongly typed parameters in partial classes, so that templates focus on output structure.
57. As a template author, I want access to ordinary C# helpers and extensions, so that reusable mappings are centralised.
58. As a template author, I want reusable template composition with native indentation handling, so that multiline fragments remain readable.
59. As a consumer, I want standard Microsoft DI, so that validators, transformations and services can share dependencies.
60. As a transformation author, I want to emit arbitrary text targets, so that C#, React, configuration and other outputs use one engine.
61. As a developer, I want overwrite mode, so that fully generated code remains deterministic.
62. As a developer, I want preserve-regions mode, so that generated structure can coexist with custom behaviour.
63. As a developer, I want create-only mode, so that one-time scaffolding becomes independently owned code.
64. As an agent, I want full workspace generation, so that I do not need to understand partial generation dependencies.
65. As a developer, I want unchanged outputs left untouched, so that Git diffs and rebuilds remain minimal.
66. As a developer, I want all logical conflicts checked before writes, so that invalid inputs do not leave a partially applied plan.
67. As a developer, I want duplicate output paths rejected, so that transformations cannot accidentally overwrite each other.
68. As a developer, I want unowned destination files protected, so that handwritten files are not overwritten.
69. As a developer, I want generator inputs protected against output writes and deletion, so that generation cannot consume its own source of truth.
70. As a developer, I want root-relative output path safety, so that traversal or symlinks cannot redirect engine writes outside permitted locations.
71. As a developer, I want missing owned files recreated silently, so that generation repairs ordinary missing outputs.
72. As a developer, I want stale generated files deleted using the prior manifest, so that removing a model removes obsolete code.
73. As a developer, I want create-only and unowned files excluded from stale deletion, so that independent work survives.
74. As a developer, I want optional stable output identities, so that renames can preserve protected implementations.
75. As a developer, I want path-based identity when no stable ID is supplied, so that simple transformations need no extra IDs.
76. As a developer, I want ambiguous identities and move collisions rejected, so that file refactoring is safe.
77. As a developer, I want an explicit dry-run plan, so that I can inspect destructive or large refactorings before applying them.

### Protected regions, manifest and formatting

78. As a template author, I want marker helpers for line, JSX, XML and hash comments, so that target-specific syntax is correct.
79. As a template author, I want default and explicitly overridden comment styles, so that TSX can mix TypeScript and JSX regions.
80. As a developer, I want regions disabled by default, so that initial implementations remain generator-owned.
81. As an agent, I want to enable a region and edit its body, so that custom business logic survives regeneration.
82. As a developer, I want existing region state to override template defaults, so that ownership survives regeneration.
83. As a developer, I want disabled region bodies regenerated, so that default implementations track template changes.
84. As a developer, I want disabling a customised region to reset it, so that I can return ownership to the generator without a separate command.
85. As a developer, I want enabled regions matched by stable identifier, so that moving them within a file preserves content.
86. As a developer, I want enabled region removal to warn rather than fail, so that legitimate refactoring remains possible.
87. As a developer, I want removal of a disabled region to be silent, so that normal template evolution is unobtrusive.
88. As a developer, I want malformed, duplicate and nested markers rejected, so that merging never guesses ownership.
89. As a developer, I want empty enabled regions to be valid, so that I can deliberately suppress default behaviour.
90. As a developer, I want a deterministic ownership manifest, so that validation needs no regeneration.
91. As a developer, I want hashes to exclude enabled custom bodies and normalise enabled state, so that legitimate edits do not churn the manifest.
92. As a developer, I want disabled region body hashes, so that accidental edits can be diagnosed.
93. As a developer, I want no timestamps or volatile fields in the manifest, so that identical generation produces identical tracked artefacts.
94. As an agent, I want read-only ownership validation for one file or all files, so that I can check my changes immediately.
95. As an agent, I want ownership validation distinguished from freshness checks, so that changing a model is not treated as an illegal source edit.
96. As a developer, I want configurable opt-in formatting, so that the framework does not dictate my toolchain.
97. As a consumer, I want multiple ordered formatters per file, so that my formatting and lint-fix tools can compose.
98. As a developer, I want after-merge formatting by default when enabled, so that custom and generated code share formatting conventions.
99. As a developer, I want before-merge formatting available, so that enabled region bodies can remain verbatim.
100. As a developer, I want formatter failures detected before application writes, so that a broken tool does not corrupt outputs.
101. As a developer, I want formatting to operate on staged candidates, so that dry runs and freshness checks do not modify source files.

### CLI, distribution and documentation

102. As a developer, I want a standard CLI provided by the framework, so that each consumer does not reimplement command parsing.
103. As a developer, I want a CLI root parameter and optional programmatic default, so that invocation location does not determine output unexpectedly.
104. As an agent, I want concise diagnostic codes and meaningful exit statuses, so that I can respond procedurally.
105. As an agent, I want generation summaries instead of complete generated source, so that successful runs consume few tokens.
106. As a CI maintainer, I want freshness checks to include schemas, source files and stale artefacts, so that committed output remains current.
107. As a developer, I want errors to stop generation and warnings not to, so that legitimate destructive refactorings remain possible.
108. As a developer, I want atomic individual writes where practical and the manifest written last, so that interrupted generation is detectable.
109. As an open-source consumer, I want public source and MIT licensing, so that I can inspect and reuse the framework.
110. As a consumer, I want GitHub Packages distribution, so that I can restore versioned framework dependencies.
111. As a consumer without package-feed credentials, I want public release package assets, so that I can download packages anonymously.
112. As a contributor, I want to build from source, so that I can test changes before publishing.
113. As a maintainer, I want cross-platform CI and coordinated semantic versions, so that releases remain reproducible and compatible.
114. As a new consumer, I want a comprehensive runnable example, so that I can learn the framework through real usage.
115. As an agent, I want separate setup, modelling and generation skills, so that I can load only relevant guidance.
116. As a developer, I want independent human documentation, so that using the framework does not require an AI agent.

## Implementation Decisions

### 1. Package architecture and hosting

- Use .NET 10, nullable reference types, ordinary C# and Microsoft.Extensions.DependencyInjection. Use central dependency management and consistent package versions. Keep dependencies minimal; YamlDotNet is the YAML implementation, Microsoft DI is an intentional additional dependency, and T4.BuildTools is consumer-side only.
- `Modelwright.Core`: host- and serialiser-independent contracts and implementations for model registration, workspace snapshots, containment metadata, navigation, scoped registry, references, diagnostics and semantic validation.
- `Modelwright.Yaml`: references Core; YAML parsing and serialisation, scalar reference conversion, source mapping and code-first schema export. Schema export may use a shared serialisation contract descriptor from Core; do not depend on Generation or CLI.
- `Modelwright.Generation`: references Core; rendering contracts, planning, file identities, protected regions, manifests, formatting and safe filesystem application. No dependency on YAML, T4, CLI or an application metamodel.
- `Modelwright.Cli`: composes Core, Yaml and Generation; builder, DI registration, filesystem document provider, command execution and diagnostic rendering. Consumers can reference this package transitively or use lower-level packages directly.
- Future `Modelwright.LanguageServer`: optional separate package consuming shared modelling services (and generation ownership services if needed); no LSP protocol dependency in current packages. Do not ship an empty placeholder package. Reserve an integration point for a future command without implementing a general plugin/command framework.
- Consumer owns executable, C# metamodels, YAML documents, semantic validators, transformations, rendering templates and formatter configuration. No application- or domain-specific types in framework libraries. The generic engine (planning, manifests, protected regions, formatting, CLI) is target-language-agnostic; `Modelwright.Generation` additionally offers optional convenience helpers for C# and TypeScript, none of which the engine depends on: standard model data type identifiers (`ModelDataTypes`) with `ToCSharp` and `ToTypeScript` type mappings, C# XML and TypeScript JSDoc doc-comment formatting, and C# and TypeScript string-literal quoting (`StringLiteral`). They are basic defaults for consumers to use, wrap or replace; consumers remain free to ignore them and supply their own naming and mappings for any language. Composition is preferred to subclassing a monolithic generator.
- Builder exposes standard service collection and typed registration for models, programmatic model factories, index/resolution extensions, validators, transformations, formatters, root configuration and protected/output paths. Constructor injection is supported. Create a DI scope per workspace/execution, dispose it on completion; mutable snapshot services must not be singletons. Consumer services can choose normal DI lifetimes.

### 2. Workspace, documents and lifecycle

- Register each root CLR type with a deterministic discovery pattern, schema destination and optional singleton/collection cardinality. Support multiple roots and nested elements. A document must match exactly one registration unless a consumer explicitly resolves the ambiguity; conflicting registrations produce diagnostics. Sort discovered document identities ordinally for reproducibility.
- Expose a document provider returning document identity, text and registered root type, independent of filesystem reading. Default provider discovers saved files relative to the repository root. Loader must accept text and source identity directly. Future live provider can overlay editor buffers, including unsaved/new documents.
- Workspace build phases: discover and parse documents; register fresh programmatic models; establish containment and source mappings; create scopes and index symbols; resolve references; run semantic validators. Publish a coherent snapshot containing roots, all contained elements, documents, registry, references, source map and diagnostics.
- An invalid snapshot may contain successfully loaded documents and diagnostics for failures. Never generate from an invalid snapshot. Avoid misleading cascades from unparseable documents where practical. A snapshot is logically read-only after resolution; derived models and calculations must not mutate source objects. Explicit pre-generation normalisation is permitted if it produces coherent containment/index/reference metadata; no dedicated M2M engine.
- Programmatic models are supplied per snapshot through factories or equivalent fresh instances (avoid reusing mutable resolved graphs). They participate in navigation, indexing, resolution and validation; they have no YAML location by default and are not written automatically.
- YAML reading and writing are supported explicitly. Serialisation writes reference identifiers, not resolved targets. No preservation of comments, anchors or original formatting required. Generation cannot emit into model inputs; an explicit model-editing API is distinct from generation.
- Restrict supported YAML to JSON-compatible mappings, sequences and scalar data suitable for typed models; reject duplicate keys, unmapped properties, required/nullability violations and incompatible types. Align camelCase names and string-enum conventions between YAML and schema, including required versus nullable distinctions. Do not silently accept numeric enum representations that schema rejects. Document unsupported YAML features and handle aliases safely (reject cycles or unsupported aliases rather than accidentally creating multiple containment parents).

### 3. Declarative metadata, containment and navigation

- Support attributes equivalent to `ModelIdentifier`, `ModelScope` and `ReferenceScope`, plus programmatic overrides. Identifier metadata selects a string or consumer-provided identifier strategy; no mandatory Name property or interface. Scope metadata declares a scope boundary; reference metadata chooses resolution policy. Define deterministic precedence: explicit consumer override for a member takes priority over its attribute; contradictory registration is an error rather than last-writer-wins.
- Build a reusable metamodel descriptor from serialisable member contracts and attributes. It describes contained members, reference members (including collections), identifiers, scope boundaries and target types. It must be usable without an instantiated model for future LSP completion. Cache immutable type descriptors, not workspace objects.
- By default traverse serialisable complex model properties and collection items as containment; exclude scalar values, ignored/computed properties and reference wrappers' resolved targets. Support consumer overrides for unusual containment. Explicitly distinguish a domain relationship marked as containment from actual containment of metamodel objects.
- Use reference identity for model objects, scopes and parent maps, not record value equality. Reject actual containment cycles and ambiguous multiple parents. Resolved reference cycles are legal. Traverse each object once in a deterministic order; do not follow resolved edges.
- Provide root-only and all-instance typed queries (`GetRoots<T>`, `GetAll<T>`), parent/root lookup, children, ancestors and typed descendants. Queries include assignable subtypes and programmatic roots. Define ancestor/descendant queries as excluding self; root lookup of a root returns itself; parent of a root is absent. Preserve declared collection order within a document.

### 4. Registry and generic references

- `ModelReference<T>` is a typed wrapper containing a serialisable string identifier, resolution state and target value. Access to an unresolved value must produce a clear failure; provide a non-throwing way to inspect resolution state/target for validators and tooling. Only resolution infrastructure binds the target. Resolved objects must not be serialised or traversed as containment.
- Registry records symbol identifier, actual CLR type, scope, target identity and optional source range. Support registration of base/subtype targets through assignability rather than exact-type-only lookup. An enum can satisfy a reference to an abstract type model. Programmatic overrides may index additional symbols or select identifiers; avoid duplicate registration of the same symbol/object.
- Establish workspace global scope and nested scopes for marked model elements. A scope-owning element is registered in its enclosing scope; its members register in its own scope unless configured otherwise. Documents are not implicit semantic scopes. References in a document can resolve forward and across documents.
- Use ordinal, case-sensitive identifiers and scope segments. Require nonempty identifiers; reserve the qualified-name separator for scope paths or reject ambiguous identifiers. Qualified syntax uses dot-separated named scopes (e.g. Customer.Status); resolve from the global scope unless a custom policy defines otherwise.
- Global policy searches global symbols; Local searches nearest enclosing scope only; Ancestors searches nearest enclosing scope then successive parents (including global), stopping at the first scope with a compatible candidate; Qualified follows an explicit scope path; Custom delegates to a registered consumer strategy. Initial proposed default for an unannotated reference is Global; make this documented and configurable. A wrong-type symbol does not become a valid candidate. Candidate listing and actual resolution must use the same visibility/type rules.
- Index all symbols before resolving any reference. Resolve scalar wrappers and wrappers in collections using member metadata; include references within the same element/document as well as across documents. Record every occurrence, including unresolved ones, with identifier, expected CLR type, policy/scope, member identity, source range and resolved target when available. Expose lookup of candidates and incoming references.
- Detect duplicate identifiers in a scope when they have overlapping supported target types; never choose arbitrarily among assignable candidates. Different unrelated types may share a name only if resolution remains unambiguous for the requested target type; if a shared base reference makes them ambiguous report it. Support clear unknown-target, wrong-type and ambiguity diagnostics. Custom resolution must also record occurrences and diagnostics.
- Domain-specific constraints (e.g. relationship containment cycles, inverse consistency, enum values, identifier validity in generated languages) belong to registered validators, not generic registry logic. Demonstrate primitives and modelled enum types registered under a common abstract type, global entity relationships and local index-to-property references.

### 5. Source mapping and future LSP readiness

- Capture YAML source ranges for roots, contained objects, property keys/values, collection items and individual reference occurrences; retain document identity and a stable semantic/member path for diagnostics. Store separately from model classes using object identity and member/item identity.
- Use zero-based line/character positions, end-exclusive ranges and UTF-16 character units as the initial internal convention; explicitly translate YAML parser positions, including non-ASCII and CRLF. Distinguish unknown locations from zero positions. Programmatic objects may have no source range.
- Expose enough metadata to map model elements and resolved references to their source and enumerate references to a target; do not require generating templates or using CLI to build or validate a workspace.
- Shared diagnostics and modelling semantics must support both saved and live text providers. Future LSP can rebuild snapshots from editor overlays, publish diagnostics, provide completions, definitions, hover, references and rename. No requirement to handle incomplete YAML completion now; future tolerant syntax representation and incremental document synchronisation remain separate work.
- Static YAML LSP remains responsible for syntax/schema feedback; future model-aware LSP adds semantics without altering schemas. No automatic model-aware schema enumeration.

### 6. Code-first JSON Schema

- Native System.Text.Json.Schema exporter generates schemas from registered CLR root types and metadata alone. Do not load actual YAML models or registry symbols to produce a schema. Ensure all reference wrappers are represented as scalar strings, including generic collections, through contract/export customisation rather than exposing wrapper internals.
- Export names, required fields, nullable fields, collections, nested types, string enums and unknown-member restrictions consistently with YAML conventions. Description attributes are first-class. Support common metadata mappings where appropriate: range, min/max length or item count, regular expression, default value. Do not claim runtime validation of a metadata annotation unless loader or registered validation actually enforces it; document any tooling-only metadata and test structural parity for supported contracts.
- Produce a deterministic schema with declared compatible JSON Schema dialect; use a stable property/reference ordering. Prefer a dialect accepted by the target YAML language server; verify actual compatibility with the example. Schema is a derived artefact committed to Git, available before build; document YAML language-server schema association.
- Schema command requires no model instances and writes only changed registered schemas. Generation includes schema candidates in the plan; freshness check compares them. Prevent schema/output/manifest collisions and protected input writes. Explicitly registered schema destinations are derived outputs; on first use avoid clobbering an unrelated existing file without an explicit ownership/adoption policy (identical content may be adopted). Track managed schemas for stale cleanup as derived artefacts, or document an equivalent deterministic ownership mechanism.

### 7. Validation and diagnostics

- Provide typed semantic validator registration with context exposing workspace, source map and reporting helpers. Run on applicable contained and programmatic objects; support whole-workspace validators. Invalid/unresolved inputs must be handled without throwing unhelpful null errors. Exceptions from consumer code become actionable diagnostics with context; cancellation propagates.
- A common diagnostic includes code, severity (Info, Warning, Error), message, optional source range, path, model/member or region identifier, and transformation/template identity when applicable. Sort output deterministically. Model errors and generation errors prevent applying plans; warnings do not.
- Structural validation in headless CLI uses strict YAML loading and C# semantic validators, not a required separate JSON Schema runtime validator. IDE schema diagnostics are complementary. Model-only validation never renders templates or invokes formatters.
- Suggested stable initial codes: MOD001 unresolved reference; MOD002 duplicate identifier; MOD003 wrong target type; MOD004 invalid containment cycle; MOD005 ambiguity; MOD006 consumer inverse-relationship constraint example (not a generic domain rule). Define further codes for YAML parsing/contract errors and unexpected consumer failures.
- Generation codes: GEN001 generated structure modified; GEN002 disabled body modified/reset (error for standalone validation, warning for recovery in generation); GEN003 malformed marker; GEN004 duplicate region ID; GEN005 removed enabled region (warning); GEN006 missing owned file (error for standalone validation, silently recover in generation); GEN007 output collision; GEN008 unowned destination; GEN009 freshness difference; GEN010 stale file with enabled region (warning); GEN011 protected input/path violation. Add distinct codes for duplicate stable IDs, invalid manifests, formatter failures and I/O failures. Document codes and severity per command.

### 8. Transformation contract and T4 integration

- Registered transformations receive a validated workspace and emission context. An emission supplies destination path, rendering delegate or text, generation mode, optional stable output ID and optional template/transformation provenance. Rendering must return text, not perform filesystem writes. Engine handles all file operations and diagnostics. Use deterministic registration order; reject output conflicts irrespective of order. No automatic template discovery or custom orchestration language.
- Support arbitrary text output. Precompiled T4 via T4.BuildTools is the recommended consumer example; no T4 runtime dependency in framework. Verify actual build integration on all supported platforms, including generated class namespace and partial-class declarations.
- Prefer companion partial classes for strongly typed template parameters. Share reusable queries and naming in C# utility/extension classes and injected services; type mappings may use the optional `Modelwright.Generation` helpers (`ModelDataTypes.ToCSharp`/`ToTypeScript`) or consumer-owned equivalents. T4 class features/includes remain available. Demonstrate independent precompiled fragment composition using native `Write`. Keep output indentation literal in the templates and verify multiline output and newlines.
- Model-to-model transformations use ordinary C# and LINQ, with derived values or separate intermediate objects where useful. No mutation of resolved source workspace in rendering. Keep generated code structure in templates and reusable transformation logic outside.

### 9. File modes, identity and ownership

| Mode | Initial generation | Existing file | Stale behaviour |
|---|---|---|---|
| Overwrite | Create if unowned destination absent | Replace owned content after integrity validation | Delete owned file |
| PreserveRegions | Create with initial region states | Merge and validate ownership | Delete; warn if any enabled region exists |
| CreateOnly | Create only if absent | Leave unchanged, regardless of edits | Never delete |

- Create-only outputs never enter the ownership manifest and are not hashed. Existing create-only files are neither rendered nor formatted. Protected-region markers in a new create-only file are ordinary text and do not establish ownership. Reject simultaneous create-only and managed emissions to the same path.
- Switching an owned output to `CreateOnly` releases it after normal ownership validation: remove its manifest entry but keep the file byte for byte. Warn for each enabled region (GEN005) because protection is relinquished, not because its content is deleted. Switching an existing unowned file to either managed mode fails (GEN008); if the path is absent, either managed mode can create it. Switching from `PreserveRegions` to `Overwrite` removes region protection and warns for enabled regions whose content is discarded.
- Use root-relative canonical path as default identity. Stable IDs are optional, opaque case-sensitive strings unique across all managed emissions in a workspace. They take precedence over paths and are independent of domain identifiers. Create-only does not participate in move tracking.
- Match stable IDs first, then path-based emissions to previous path-only entries. Same ID at different path is a move: merge against previous file, then remove old path if not another final destination. Same path with different explicit IDs is not silently the same artefact; reject ambiguous ownership changes rather than discard custom code. Proposed transition policy: allow adding/removing a stable ID at the same otherwise-unambiguous path, preserving regions and updating manifest, provided no other identity claims either entry. Do not fall back by path when both IDs exist and differ.
- Reject duplicate IDs in prior manifest or new plan, duplicate final paths and moves into unowned existing files. For initial simplicity reject moves into paths owned by another prior identity, including swaps, unless a future explicitly supported atomic move graph is introduced. Plan a move as a new destination write plus old path deletion, not a direct filesystem rename; preserve old enabled bodies by ID. A missing old file yields normal recreation with no warning; content cannot be recovered from hashes.
- Path-only renames are deletion and creation, with enabled-region warning on stale deletion. Do not infer renames by similar contents. Stable file identity does not itself refactor custom code or region identifiers.

### 10. Protected region semantics and parser

- Public helpers emit opening/closing markers with stable ID, opening enabled boolean, and appropriate comment style. Support line comments (C#/TS/JS), JSX comment expressions, XML/HTML comments and hash comments. Line style is the general default; consumers can configure contextual defaults or specify style explicitly. Mixed styles in a file are valid. Framework does not infer JSX context solely from extension.
- Markers are full-line comments with an opening payload `<protected id="validation" enabled="false">` and a closing payload `</protected id="validation">`. These are comment payloads, not XML documents. The exact wrappers are `// …`, `{/* … */}`, `<!-- … -->`, and `# …`; both markers of a region use the same wrapper. Helpers emit no indentation or line ending and default the enabled state to `false`.
- The marker names and attributes are case-sensitive and appear in the order shown. Attribute values use double quotes, and `enabled` must be exactly `true` or `false`. IDs are case-sensitive, nonempty, unique per file, and consist only of ASCII letters, digits, `_`, `.`, `:`, or `-`, without `--` (which is invalid in XML comments).
- Spaces and tabs are allowed before and after the comment, around the payload and `=`, before the final `>`, and inside the JSX braces around the block comment. At least one space or tab separates the marker name from its first attribute and the two opening attributes. A comment is reserved if its first non-whitespace payload characters are `<protected` or `</protected` followed by the end of the payload or by a character other than a letter, digit, `_`, `.`, `:`, or `-`. Other comments and inline comments are ignored.
- Reject nested regions, unmatched ends, mismatched IDs/styles, invalid state and malformed reserved markers (GEN003); reject repeated IDs (GEN004). Empty bodies are valid.
- Parser returns ordered spans for opening marker, body and closing marker, ID, enabled state and style. Preserve original body text including whitespace and line endings when no after-merge formatter is configured. Do not perform arbitrary string substitutions across code. Recognise formatter-compatible harmless whitespace changes around markers; validate reserved markers again after formatting.

| Existing region | Candidate region | Result |
|---|---|---|
| Absent | Present | Candidate body and initial state |
| Enabled | Present | Existing body and enabled state; candidate marker placement/style |
| Disabled | Present | Candidate body; retain disabled state |
| Enabled | Absent | Remove and warn (GEN005) |
| Disabled | Absent | Remove silently |

- Existing state always wins for matched IDs. Moving a region within a file or stable-ID move preserves its body by ID. Renaming region is removal plus creation. Warn for any removed enabled region, even if its body still equals default. If a region changes comment style preserve body provided new marker context is valid; framework does not guarantee generated-language compilation. No automatic reindentation absent opt-in formatting.
- Disabling a previously customised region is permitted; standalone ownership validation may report its non-default body, but normal generation resets it and emits a warning if content is discarded. No reset command needed. Same recovery policy applies to any changed disabled body because the manifest does not store previous enabled state. Generated structure modifications outside region bodies remain blocking errors.

### 11. Manifest and integrity validation

- Maintain a versioned, deterministic JSON manifest containing only managed outputs and their ownership information. Each entry identifies canonical relative path, optional stable ID, generation mode, transformation/template provenance, structural hash and, for preserve-regions mode, a sorted map of region IDs to generated baseline body hashes. Track managed schemas as derived output as described above. The manifest itself is a reserved engine-managed destination, not a transformation output.
- Store SHA-256 hashes in a consistent lowercase hexadecimal representation with an algorithm prefix. Compute over UTF-8 text after normalising CRLF and lone CR to LF. Preserve all other whitespace. Use stable ordering for entries, keys and region IDs, stable indentation and newline convention. No timestamps, duration, absolute paths, machine data, random values, execution counters or enabled custom-body hashes.
- Overwrite-mode hash covers the complete generated file. Preserve-regions structural hash covers the entire text with each region body removed and only the enabled-state token canonicalised to false. Keep IDs, marker placement, comment style and all other generated text in the structural hash. Validate marker syntax before hashing.
- Region hashes represent generated default content, not custom enabled body content. Standalone validation compares disabled bodies against their baseline and ignores enabled bodies. Changing the enabled flag or editing an enabled body is permitted without a manifest update. A region ID removed or edited directly in a file changes structure and is an error; legitimate removals must originate from a new generation plan.
- Hash formatting contract: calculate structural hash from final merged/formatted candidate and disabled region baselines from actual final disabled bodies. For enabled regions use the candidate default body after before-merge formatting, or an equivalent deterministic baseline produced by formatting a default-body candidate through the configured pipeline. Do not derive enabled region hashes from enabled custom bodies. If after-merge formatting makes a disabled baseline dependent on surrounding custom content, use the actual final disabled body as baseline. Document that formatter-induced changes to generator-owned structure/defaults can legitimately change manifest hashes. No churn merely from editing an enabled region when it does not affect generator-owned output.
- Read-only file ownership validation reads manifest and files; never load models, invoke transformations, run formatters, update manifest or repair files. Support all owned files or an explicitly selected file. Report missing managed files, malformed markers, structural modifications and modified disabled bodies. Unowned or create-only file is not subject to ownership hashing; an explicit query may report it as unowned without treating independently owned code as an error. Missing/invalid manifest is not guessed from file naming; an absent manifest is valid for a fresh workspace with no managed history, while existing output destinations remain unowned until properly generated/adopted under explicit policy. Reject corrupt, unsupported-version or internally inconsistent manifests.
- In generation, structural ownership errors abort even when output would be stale, to avoid silently deleting unauthorised changes; missing owned files are recreated when still expected, or removed from manifest when stale, without warning. Disabled bodies differing from baseline are regenerated and warn if discarded. Enabled bodies are preserved unless explicitly removed or formatting configured to affect them. Manifest is written last and only when bytes change.
- Manifest is an ownership snapshot, not a security boundary or backup. Do not manually modify it in normal workflow. Missing files cannot restore their custom contents from hashes. Git history is recovery for committed custom code; no hidden backups or historical region store in v0.1.0.

### 12. Formatting pipeline

- No formatting unless consumer configures it. Provide a generic async formatter contract receiving candidate text and logical destination path plus cancellation; returns formatted text. A built-in external process adapter supports path/extension matching, executable, discrete arguments including candidate-file placeholder, working directory and configurable timeout. Consumers may register their own formatter implementations. Do not hard-code specific formatters or commands into framework.
- Formatters execute in registration order within each stage: BeforeMerge then AfterMerge. Default stage for configured formatters is AfterMerge. BeforeMerge sees template output/default bodies; AfterMerge sees complete merged file and may format enabled region content. Users choose tool semantics (including lint-fix behaviour) explicitly. Exact preservation is guaranteed only without after-merge formatting.
- Apply formatting in planning, including check and dry-run, on staged candidate text/files only. For create-only outputs format only initial creation. Stage files with appropriate suffix and make project-relative configuration discovery possible via explicit working directory/configuration arguments or custom adapter. Avoid invoking tools on actual output paths, whole-repository globs or other inputs. Capture output, handle nonzero exit, timeout, cancellation and unexpected missing candidate as diagnostics. Dispose temporary artifacts. Do not forward verbose process output during successful runs.
- Parse and validate region markers before and after each stage. Formatting must not change region identity, enabled state, count or ordering, remove/introduce marker boundaries, or render markers invalid. If it does, reject plan. A configured after-merge formatter may change custom content and generator-owned content according to its documented rules; no claim that arbitrary lint fixes are whitespace-only. Compute ownership hashes after final formatting. Tests must establish repeatability with context-sensitive formatting and enabled/disabled bodies.
- Check/dry-run must not write tracked repository files. External commands and consumer-written C# are trusted extensions, not sandboxed processes; document the contract and limitations. No formatter caching or incremental dependency graph initially. Example opts into CSharpier and Prettier, with ESLint as an optional ordered second formatter; pin or document compatible tool versions and actual invocations.

### 13. Root, paths and input protection

- CLI root option is primary; programmatic configured root is optional fallback, then current working directory if neither is specified. Resolve root to canonical absolute location once per invocation. All configured relative discovery, schema, manifest, formatting and output paths are interpreted relative to root. Manifest paths use forward slashes and are relative to root, never machine-specific.
- Enforce containment of destinations and managed deletions within root and configured allowed output paths if present. Reject absolute output paths, escaping traversal, invalid paths, filesystem-equivalent collisions, protected destinations and symlink/reparse-point escapes. Use filesystem-aware path equality for collisions (including case-insensitive platforms); canonical persisted paths remain deterministic. Reject ambiguous aliases. Validate existing path components and parent directories for both writes and deletions; recheck before applying. A conservative policy that rejects symlinked output components is acceptable initially and simpler than following them safely.
- Automatically protect discovered model documents and registered model input patterns (including missing inputs), generator metamodel/template/source inputs identified by the consuming project and configured protected paths/globs. Provide explicit consumer registration for generator project root/source input directories; precompiled templates do not necessarily expose their original paths at runtime. Kitchen-sink configuration demonstrates protecting all generator inputs. Derived schema and manifest destinations are explicit exceptions only to general output selection, never to protected input rules.
- Apply protection to every filesystem mutation, including schema generation, create-only writes, stable moves and stale deletion, even if a malformed manifest claims ownership. An existing unowned file at a managed destination is a conflict, not an invitation to overwrite. Create-only may leave an existing unowned file alone but must not target a protected input. Reject collisions with manifest and schema destinations. No unrestricted recursive output directory deletion or cleanup based on file extension.
- Engine cannot prevent arbitrary application C# or external tools from directly writing outside its API. This is an accidental-misuse safeguard, not a sandbox. Document trusted consumer extension requirement.
- Line endings of generated output are configurable (implementation decision made after the initial spec; the original draft only fixed the newline convention). `GenerationEngine.LineEnding` takes `GenerationLineEnding.Auto`, `Lf` or `CrLf`; `Auto`, the default, writes CRLF on Windows and LF elsewhere. A root configuration file `.modelwright.json` in the root may set `{ "lineEnding": "auto" | "lf" | "crlf" }`; it is optional, and absent or unset means `auto`. It must be a JSON object with only that property, exactly once, with an exact lowercase string value; invalid JSON, unknown properties, duplicates and bad values are errors naming the file. The CLI `--line-ending` option overrides the file. Precedence: `--line-ending`, then `.modelwright.json`, then `auto`. The setting applies to `schema`, `check` and `generate`, which read the file only for those commands; other commands reject the option.

### 14. Generation plan and application algorithm

- Always plan the complete workspace. No filtered generation by model or transformation in v0.1.0. Full generation is required for safe stale detection. A plan is a read-only description of creates, updates, moves, deletes, unchanged files, manifest/schema changes and diagnostics.
- Planning sequence:
  1. Resolve root, configuration and protected paths; load and validate model workspace including all references. Abort on errors.
  2. Read/validate prior manifest and ownership of current existing files. Treat missing expected files as recoverable and modified disabled bodies as warnings for generation; structural modifications and malformed markers remain errors. Capture actual file content and fingerprints for subsequent comparison.
  3. Execute all registered transformations to collect complete candidate emissions, and derive static schemas. Reject render errors, duplicate IDs/paths, unsafe destinations and conflicting artefacts before applying anything.
  4. Match current outputs against prior manifest by stable ID then applicable path rules. Identify create-only existing files to skip. Validate destination ownership and move safety.
  5. For each managed candidate, parse markers, run before-merge formatters, merge matching enabled bodies and retain existing states, replace disabled bodies, and warn on removed enabled regions. Run after-merge formatters and validate marker integrity. Build final text and ownership hashes. For overwrite outputs, protected-region markers are not operative; preferably reject emitted reserved region markers in overwrite mode to avoid misleading ownership. For create-only initial files, markers do not grant framework ownership; document or reject them consistently.
  6. Compute stale outputs from prior managed identities not represented by current plan, including managed schema removals if tracked. Treat stable moves as continuation of prior identity, with old path cleanup; never delete a path that is a final destination. Stale missing outputs need no deletion. Validate ownership and input protections. Warn for stale files containing enabled regions (GEN010); do not block solely because custom content will be removed.
  7. Compare final text and canonical manifest serialization to existing bytes/content; determine changed-only writes, moves and stale deletions. Use deterministic newline/encoding conventions for generated outputs and schemas (the configured line ending for outputs and schemas, always LF for the manifest, UTF-8 throughout); preserve existing custom body content when formatting policy requires. Return complete plan with diagnostics and no application writes.
- Applying a valid plan: recheck destination/path and captured file state to detect concurrent edits (fail rather than overwrite unexpected changes). Create parent directories as needed; write via temporary sibling and atomic replacement where practical; create/update/move destinations before removing stale/old files; apply schema changes; write manifest last. Skip all unchanged writes, including manifest/schema. Do not remove empty directories automatically. Report I/O failures and nonzero exit; do not claim all operations succeeded. Full rollback/transaction journal is deferred; document that partial I/O failure may require restoring/reconciling files using Git. Avoid concurrent apply operations against the same workspace; initial single-writer assumption and explicit detection are sufficient.
- Warnings are nonblocking. Removing an enabled region/file is legitimate. Emit affected path and region IDs (and number of regions for stale file) before or in the operation summary; no mandatory interactive prompt. Dry run previews the same warning without discarding content. Do not add a warnings-as-errors requirement initially.
- `check` reuses full planning and compares expected files, schema and manifest, including stale outputs and stable moves. It does not apply changes. Any required write/delete/move or ownership/model error results in nonzero status. It must not mistake an enabled body edit for staleness when no formatter or generated-context change requires a rewrite. A changed disabled body is a difference and therefore fails check even though generate can reset it.
- Determinism applies to identical model/metamodel/template/configuration inputs (including the effective line ending, which under `auto` depends on the operating system; set `lf` or `crlf` in `.modelwright.json` for identical bytes across platforms), formatter versions and existing permitted custom state. The engine cannot force arbitrary consumer code or formatters to be deterministic; document that transformations must avoid time/randomness/unordered iteration and uncontrolled external inputs.

### 15. CLI contract

| Command | Behaviour | Writes managed artefacts | Executes transformations |
|---|---|---|---|
| `schema` | Export static registered schemas | Schemas and associated ownership metadata only | No |
| `validate models` | Load, resolve and validate workspace | No | No |
| `validate files` | Validate manifest ownership of all managed files | No | No |
| `validate files <path>` | Validate selected file ownership | No | No |
| `validate` | Model validation and file ownership validation | No | No |
| `check` | Plan full generation; test freshness of output/schema/manifest | No | Yes |
| `generate --dry-run` | Plan full generation; summarise intended operations and warnings | No | Yes |
| `generate` | Plan and apply full generation | Changed artefacts only | Yes |

- `schema`, `check` and `generate` accept `--line-ending auto|lf|crlf`, overriding `.modelwright.json` (see section 13); an invalid or missing value, or use with another command, is a usage error. Ownership hashes are computed over LF-normalised text, so the selected line ending never affects ownership validation.
- Provide root option consistently; optional programmatic default. Include help and usage errors. No interactive requirements for agents/CI. Exit 0 on success (including warnings, and valid dry-run with pending changes); nonzero on validation, planning, formatting, usage or I/O errors, and on stale `check`. Document exit codes (0 success, 1 failure, 2 usage is a suitable initial convention). No `lsp` runtime implementation yet.
- `schema` is a targeted derived-artefact operation, not partial application generation: it must not remove application outputs or modify unrelated manifest entries. If tracking schema ownership in the shared manifest, update only schema entries and preserve others; handle missing manifest safely. This exception must not weaken the complete-plan stale deletion rule for `generate`.
- Default output concise: counts of documents/models, emitted artefacts, created, updated, moved, deleted, unchanged, warnings, errors; include paths/IDs for diagnostics and dry-run changed actions. No dumping generated code. Stable diagnostic formatting with path/range when available. Machine-readable JSON diagnostics/summary desirable and low-cost if practical, but not a release blocker; document if deferred. Send errors to stderr or documented diagnostic stream; future LSP transport requires stdout reserved for protocol.

### 16. Kitchen-sink consumer and documentation

- Deliver one comprehensive executable example project using public framework APIs and precompiled T4. It must demonstrate setup/registration, DI, code-first metamodels, nested/split YAML, enum and entity references, built-in types, local index/property references, global/cross-file/qualified and same-file references, model navigation, validators, schema association, source diagnostics and all generation modes. Include representative C# entity/enum/DTO/service and TypeScript interface/React component output, mixed JSX/line markers, shared utilities, typed partial template parameters and fragment indentation composition.
- Demonstrate stable identity rename preserving custom regions, missing-file recreation, stale deletion, removed-enabled warnings, disabled-region resets, ownership failure and repair, unchanged regeneration, dry-run/check and opt-in formatter stages. Document how to run with formatting disabled and how to install/configure CSharpier and Prettier (and optional ESLint). Example may include minimal compilable generated application projects or equivalent verification harness; avoid turning it into a production inventory system. Verify generated C# and TS/TSX syntax/build as part of integration tests where practical.
- Human docs must cover package installation, consumer project build/run, root configuration, metamodel attributes, registration, YAML serialisation limits, static schemas, references and scopes, DI and validators, source navigation, T4 setup and composition, generation API, protected marker syntax, modes, identity/rename rules, manifest ownership, path protection, formatting, CLI, diagnostic reference and failure recovery. Explain limitations and explicit non-goals. Include XML docs on public APIs. Use examples tested against the released API, not pseudocode alone.
- Provide three reusable agent skills: `modelwright-setup`, `modelwright-modelling`, `modelwright-generation`. Setup covers packages, configuration, root and T4 build setup; modelling covers schema, metamodels, YAML, scopes, references and validation; generation covers transformations, composition, modes, regions, manifests, formatting and CLI. Skills should be modular, concise, independently discoverable and supplemented by consumer-specific architecture instructions. Include guidance to prefer models, extend reusable abstractions only where justified, implement unique behaviour in enabled regions or independent files, avoid editing generated structure or manifest/schema manually, validate files after source edits, generate after input edits and run freshness/build/tests before task completion. Do not require agents to read all generated output. Skills and human docs must agree with actual CLI/API behaviour.

### 17. Repository, packaging and release

- Public GitHub repository; MIT licence; coordinated SemVer across packages starting at 0.1.0. Package prefix `Modelwright`; do not claim ownership or availability of package IDs without checking before publication. Use centrally pinned dependencies and reproducible builds where practical; use consistent package metadata, source links/repository metadata and public XML documentation.
- Organise source by four package projects, tests by public seams, one kitchen-sink example, documentation and agent skills. Avoid committing build outputs or secrets. Generated example source, schemas and manifest are committed to demonstrate repeatability. Include contributor instructions for building/testing locally. No fixed source file layout mandated beyond package boundaries.
- GitHub Actions CI on Linux, macOS and Windows: restore, build, test, verify sample generation and freshness (via the kitchen-sink tests), and, on Linux only, pack all four packages with `dotnet pack` in Release to confirm they build as packages; the release workflow publishes them. Validate T4 preprocessing on all three platforms. Test formatting with deterministic fake adapter and actual tools in example integration where feasible; avoid flaky live-network dependencies in unit tests. Pin SDK and compatible tooling. Release only after tests pass.
- Tagged releases produce all version-matched `.nupkg` artefacts (optionally symbols), publish to GitHub Packages using least-privilege authorised workflow credentials, and attach packages to public GitHub Release for anonymous download. Document adding GitHub package source and authentication (public NuGet packages on GitHub Packages still require supported credentials), local directory feed from release assets, and build/pack from source. No nuget.org publication initially. Do not embed tokens in docs or committed NuGet configuration. Use a release workflow with appropriate package write permission and documented visibility settings.
- Initial implementation sequencing: Core metadata/workspace/registry and behavioural tests; YAML conversion/source maps/schema; Generation planning/regions/ownership/formatters; CLI composition; kitchen-sink consumer and docs/skills; cross-platform acceptance and release automation. Use vertical integration early to validate real consumer ergonomics and avoid speculative interfaces.

## Testing Decisions

### Public testing seams

Prefer tests through stable public behaviour, not private methods, reflection implementation details, concrete collection choices or class counts. This is greenfield, so there are no existing seams or project test prior art to reuse. The following seams are proposed based on the agreed architecture; they are the smallest practical set of independent public boundaries:

- **Workspace construction and query seam:** registered metamodels plus document text/provider and programmatic models produce a snapshot with navigable objects, references, source ranges and diagnostics. Exercises Core and Yaml together for most modelling cases. Test serialisation/schema output through their public APIs, not parser internals.
- **Generation planning/application seam:** a configured engine, valid workspace and temporary repository produce a plan, final files and manifest. Use simple deterministic render delegates for most cases; exercise real T4 through the kitchen-sink project. Test ownership validation through its public read-only API. This seam covers protected regions, formatting, identity and stale cleanup together; focused parser/marker helper tests are appropriate because they are reusable public contracts, not implementation details.
- **Consumer CLI seam:** launch the kitchen-sink generator (or invoke the public host) against temporary copies of the example, observe exit codes, diagnostics and filesystem changes. This is the highest end-to-end seam and primary acceptance test for package composition. Test actual command behaviour, including no-write guarantees, not argument parsing internals.

Use xUnit. Prefer real temporary directories and deterministic test metamodels over extensive filesystem mocks. Inject a controlled formatter and failure adapter where necessary to test cancellation, errors and isolation without relying on external executables. Use real external tools and T4 in integration tests to establish actual compatibility. Do not treat snapshots of generated output alone as proof of semantic validity; compile/check representative targets. Assert no-write operations using contents and modification times or a suitable observable filesystem seam. Run repeated tests with input discovery order changed to verify determinism.

### Model and schema acceptance matrix

| Case | Expected externally observable behaviour |
|---|---|
| Valid root, nested models and multiple documents | Correct typed workspace and document identities |
| Missing required member, null violation, unknown property, bad enum or duplicate key | Model diagnostic; no generation writes |
| Bad singleton cardinality or ambiguous root registration | Clear registration/load diagnostic |
| Round-trip ordinary YAML with references | Same semantic values; identifiers remain scalars; resolved targets not persisted |
| Two equal-valued record instances | Distinct source locations and parent identity |
| Root/all/child/parent/ancestor/descendant queries | Correct containment-only results, including derived types and programmatic roots |
| Same-file and cross-file forward references | Resolve identically regardless of load order |
| Ordinary cyclic references | Resolve without containment recursion |
| Actual containment cycle or multiple parents | Diagnostic; generation blocked |
| Local property reference with identically named property elsewhere | Resolves within correct enclosing scope |
| Ancestor scope shadowing | Nearest compatible visible symbol wins |
| Global and qualified reference | Resolve intended scope/target |
| Unknown, wrong-type or ambiguous reference | Specific diagnostic at scalar occurrence |
| Duplicate symbol in same effective scope | Diagnostic, no arbitrary selection |
| Abstract type reference to primitive and modelled enum | Both resolve via compatible CLR type |
| Custom index/resolution strategy | Works with framework metadata and occurrence recording |
| Programmatic model factories and repeated workspace builds | No stale references or mutable state leaking across snapshots |
| Unsaved content supplied instead of disk | Provider text is authoritative; validation matches same text on disk |
| Invalid document alongside valid documents | Invalid snapshot, available successful models and precise diagnostics; no generation |
| Source location on scalar, property, nested object and collection item | Correct document, zero-based UTF-16 range, including Unicode/CRLF |
| Reference occurrence lookup and incoming references | Correct targets, scope and ranges, including unresolved occurrences |
| Static schema generation with/without actual models | Identical output for identical CLR metadata |
| Schema required/nullability, enums, descriptions, unknown fields and reference scalar | Matches supported YAML contract; editor-compatible dialect |
| YAML accepted/rejected structural cases compared with generated schema | Agreement for supported contract; documented tooling-only annotations |
| Schema repeated unchanged | No rewrite; no application generation |
| DI validator/service and snapshot lifetime | Correct injection and isolated workspace scope |

### Generation and protected region acceptance matrix

| Case | Expected externally observable behaviour |
|---|---|
| First generation, all three modes | Correct files; only managed outputs recorded |
| Identical second generation | No file, schema or manifest rewrites |
| Model/template change | Correct new output; unrelated files untouched |
| Existing create-only edited | Preserved, not formatted or ownership-validated |
| Existing unowned managed destination | Blocking diagnostic, no changes |
| Enable region and edit body | Standalone ownership passes; no manifest churn; generation preserves body absent after-merge formatter |
| Enable region without editing body | Pass; retain enabled state |
| Template toggles default of existing region | Existing state wins |
| New enabled/disabled region | Correct initial state and body |
| Change template default for disabled region | New body and baseline hash |
| Change template default for enabled region | Existing custom body retained; generated baseline may change |
| Edit disabled region | Standalone validation fails; generate resets and warns; check fails until current |
| Disable customised region | Reset with warning; no explicit reset command required |
| Disable unmodified region | Retain disabled state, no loss warning if body matches baseline |
| Remove enabled region (including untouched default body) | Warning, successful generation, region absent from manifest |
| Remove disabled region | Silent successful removal |
| Move region within file or change comment style | Preserve matching enabled body by ID |
| Rename region | Remove/introduce; warn if old enabled |
| Empty enabled region | Valid; empty body preserved |
| Mixed line/JSX/XML/hash comment styles | Supported correct parsing and preservation (in appropriate target syntax) |
| Malformed/unmatched/mismatched/nested/duplicate markers | Error before writes, never silently ignored |
| User edits marker ID or generated structure | Ownership error, generation blocked |
| LF vs CRLF | Same ownership hash; no false violation due solely to line ending normalisation |
| Missing managed expected output | Standalone validation/check fail; generate recreates silently |
| Stale managed file | Delete and remove entry |
| Stale file containing enabled region | Delete and warn; exit success |
| Stale file with unauthorised structural changes | Abort rather than delete unvalidated content |
| Stale unowned/create-only file | Never delete |
| Stable ID same, destination renamed | Preserve enabled regions across move; old path removed |
| Rename without ID | Delete/create with applicable warning |
| Stable ID duplicate or path collision | Error before writes |
| Move into unowned or another identity's prior path | Error before writes |
| Add/remove stable ID at unambiguous same path | Preserve content and update identity as documented |
| Mode transition | Ownership release/claim and custom-loss warnings follow documented policy |
| Invalid/corrupt manifest | Error; do not infer ownership |
| Missing manifest and existing managed destination | Unowned conflict; no silent adoption of source |
| Output targets model/template/input, manifest or colliding schema | Error before writes; stale deletion also protected |
| Absolute/traversal/symlink path or filesystem-equivalent collision | Error; never write outside allowed root |
| Schema-only command | Only schema and relevant ownership metadata changed; other outputs untouched |

### Formatting, CLI and failure acceptance matrix

| Case | Expected externally observable behaviour |
|---|---|
| No formatter configured | No invocation; custom body verbatim |
| Multiple formatters on same extension | Correct stage and registration order |
| BeforeMerge formatter | Candidate formatted; custom body verbatim |
| AfterMerge formatter | Whole merged output formatted; final ownership validates |
| Formatter changes generator-owned content based on custom body | Final structural/default hashes coherent; repeated generation stable |
| Formatter corrupts marker, changes state or removes region | Error, no managed writes |
| Formatter failure/timeout/cancellation | No application writes during plan; temporary artefacts cleaned |
| Formatter during check/dry run | Candidate staging only, no application changes |
| Template throws after other successful emissions | No managed output writes |
| Late invalid path/conflict | No partial logical plan application |
| Model changes without generation | Ownership passes; check fails |
| Enabled body edit without applicable formatting effects | Ownership/check pass; no manifest change |
| Dry-run with updates/moves/deletes | Correct operations and warnings; success; no writes |
| Check with stale file or stale schema/manifest | Nonzero status; no writes |
| Validate files with invalid model/template inputs | Ownership-only operation does not render or parse model content (compiled host must still be runnable) |
| Validate models with broken output | Model-only operation ignores ownership; no writes |
| CLI explicit root override | Correct discovery/destinations irrespective of invocation directory |
| Concurrent file change between plan and apply | Detected, no overwrite of newly modified file |
| Injected apply I/O failure | Nonzero exit and useful context; no false success; manifest not advanced before file operations complete |
| Warning-only generation | Exit 0 and concise warning summary |
| Real T4 partial, helper and multiline fragment | Compiles and renders expected C#/TSX; native indentation verified |
| Kitchen-sink generated application | Representative C# and React/TypeScript compile/type-check; repeated generation and check succeed |
| Build/restore packages on supported OSes | Package references, T4 build and CLI work on Linux/macOS/Windows |

Acceptance for v0.1.0: all required behavioural matrices covered by automated tests or documented reproducible acceptance procedures for external tooling; kitchen-sink demonstrates every major public capability; CLI output minimal and actionable; published package artifacts consume correctly; no application- or domain-specific coupling in framework packages (optional C#/TypeScript convenience helpers in `Modelwright.Generation` are permitted because the engine does not depend on them and consumers may ignore or override them). Treat failures as bugs or explicitly document a changed contract before release.

## Out of Scope

- Implementing the LSP protocol server, editor extensions, live buffer overlay provider, tolerant incremental YAML parsing or completion/rename handlers now. Core support is required, not the server itself.
- Model-aware JSON Schema enumeration of current symbols or other model-instance data; schemas are static metamodel artefacts only.
- Heavyweight metamodel framework, custom textual DSL, Ecore/XMI import, full EMF semantics, automatic bidirectional synchronization or dedicated M2M/orchestration language.
- Lossless YAML round trips preserving comments, layout, anchors and formatting; YAML serialisation is semantic.
- Partial generation or selection by model/transformation; dependency graph, formatter caching and advanced incremental computation.
- Runtime T4 compilation, custom template compiler or indentation engine; T4 is recommended, not mandatory.
- Nested protected regions, automatic custom code refactoring across language constructs, heuristic rename detection or content backup in manifest.
- Automatic manifest reconstruction, full transactional rollback, repository-wide cleanup of unknown files, security sandbox for arbitrary consumer code/formatters, robust concurrent-writer coordination beyond safety checks.
- Comprehensive domain-specific reusable application packages, production-ready CRUD framework or universal C#/React metamodel; example demonstrates rather than dictates architecture.
- Full generic host, elaborate command extension framework, MCP server, hosted service or AI integration inside engine; AI operates externally through CLI and skills.
- `dotnet new` scaffolding template initially; one documented kitchen-sink consumer is sufficient.
- nuget.org publication initially; GitHub Packages, public release assets and source build are required distribution options.
- Benchmark-derived token savings guarantees. Token efficiency is an objective; quantitative comparison can be measured after implementation.

## Further Notes

### Decisions and assumptions for implementers

- Post-spec decisions: (a) the framework ships optional, overridable C#/TypeScript convenience helpers in `Modelwright.Generation` (type mapping, doc comments, string-literal quoting) while the engine stays language-agnostic; (b) generated line endings are configurable (`Auto`/`Lf`/`Crlf`, CLI `--line-ending`, `.modelwright.json`) rather than a single fixed convention, with `Auto` as the default.
- The agreed product is a reusable open-source framework, not the earlier single-application generator. Earlier proposals to fail on removed enabled regions, block generation on modified disabled bodies, require explicit reset, warn on missing output, restrict identity to path only or prohibit formatting enabled regions have been superseded by the decisions above.
- C# metamodel metadata, static schema, YAML instances, resolved workspace and generated output are separate concerns. Model identifiers and optional stable output identities are different concepts; neither requires universal UUIDs. Output stable identity is consumer-supplied and opaque.
- Some low-level defaults were selected to make the spec implementable rather than left ambiguous: case-sensitive model identifiers, dot-qualified scopes, global default reference policy (configurable), zero-based UTF-16 ranges, strict collision handling for move swaps, explicit stable-ID transition policy, root fallback and schema ownership handling. These are proposed implementation defaults, not separately negotiated requirements. Preserve agreed observable behaviour if refinements are necessary and document deviations in decisions/ADRs.
- The framework is designed for trusted extension code. File protection and ownership validation detect accidental edits and destructive plans, not malicious code with arbitrary .NET/process access. Formatters may rewrite custom content if opted into after-merge execution. Removing or disabling a region or removing a stale file can permanently discard uncommitted content; warnings are intentional but nonblocking. Git is recommended for recovery.
- Validate package/API compatibility and actual T4 preprocessing, YAML converter/source mapping and native schema export against selected dependency versions during implementation. No existing prototype has been compiled in this conversation. Do not assume illustrative APIs from earlier discussions are already implemented.
- Use the glossary consistently: metamodel = C# type/metadata definitions; model = application instance; document = source text with identity; workspace = model graph snapshot; containment = model ownership tree; reference = typed link to target; scope = symbol visibility boundary; transformation = consumer orchestration; emission = candidate output; protected region = stateful customisation boundary; manifest = deterministic ownership snapshot; plan = validated proposed changes; ownership = integrity against manifest; freshness = equivalence to current complete generation plan.

### Specification provenance and delivery

This specification synthesises the agreed greenfield architecture and follows Matt Pocock's [to-spec skill](https://github.com/mattpocock/skills/blob/main/skills/engineering/to-spec/SKILL.md): user-facing problem/solution, extensive user stories, implementation and behavioural testing decisions, explicit scope and notes. No existing repository, glossary or ADRs were supplied, so no repository inspection or existing-test prior art is claimed. The testing seams above are proposed from the agreed boundaries; they have not received a separate confirmation round. The requested deliverable is standalone Markdown, not a published issue. If publishing through the skill later, configure the issue tracker and triage vocabulary (the skill recommends `/setup-matt-pocock-skills`) and use its ready-for-agent workflow. No issue or release has been created.
