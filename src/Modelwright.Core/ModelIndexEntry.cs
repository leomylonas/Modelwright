namespace Modelwright.Core;

/// <summary>Metadata available when selecting additional index entries for a model element.</summary>
/// <param name="Descriptor">The descriptor for the element's actual CLR type.</param>
/// <param name="EnclosingScope">The scope where the element's primary identifier is indexed.</param>
/// <param name="Scope">The scope opened by the element, or its enclosing scope if it does not open one.</param>
public readonly record struct ModelIndexContext(
    MetamodelDescriptor Descriptor,
    ModelScope EnclosingScope,
    ModelScope Scope
);

/// <summary>An additional symbol for the current element.</summary>
/// <param name="Identifier">The ordinal, case-sensitive identifier, which cannot contain a dot.</param>
/// <param name="Scope">The scope in this workspace in which to index the symbol, or null to use the enclosing scope.</param>
public readonly record struct ModelIndexEntry(string Identifier, ModelScope? Scope = null);
