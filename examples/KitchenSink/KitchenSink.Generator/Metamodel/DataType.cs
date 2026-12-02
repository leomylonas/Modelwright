using System.ComponentModel;
using Modelwright.Core;

namespace KitchenSink.Generator.Metamodel;

/// <summary>Anything a property can be typed as: a built-in type, a modelled enumeration or an entity.</summary>
public abstract class DataType
{
    /// <summary>The identifier properties use to refer to this type.</summary>
    [ModelIdentifier]
    [Description("The type name, in PascalCase.")]
    public required string Name { get; init; }

    /// <summary>Documentation emitted as an XML doc comment; may span several lines.</summary>
    [Description(
        "Documentation for the generated type. Multi-line text becomes a multi-line doc comment."
    )]
    public string? Description { get; init; }
}

/// <summary>A built-in type supplied programmatically, so it has no YAML document or schema.</summary>
public sealed class PrimitiveType : DataType
{
    /// <summary>The C# type name emitted for this type.</summary>
    public required string CSharpType { get; init; }

    /// <summary>Whether the C# type is a value type and so needs a nullable annotation when optional.</summary>
    public bool IsValueType { get; init; }

    /// <summary>The TypeScript type name emitted for this type.</summary>
    public required string TypeScriptType { get; init; }
}
