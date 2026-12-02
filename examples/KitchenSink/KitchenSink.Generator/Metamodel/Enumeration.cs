using System.ComponentModel;
using Modelwright.Core;

namespace KitchenSink.Generator.Metamodel;

/// <summary>A modelled enumeration. It satisfies property type references exactly like a built-in type.</summary>
[Description("A modelled enumeration, generated as a C# enum and usable as a property type.")]
public sealed class Enumeration : DataType
{
    /// <inheritdoc />
    [ModelIdentifier]
    [Description("The type name, in PascalCase.")]
    public override required string Name { get; init; }

    /// <inheritdoc />
    [Description("Documentation for the generated type. Multi-line text becomes a multi-line doc comment.")]
    public override string? Description { get; init; }

    /// <summary>The members in declaration order.</summary>
    [Description("The enumeration members, in declaration order.")]
    public IReadOnlyList<EnumerationValue> Values { get; init; } = [];
}

/// <summary>One enumeration member.</summary>
public sealed class EnumerationValue
{
    /// <summary>The PascalCase member name.</summary>
    [Description("The PascalCase member name.")]
    public required string Name { get; init; }

    /// <summary>Documentation emitted as an XML doc comment.</summary>
    public string? Description { get; init; }
}
