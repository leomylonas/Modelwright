using KitchenSink.Generator.Metamodel;
using KitchenSink.Generator.Shared;
using Modelwright.Generation;

namespace KitchenSink.Generator.Templates;

/// <summary>Renders the React form of an entity: generated structure with protected regions for custom behaviour.</summary>
public partial class FormTemplate(Entity entity)
{
    /// <summary>Line-comment markers for TypeScript regions. JSX regions pass <see cref="ProtectedRegionStyle.Jsx"/> explicitly.</summary>
    private static readonly ProtectedRegionMarkers Markers = new();

    private Entity Entity { get; } = entity;

    /// <summary>The properties the form edits.</summary>
    private IReadOnlyList<Property> Fields { get; } =
        entity.Properties.Where(property => property.IsField()).ToList();

    /// <summary>The enumerations the fields select from, in name order.</summary>
    private IReadOnlyList<string> Enums =>
        Fields
            .Where(property => property.InputKind() == "select")
            .Select(property => property.TsElementType())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>The required fields the default validation checks. The validate region exists only when there are some.</summary>
    private IReadOnlyList<Property> Validated =>
        Fields.Where(property => property.Required && property.MissingCheck() is not null).ToList();

    /// <summary>The initial value of an empty record: every required field set to a neutral value.</summary>
    private string Empty =>
        Fields.Any(property => property.Required)
            ? "{ "
                + string.Join(
                    ", ",
                    Fields
                        .Where(property => property.Required)
                        .Select(property => $"{property.Name}: {property.EmptyValue()}")
                )
                + " }"
            : "{}";
}
