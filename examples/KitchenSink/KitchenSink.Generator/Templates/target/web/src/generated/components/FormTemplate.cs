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
    private IReadOnlyList<Property> Fields { get; } = entity.Properties.Where(property => property.IsField()).ToList();

    private string RequiredInitializers =>
        string.Join(", ", Fields.Where(property => property.Required).Select(property => $"{property.Name}: {property.EmptyValue()}"));

    private Property[] ValidatedFields => Fields.Where(property => property.Required && property.InputKind() != FormInputKind.Checkbox).ToArray();

    private static string ValidationMessage(Property property) => StringLiteral.TypeScript($"{property.Label()} is required");

    private static string SelectValue(Property property, string type)
    {
        var value = $"event.target.value as {type}";
        return property.Required ? value : $"event.target.value === \"\" ? undefined : ({value})";
    }

    /// <summary>The enumerations the fields select from, in name order.</summary>
    private IEnumerable<string> Enums =>
        Fields
            .Select(property => property.Type.Value)
            .OfType<Enumeration>()
            .Select(type => type.Name)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
}
