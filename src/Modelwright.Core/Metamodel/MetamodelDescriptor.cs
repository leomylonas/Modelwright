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
        OpensScope = type.IsDefined(typeof(ModelScopeAttribute), inherit: true);
        var members = Describe(type);
        Members = Array.AsReadOnly(members);
        containedMembers = members.Where(member => member.IsContainment).ToArray();
        containableMembers = members.Where(member => member.CanContain).ToArray();
        referenceMembers = members.Where(member => member.ReferenceTargetType is not null).ToArray();
        IdentifierMembers = members.Where(member => member.IsIdentifier).ToArray();
    }

    /// <summary>The serialisable properties, ordered by ordinal CLR name.</summary>
    public IReadOnlyList<ModelMember> Members { get; }

    /// <summary>Whether the type declares a scope boundary, before workspace overrides.</summary>
    public bool OpensScope { get; }

    /// <summary>Describes a type without constructing a model or workspace.</summary>
    public static MetamodelDescriptor For(Type type) => Descriptors.GetOrAdd(type, static type => new(type));

    internal ModelMember[] IdentifierMembers { get; }

    /// <summary>Enumerates immediate contained model instances using workspace overrides when present.</summary>
    internal IEnumerable<object> GetChildren(object element, ReferenceConfiguration configuration)
    {
        var type = element.GetType();
        foreach (var member in configuration.HasContainmentOverrides ? containableMembers : containedMembers)
        {
            if (configuration.HasContainmentOverrides && !configuration.IsContainment(type, member))
                continue;

            var value = member.Property.GetValue(element);
            if (value is null || IsNonModel(value.GetType()))
                continue;

            if (value is IEnumerable collection)
            {
                var items = value is IDictionary map ? map.Values : collection;
                foreach (var item in items)
                    if (item is not null && !IsNonModel(item.GetType()))
                        yield return item;
            }
            else
            {
                yield return value;
            }
        }
    }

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
            else if (value is not null && member.ReferenceCollection is { } collection)
            {
                // Only nested collections need a path buffer; flat collections already have a complete item position.
                List<ReferenceItem>? path = collection.Item!.Item is null ? null : [];
                foreach (var (reference, item, nestedItemPath) in GetCollectionReferences(value, collection, path))
                    yield return (reference, member, item, nestedItemPath);
            }
        }
    }

    /// <summary>Walks a cached collection shape, preserving all positions for references nested more than one level deep.</summary>
    private static IEnumerable<(IModelReference Reference, ReferenceItem Item, ImmutableArray<ReferenceItem> NestedItemPath)> GetCollectionReferences(
        object value,
        ReferenceShape collection,
        List<ReferenceItem>? path
    )
    {
        var itemShape = collection.Item!;
        foreach (var (item, itemValue) in collection.ReadItems!(value))
        {
            if (itemValue is null)
                continue;

            path?.Add(item);
            if (itemShape.Item is not null)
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
                var memberType = property.PropertyType;
                var shape = DescribeReference(memberType);
                var collection = shape?.Item is not null;
                var canContain = shape is null && !IsNonModel(memberType);
                var declared = property.GetCustomAttribute<ModelContainmentAttribute>(inherit: true)?.IsContainment;
                if (declared == true && !canContain)
                    throw new InvalidOperationException(
                        $"'{property.DeclaringType}.{property.Name}' cannot be containment: references and scalar values are never containment."
                    );
                return new ModelMember(
                    property,
                    canContain && declared != false,
                    property.GetCustomAttribute<ModelIdentifierAttribute>(inherit: true) is not null,
                    shape?.Target,
                    collection,
                    property.GetCustomAttribute<ReferenceScopeAttribute>(inherit: true)?.Policy,
                    shape?.KeyType
                )
                {
                    ReferenceCollection = collection ? shape : null,
                    DeclaredContainment = declared,
                    CanContain = canContain,
                };
            })
            .ToArray();
    }

    /// <summary>Describes a reference or a collection whose values eventually reach a reference.</summary>
    private static ReferenceShape? DescribeReference(Type type, HashSet<Type>? ancestors = null)
    {
        if (GetReferenceTarget(type) is { } target)
            return new(target);
        if (type == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(type))
            return null;

        // A collection interface can name its own type as the element type; stop on cycles in the active chain.
        ancestors ??= [];
        if (!ancestors.Add(type))
            return null;
        try
        {
            var contracts = type.GetInterfaces().Prepend(type);
            // Dictionary values are collection items; the enumerable key/value pairs are not.
            foreach (var contract in contracts)
            {
                if (!contract.IsGenericType)
                    continue;
                var genericType = contract.GetGenericTypeDefinition();
                if (genericType != typeof(IDictionary<,>) && genericType != typeof(IReadOnlyDictionary<,>))
                    continue;
                var arguments = contract.GenericTypeArguments;
                if (DescribeReference(arguments[1], ancestors) is { } item)
                    return new(item.Target, item, CreateItemReader(nameof(ReadMap), arguments), arguments[0]);
            }

            foreach (var contract in contracts)
                if (
                    contract.IsGenericType
                    && contract.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                    && DescribeReference(contract.GenericTypeArguments[0], ancestors) is { } item
                )
                    return new(item.Target, item, CreateItemReader(nameof(ReadSequence), contract.GenericTypeArguments));
            return null;
        }
        finally
        {
            ancestors.Remove(type);
        }
    }

    /// <summary>Closes a generic item reader once per collection shape for reuse across model instances.</summary>
    private static Func<object, IEnumerable<(ReferenceItem Item, object? Value)>> CreateItemReader(string method, Type[] arguments) =>
        typeof(MetamodelDescriptor)
            .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(arguments)
            .CreateDelegate<Func<object, IEnumerable<(ReferenceItem, object?)>>>();

    /// <summary>Uses dictionary keys as reference positions and returns values as potential references.</summary>
    private static IEnumerable<(ReferenceItem, object?)> ReadMap<TKey, TValue>(object value)
    {
        foreach (var (key, item) in (IEnumerable<KeyValuePair<TKey, TValue>>)value)
            yield return (new(null, key), item);
    }

    /// <summary>Uses enumeration order to assign zero-based positions to sequence items.</summary>
    private static IEnumerable<(ReferenceItem, object?)> ReadSequence<T>(object value)
    {
        var index = 0;
        foreach (var item in (IEnumerable<T>)value)
            yield return (new(index++, null), item);
    }

    internal sealed record ReferenceShape(
        Type Target,
        ReferenceShape? Item = null,
        Func<object, IEnumerable<(ReferenceItem Item, object? Value)>>? ReadItems = null,
        Type? KeyType = null
    );

    /// <summary>The target type of a <see cref="ModelReference{T}"/> type, otherwise null.</summary>
    internal static Type? GetReferenceTarget(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ModelReference<>) ? type.GenericTypeArguments[0] : null;

    /// <summary>Recognises scalars and reference wrappers that must never be traversed as contained models.</summary>
    private static bool IsNonModel(Type type) =>
        type.IsValueType || type == typeof(string) || type == typeof(Uri) || type == typeof(Version) || typeof(IModelReference).IsAssignableFrom(type);
}

/// <summary>Static modelling metadata for a serialisable property.</summary>
/// <param name="Property">The CLR property.</param>
/// <param name="IsContainment">Whether the property is actual containment by default: it holds model elements and is not declared otherwise.</param>
/// <param name="IsIdentifier">Whether the property declares an identifier.</param>
/// <param name="ReferenceTargetType">The expected reference target type, or null for a non-reference member.</param>
/// <param name="IsReferenceCollection">Whether the property contains a collection of references.</param>
/// <param name="DeclaredReferencePolicy">The declared policy, or null when the workspace default applies.</param>
/// <param name="ReferenceKeyType">The outer dictionary's key type, or null for scalar and sequence references.</param>
public sealed record ModelMember(
    PropertyInfo Property,
    bool IsContainment,
    bool IsIdentifier,
    Type? ReferenceTargetType,
    bool IsReferenceCollection,
    ReferencePolicy? DeclaredReferencePolicy,
    Type? ReferenceKeyType = null
)
{
    /// <summary>The <see cref="ModelContainmentAttribute"/> value, or null when containment follows the property's type.</summary>
    public bool? DeclaredContainment { get; init; }

    // Whether the property's type can hold model elements, whatever its declared or overridden containment.
    internal bool CanContain { get; init; }

    internal MetamodelDescriptor.ReferenceShape? ReferenceCollection { get; init; }
}
