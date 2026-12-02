using System.ComponentModel;
using Modelwright.Core;

namespace KitchenSink.Generator.Metamodel;

/// <summary>A domain entity. It opens a scope, so its members are visible to local and qualified references.</summary>
[ModelScope]
[Description("A domain entity, generated as a partial C# class with a DTO.")]
public sealed class Entity : DataType
{
    /// <inheritdoc />
    [ModelIdentifier]
    [Description("The type name, in PascalCase.")]
    public override required string Name { get; init; }

    /// <inheritdoc />
    [Description("Documentation for the generated type. Multi-line text becomes a multi-line doc comment.")]
    public override string? Description { get; init; }

    /// <summary>An optional stable key that identifies this entity's web outputs across renames.</summary>
    /// <remarks>Becomes the stable output identity of the TypeScript type and React component, so renaming the entity moves them and keeps protected regions.</remarks>
    [Description("A stable key, independent of the name, that keeps the entity's web files and their protected regions through a rename.")]
    public string? Key { get; init; }

    /// <summary>Scalar, enumeration and entity-typed properties.</summary>
    [Description("The entity's properties.")]
    public IReadOnlyList<Property> Properties { get; init; } = [];

    /// <summary>Links to other entities.</summary>
    [Description("Relationships to other entities.")]
    public IReadOnlyList<Relationship> Relationships { get; init; } = [];

    /// <summary>Indexes over this entity's own properties.</summary>
    [Description("Indexes over this entity's properties.")]
    public IReadOnlyList<EntityIndex> Indexes { get; init; } = [];
}

/// <summary>A property of an entity, typed by a reference to any <see cref="DataType"/>.</summary>
public sealed class Property
{
    /// <summary>The camelCase property name, unique within the entity.</summary>
    [ModelIdentifier]
    [Description("The camelCase property name.")]
    public required string Name { get; init; }

    /// <summary>The built-in type, enumeration or entity of the property (resolved globally).</summary>
    [Description("The name of a built-in type, enumeration or entity.")]
    public required ModelReference<DataType> Type { get; init; }

    /// <summary>Whether a value must be supplied.</summary>
    [DefaultValue(false)]
    public bool Required { get; init; }

    /// <summary>Whether the property holds a list of values.</summary>
    [DefaultValue(false)]
    public bool Collection { get; init; }

    /// <summary>Documentation emitted as an XML doc comment.</summary>
    public string? Description { get; init; }
}

/// <summary>A link from one entity to another, optionally paired with an inverse relationship.</summary>
public sealed class Relationship
{
    /// <summary>The camelCase relationship name, unique within the entity.</summary>
    [ModelIdentifier]
    [Description("The camelCase relationship name.")]
    public required string Name { get; init; }

    /// <summary>The entity this relationship points at (resolved globally, across files).</summary>
    [ReferenceScope(ReferencePolicy.Global)]
    public required ModelReference<Entity> Target { get; init; }

    /// <summary>Whether the relationship holds many targets.</summary>
    [DefaultValue(false)]
    public bool Many { get; init; }

    /// <summary>The relationship on the target that points back, written as <c>Entity.relationship</c>.</summary>
    [ReferenceScope(ReferencePolicy.Qualified)]
    [Description("The inverse relationship as Entity.relationship.")]
    public ModelReference<Relationship>? Inverse { get; init; }
}

/// <summary>An index over properties of the entity that contains it.</summary>
public sealed class EntityIndex
{
    /// <summary>The index name, unique within the entity.</summary>
    [ModelIdentifier]
    public required string Name { get; init; }

    /// <summary>The indexed properties, resolved only within the owning entity.</summary>
    [ReferenceScope(ReferencePolicy.Local)]
    [Description("Names of properties of this entity.")]
    public required IReadOnlyList<ModelReference<Property>> Properties { get; init; }

    /// <summary>Whether values must be unique.</summary>
    [DefaultValue(false)]
    public bool Unique { get; init; }
}
