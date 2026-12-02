# Core describes the serialisation contract with System.Text.Json attributes

`MetamodelDescriptor` in `Modelwright.Core` reads `System.Text.Json` attributes (for example `[JsonIgnore]`) so that the YAML loader and the schema exporter share one contract. This couples Core to a serialisation library, but `System.Text.Json` ships with the .NET shared framework, so Core takes no package dependency. The descriptor is static and cached with no composition point, and consumers already rely on `[JsonIgnore]`, so abstracting it behind a Core-owned attribute or provider would add public surface and a second convention without a present need.

## Considered Options

- A Core-owned ignore attribute, translated by Yaml. Dropped for now: it would break consumers using `[JsonIgnore]` and duplicate an existing convention.
- Moving the descriptor into Yaml. Dropped: validators and navigation in Core use the same member metadata.
