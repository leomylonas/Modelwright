using KitchenSink.Generator.Metamodel;
using KitchenSink.Generator.Shared;
using Modelwright.Core;

namespace KitchenSink.Generator.Validation;

/// <summary>Checks the entity and member names, stable output keys, and inverse relationships.</summary>
public sealed partial class EntityValidator(CSharpNaming naming) : IModelValidator<Entity>
{
    /// <summary>Matches a stable key with lower-case ASCII letters and digits, optionally separated by hyphens.</summary>
    [System.Text.RegularExpressions.GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$")]
    private static partial System.Text.RegularExpressions.Regex StableKeyPattern();

    private static readonly System.Text.RegularExpressions.Regex StableKey = StableKeyPattern();

    /// <summary>Reports naming violations, generated member collisions, invalid or reused output keys, and non-reciprocal relationships.</summary>
    public void Validate(Entity entity, ValidationContext context)
    {
        if (!naming.IsPascal(entity.Name))
            context.Error(entity, "KSK001", $"Entity name '{entity.Name}' must use ASCII PascalCase.");

        if (entity.Key is { } key)
        {
            if (!StableKey.IsMatch(key))
                context.Error(entity, "KSK003", $"Entity key '{key}' must be lower-case words joined by hyphens.");
            else if (context.Workspace.GetRoots<Entity>().Count(other => other.Key == key) > 1)
                context.Error(
                    entity,
                    "KSK003",
                    $"Entity key '{key}' is used by more than one entity; keys identify web outputs across renames and must be unique."
                );
        }

        foreach (var property in entity.Properties.Where(property => !naming.IsCamel(property.Name)))
            context.Error(property, "KSK001", $"Property name '{property.Name}' must use ASCII camelCase.");
        foreach (var relationship in entity.Relationships.Where(relationship => !naming.IsCamel(relationship.Name)))
            context.Error(relationship, "KSK001", $"Relationship name '{relationship.Name}' must use ASCII camelCase.");

        var members = entity
            .Properties.Select(property => (Element: (object)property, property.Name))
            .Concat(entity.Relationships.Select(relationship => (Element: (object)relationship, relationship.Name)));
        foreach (var group in members.GroupBy(member => CaseConversion.ToPascalCase(member.Name), StringComparer.Ordinal))
        {
            // A member named after its type is invalid even if no other member has that name.
            if (group.Count() > 1 || group.Key == entity.Name)
                foreach (var member in group.Skip(group.Key == entity.Name ? 0 : 1))
                    context.Error(
                        member.Element,
                        "KSK002",
                        $"Member '{member.Name}' generates the C# member name '{group.Key}', which collides with another member or its type."
                    );
        }

        foreach (var relationship in entity.Relationships)
            ValidateInverse(entity, relationship, context);
    }

    /// <summary>MOD006: an inverse relationship must target this entity and name this relationship as its own inverse.</summary>
    private static void ValidateInverse(Entity entity, Relationship relationship, ValidationContext context)
    {
        // Reference resolution reports missing targets separately; check reciprocity only for resolved pairs.
        if (relationship.Inverse is null || !relationship.Inverse.TryGetValue(out var inverse) || !relationship.Target.TryGetValue(out var target))
            return;

        var pointsBack =
            inverse.Target.TryGetValue(out var inverseTarget)
            && ReferenceEquals(inverseTarget, entity)
            && inverse.Inverse is not null
            && inverse.Inverse.TryGetValue(out var backReference)
            && ReferenceEquals(backReference, relationship)
            && ReferenceEquals(context.Workspace.GetParent(inverse), target);
        if (!pointsBack)
            context.Error(
                relationship,
                "MOD006",
                $"Relationship '{entity.Name}.{relationship.Name}' names '{relationship.Inverse.Identifier}' as its inverse, but that relationship does not point back to it."
            );
    }
}

/// <summary>Checks enumeration names and values before generation.</summary>
public sealed class EnumerationValidator(CSharpNaming naming) : IModelValidator<Enumeration>
{
    /// <summary>Reports naming violations, duplicate values, and empty enumerations.</summary>
    public void Validate(Enumeration enumeration, ValidationContext context)
    {
        if (!naming.IsPascal(enumeration.Name))
            context.Error(enumeration, "KSK001", $"Enumeration name '{enumeration.Name}' must use ASCII PascalCase.");
        // A required enum form field uses the first value as its initial value.
        if (enumeration.Values.Count == 0)
            context.Error(enumeration, "KSK003", $"Enumeration '{enumeration.Name}' needs at least one value.");

        foreach (var value in enumeration.Values.Where(value => !naming.IsPascal(value.Name)))
            context.Error(value, "KSK001", $"Enumeration value '{value.Name}' must use ASCII PascalCase.");
        foreach (var duplicate in enumeration.Values.GroupBy(value => value.Name, StringComparer.Ordinal).SelectMany(group => group.Skip(1)))
            context.Error(duplicate, "KSK002", $"Enumeration value '{duplicate.Name}' is declared more than once.");
    }
}

/// <summary>Reports an invalid output namespace or service names.</summary>
public sealed class ApplicationValidator(CSharpNaming naming) : IModelValidator<Application>
{
    /// <summary>Reports namespace segments and service names that do not meet the example's C# naming conventions.</summary>
    public void Validate(Application application, ValidationContext context)
    {
        if (!naming.IsNamespace(application.Namespace))
            context.Error(application, "KSK001", $"Namespace '{application.Namespace}' must use dot-separated ASCII PascalCase names.");
        foreach (var service in application.Services.Where(service => !naming.IsPascal(service.Name)))
            context.Error(service, "KSK001", $"Service name '{service.Name}' must use ASCII PascalCase.");
    }
}
