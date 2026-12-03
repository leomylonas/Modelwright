# Modelwright documentation

Modelwright is a set of NuGet packages for model-driven generation. You write metamodels (C# classes), models (YAML), validators and transformations (C#); the framework loads, validates, plans and safely writes the generated files. Start with the [README](../README.md) for the overview, then:

| Page | Covers |
|---|---|
| [Getting started](getting-started.md) | Package installation, consumer project build and run, root configuration |
| [Models](models.md) | Metamodel attributes, registration, YAML limits, static schemas, references and scopes, DI and validators, source navigation |
| [Generation](generation.md) | T4 setup and composition, generation API, protected markers, modes, identity, manifest ownership, path protection, formatting |
| [CLI](cli.md) | Commands, options, output, exit codes |
| [Diagnostic reference](diagnostics.md) | Every framework diagnostic code, with its severity per command |
| [Failure recovery and limits](recovery.md) | Recovery steps, trusted extensions, Git recovery, limitations and non-goals |

Every code sample marked as a kitchen-sink excerpt is quoted verbatim from [`examples/KitchenSink`](../examples/KitchenSink), the compiled example consumer, and a test checks that it still matches. Read that example alongside these pages.
