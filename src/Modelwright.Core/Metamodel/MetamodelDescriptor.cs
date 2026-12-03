using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json.Serialization;

namespace Modelwright.Core;

/// <summary>Cached, instance-independent metadata for a CLR model type.</summary>
public sealed class MetamodelDescriptor
{
    private static readonly ConcurrentDictionary<Type, MetamodelDescriptor> Descriptors = new();
    private readonly ModelMember[] containedMembers;
    private readonly ModelMember[] containableMembers;
    private readonly ModelMember[] referenceMembers;

    /// <summary>Reflects the model type once and groups its members for containment, indexing and reference traversal.</summary>
    private MetamodelDescriptor(Type type)
    {
        Type = type;
        OpensScope = type.IsDefined(typeof(ModelScopeAttribute), inherit: true);
        var members = Describe(type);
        Members = Array.AsReadOnly(members);
        containedMembers = members.Where(member => member.IsContainment).ToArray();
        containableMembers = members.Where(member => member.CanContain).ToArray();
        referenceMembers = members.Where(member => member.ReferenceTargetType is not null).ToArray();
        IdentifierMembers = members.Where(member => member.IsIdentifier).ToArray();
    }

    /// <summary>The described CLR type, for error messages.</summary>
    private Type Type { get; }

    /// <summary>The serialisable properties, ordered by ordinal CLR name.</summary>
    public IReadOnlyList<ModelMember> Members { get; }

    /// <summary>Whether the type declares a scope boundary, before workspace overrides.</summary>
    public bool OpensScope { get; }

    /// <summary>Describes a type without constructing a model or workspace.</summary>
    public static MetamodelDescriptor For(Type type) => Descriptors.GetOrAdd(type, static type => new(type));

    internal ModelMember[] IdentifierMembers { get; }

    /// <summary>Finds the member that describes a CLR property, ignoring the type through which the property was reflected.</summary>
    internal ModelMember? FindMember(PropertyInfo property) =>
        Members.FirstOrDefault(member => member.Property.DeclaringType == property.DeclaringType && member.Property.HasSameMetadataDefinitionAs(property));

    /// <summary>Finds a member by CLR name that fills a role in workspace overrides, rejecting names that do not qualify.</summary>
    /// <exception cref="ArgumentException">No member of that name has the role.</exception>
    internal ModelMember RequireMember(string memberName, MemberRole role)
    {
        var member = Members.SingleOrDefault(member =>
            StringComparer.Ordinal.Equals(member.Property.Name, memberName)
            && (role == MemberRole.Reference ? member.ReferenceTargetType is not null : member.CanContain)
        );
        return member
            ?? throw new ArgumentException(
                role == MemberRole.Reference
                    ? $"'{Type}' has no reference property named '{memberName}'."
                    : $"'{Type}' has no property named '{memberName}' that can hold model elements.",
                nameof(memberName)
            );
    }

    /// <summary>Enumerates immediate contained model instances using workspace overrides when present.</summary>
    internal IEnumerable<object> GetChildren(object element, ReferenceConfiguration configuration, Action<object, string> onCollectionCycle)
    {
        var type = element.GetType();
        foreach (var member in configuration.HasContainmentOverrides ? containableMembers : containedMembers)
        {
            if (configuration.HasContainmentOverrides && !configuration.IsContainment(type, member))
                continue;

            var value = member.Property.GetValue(element);
            if (value is null || MemberShape.IsNonModel(value.GetType()))
                continue;

            if (value is not IEnumerable collection)
            {
                yield return value;
                continue;
            }

            // Collections are transparent to containment. Only allocate traversal state when they actually nest.
            Stack<(IEnumerable Collection, IEnumerator Items)>? stack = null;
            HashSet<object>? active = null;
            var outer = GetItems(collection).GetEnumerator();
            var items = outer;
            try
            {
                while (true)
                {
                    if (!items.MoveNext())
                    {
                        if (stack is null || !stack.TryPop(out var finished))
                            break;

                        active!.Remove(finished.Collection);
                        (finished.Items as IDisposable)?.Dispose();
                        items = stack.TryPeek(out var parent) ? parent.Items : outer;
                        continue;
                    }

                    var item = items.Current;
                    if (item is null || MemberShape.IsNonModel(item.GetType()))
                        continue;

                    if (item is not IEnumerable nested)
                    {
                        yield return item;
                        continue;
                    }

                    active ??= new(ReferenceEqualityComparer.Instance) { collection };
                    if (!active.Add(nested))
                    {
                        onCollectionCycle(element, member.Property.Name);
                        continue;
                    }

                    items = GetItems(nested).GetEnumerator();
                    (stack ??= new()).Push((nested, items));
                }
            }
            finally
            {
                while (stack is not null && stack.TryPop(out var frame))
                    (frame.Items as IDisposable)?.Dispose();
                (outer as IDisposable)?.Dispose();
            }
        }
    }

    private static IEnumerable GetItems(IEnumerable collection) => collection is IDictionary map ? map.Values : collection;

    /// <summary>Enumerates scalar and collection reference occurrences with their owning member and collection position.</summary>
    internal IEnumerable<(IModelReference Reference, ModelMember Member, ReferenceItem Item, ImmutableArray<ReferenceItem> NestedItemPath)> GetReferences(
        object element
    )
    {
        foreach (var member in referenceMembers)
        {
            var value = member.Property.GetValue(element);
            if (value is IModelReference scalar)
                yield return (scalar, member, default, []);
            else if (value is not null && member.Shape is { IsCollection: true, ReachesReference: true } collection)
            {
                // Only nested collections need a path buffer; flat collections already have a complete item position.
                List<ReferenceItem>? path = collection.Item!.IsCollection ? [] : null;
                foreach (var (reference, item, nestedItemPath) in GetCollectionReferences(value, collection, path))
                    yield return (reference, member, item, nestedItemPath);
            }
        }
    }

    /// <summary>Walks a cached collection shape, preserving all positions for references nested more than one level deep.</summary>
    private static IEnumerable<(IModelReference Reference, ReferenceItem Item, ImmutableArray<ReferenceItem> NestedItemPath)> GetCollectionReferences(
        object value,
        MemberShape collection,
        List<ReferenceItem>? path
    )
    {
        var itemShape = collection.Item!;
        foreach (var (item, itemValue) in collection.ReadItems!(value))
        {
            if (itemValue is null)
                continue;

            path?.Add(item);
            if (itemShape.IsCollection)
            {
                foreach (var occurrence in GetCollectionReferences(itemValue, itemShape, path))
                    yield return occurrence;
            }
            else if (itemValue is IModelReference reference)
                yield return path is null ? (reference, item, []) : (reference, path[0], path.ToImmutableArray());
            path?.RemoveAt(path.Count - 1);
        }
    }

    /// <summary>Describes readable serialisable properties and their declared modelling rules without inspecting any instances.</summary>
    private static ModelMember[] Describe(Type type)
    {
        // A read-only property can still belong to the serialisation contract if a constructor supplies its value.
        var nullability = new NullabilityInfoContext();
        var parameters = type.GetConstructors().SelectMany(constructor => constructor.GetParameters()).ToArray();
        return type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property =>
                property.GetMethod?.IsPublic == true
                && property.GetIndexParameters().Length == 0
                && (
                    property.SetMethod?.IsPublic == true
                    || parameters.Any(parameter =>
                        parameter.ParameterType == property.PropertyType && StringComparer.OrdinalIgnoreCase.Equals(parameter.Name, property.Name)
                    )
                )
                && !property.IsDefined(typeof(IgnoreDataMemberAttribute))
                && property.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.Always
            )
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property =>
            {
                var shape = MemberShape.Of(property, nullability);
                var declared = property.GetCustomAttribute<ModelContainmentAttribute>(inherit: true)?.IsContainment;
                if (declared == true && !shape.CanContain)
                    throw new InvalidOperationException(
                        $"'{property.DeclaringType}.{property.Name}' cannot be containment: references and scalar values are never containment."
                    );
                return new ModelMember(
                    property,
                    shape.CanContain && declared != false,
                    property.GetCustomAttribute<ModelIdentifierAttribute>(inherit: true) is not null,
                    property.GetCustomAttribute<ReferenceScopeAttribute>(inherit: true)?.Policy,
                    shape
                )
                {
                    DeclaredContainment = declared,
                };
            })
            .ToArray();
    }
}

/// <summary>Static modelling metadata for a serialisable property.</summary>
public sealed record ModelMember
{
    internal ModelMember(PropertyInfo property, bool isContainment, bool isIdentifier, ReferencePolicy? declaredReferencePolicy, MemberShape shape)
    {
        Property = property;
        IsContainment = isContainment;
        IsIdentifier = isIdentifier;
        DeclaredReferencePolicy = declaredReferencePolicy;
        Shape = shape;
    }

    /// <summary>The CLR property.</summary>
    public PropertyInfo Property { get; init; }

    /// <summary>Whether the property is actual containment by default: it holds model elements and is not declared otherwise.</summary>
    public bool IsContainment { get; init; }

    /// <summary>Whether the property declares an identifier.</summary>
    public bool IsIdentifier { get; init; }

    /// <summary>The expected reference target type, or null for a non-reference member.</summary>
    public Type? ReferenceTargetType => Shape.ReferenceTarget;

    /// <summary>Whether the property contains a collection of references.</summary>
    public bool IsReferenceCollection => Shape.IsCollection && Shape.ReachesReference;

    /// <summary>The declared policy, or null when the workspace default applies.</summary>
    public ReferencePolicy? DeclaredReferencePolicy { get; init; }

    /// <summary>The outer dictionary's key type, or null for scalar and sequence references.</summary>
    public Type? ReferenceKeyType => Shape.ReachesReference ? Shape.KeyType : null;

    /// <summary>The <see cref="ModelContainmentAttribute"/> value, or null when containment follows the property's type.</summary>
    public bool? DeclaredContainment { get; init; }

    /// <summary>The member's structure and nullability, computed once from its CLR type.</summary>
    internal MemberShape Shape { get; }

    // Whether the property's type can hold model elements, whatever its declared or overridden containment.
    internal bool CanContain => Shape.CanContain;
}

/// <summary>The part a member plays in a workspace override.</summary>
internal enum MemberRole
{
    /// <summary>The member is, or collects, references.</summary>
    Reference,

    /// <summary>The member can hold model elements.</summary>
    Containable,
}
