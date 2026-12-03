using KitchenSink.Generator.Metamodel;
using Modelwright.Core;

namespace KitchenSink.Generator.Validation;

/// <summary>Checks the entity and member names, stable output keys, and inverse relationships.</summary>
public sealed class EntityValidator : IModelValidator<Entity>
{
    /// <summary>Reports naming violations, generated member collisions, invalid or reused output keys, and non-reciprocal relationships.</summary>
    public void Validate(Entity entity, ValidationContext context)
    {
        if (!NamingConventions.IsAsciiPascalCase(entity.Name))
            context.Error(entity, ValidationDiagnostics.InvalidName, ValidationDiagnostics.EntityName(entity.Name));

        if (entity.Key is { } key)
        {
            if (!NamingConventions.IsAsciiKebabCase(key))
                context.Error(entity, ValidationDiagnostics.InvalidStructure, ValidationDiagnostics.EntityKeyFormat(key));
            else if (context.Workspace.GetRoots<Entity>().Count(other => other.Key == key) > 1)
                context.Error(entity, ValidationDiagnostics.InvalidStructure, ValidationDiagnostics.EntityKeyReused(key));
        }

        foreach (var property in entity.Properties.Where(property => !NamingConventions.IsAsciiCamelCase(property.Name)))
            context.Error(property, ValidationDiagnostics.InvalidName, ValidationDiagnostics.PropertyName(property.Name));
        foreach (var relationship in entity.Relationships.Where(relationship => !NamingConventions.IsAsciiCamelCase(relationship.Name)))
            context.Error(relationship, ValidationDiagnostics.InvalidName, ValidationDiagnostics.RelationshipName(relationship.Name));

        var members = entity
            .Properties.Select(property => (Element: (object)property, property.Name))
            .Concat(entity.Relationships.Select(relationship => (Element: (object)relationship, relationship.Name)));
        foreach (var group in members.GroupBy(member => CaseConversion.ToPascalCase(member.Name), StringComparer.Ordinal))
        {
            // A member named after its type is invalid even if no other member has that name.
            if (group.Count() > 1 || group.Key == entity.Name)
                foreach (var member in group.Skip(group.Key == entity.Name ? 0 : 1))
                    context.Error(member.Element, ValidationDiagnostics.NameCollision, ValidationDiagnostics.MemberCollision(member.Name, group.Key));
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
                ValidationDiagnostics.InverseNotReciprocal,
                ValidationDiagnostics.InverseNotPointingBack(entity.Name, relationship.Name, relationship.Inverse.Identifier)
            );
    }
}

/// <summary>Checks enumeration names and values before generation.</summary>
public sealed class EnumerationValidator : IModelValidator<Enumeration>
{
    /// <summary>Reports naming violations, duplicate values, and empty enumerations.</summary>
    public void Validate(Enumeration enumeration, ValidationContext context)
    {
        if (!NamingConventions.IsAsciiPascalCase(enumeration.Name))
            context.Error(enumeration, ValidationDiagnostics.InvalidName, ValidationDiagnostics.EnumerationName(enumeration.Name));
        // A required enum form field uses the first value as its initial value.
        if (enumeration.Values.Count == 0)
            context.Error(enumeration, ValidationDiagnostics.InvalidStructure, ValidationDiagnostics.EnumerationEmpty(enumeration.Name));

        foreach (var value in enumeration.Values.Where(value => !NamingConventions.IsAsciiPascalCase(value.Name)))
            context.Error(value, ValidationDiagnostics.InvalidName, ValidationDiagnostics.EnumerationValueName(value.Name));
        foreach (var duplicate in enumeration.Values.GroupBy(value => value.Name, StringComparer.Ordinal).SelectMany(group => group.Skip(1)))
            context.Error(duplicate, ValidationDiagnostics.NameCollision, ValidationDiagnostics.EnumerationValueDuplicate(duplicate.Name));
    }
}

/// <summary>Reports an invalid output namespace or service names.</summary>
public sealed class ApplicationValidator : IModelValidator<Application>
{
    /// <summary>Reports namespace segments and service names that do not meet the example's C# naming conventions.</summary>
    public void Validate(Application application, ValidationContext context)
    {
        if (!IsPascalCaseNamespace(application.Namespace))
            context.Error(application, ValidationDiagnostics.InvalidName, ValidationDiagnostics.Namespace(application.Namespace));
        foreach (var service in application.Services.Where(service => !NamingConventions.IsAsciiPascalCase(service.Name)))
            context.Error(service, ValidationDiagnostics.InvalidName, ValidationDiagnostics.ServiceName(service.Name));
    }

    private static bool IsPascalCaseNamespace(ReadOnlySpan<char> value)
    {
        foreach (var segment in value.Split('.'))
            if (!NamingConventions.IsAsciiPascalCase(value[segment]))
                return false;

        return true;
    }
}
