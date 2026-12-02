using System.Collections;
using System.Collections.Concurrent;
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

    internal IEnumerable<(IModelReference Reference, ModelMember Member, int? Index, object? Key)> GetReferences(object element)
    {
        foreach (var member in referenceMembers)
        {
            var value = member.Property.GetValue(element);
            if (value is IModelReference scalar)
                yield return (scalar, member, null, null);
            else if (value is not null && member.ReadMap is { } readMap)
            {
                foreach (var (key, reference) in readMap(value))
                    yield return (reference, member, null, key);
            }
            else if (value is IEnumerable collection)
            {
                var index = 0;
                foreach (var item in collection)
                {
                    if (item is IModelReference reference)
                        yield return (reference, member, index, null);
                    index++;
                }
            }
        }
    }

    private static ModelMember[] Describe(Type type)
    {
        var parameters = type.GetConstructors().SelectMany(constructor => constructor.GetParameters()).ToArray();
        return type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.GetMethod?.IsPublic == true && property.GetIndexParameters().Length == 0
                && (property.SetMethod?.IsPublic == true || parameters.Any(parameter =>
                    parameter.ParameterType == property.PropertyType
                    && StringComparer.OrdinalIgnoreCase.Equals(parameter.Name, property.Name)))
                && !property.IsDefined(typeof(IgnoreDataMemberAttribute))
                && property.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.Always)
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property =>
            {
                var memberType = property.PropertyType;
                var target = GetReferenceTarget(memberType);
                var collection = false;
                Type? keyType = null;
                if (target is null && typeof(IEnumerable).IsAssignableFrom(memberType))
                {
                    foreach (var contract in memberType.GetInterfaces().Prepend(memberType))
                    {
                        if (!contract.IsGenericType)
                            continue;
                        var genericType = contract.GetGenericTypeDefinition();
                        var arguments = contract.GenericTypeArguments;
                        if ((genericType == typeof(IDictionary<,>) || genericType == typeof(IReadOnlyDictionary<,>))
                            && GetReferenceTarget(arguments[1]) is { } valueTarget)
                        {
                            keyType = arguments[0];
                            target = valueTarget;
                            break;
                        }
                        if (genericType == typeof(IEnumerable<>) && GetReferenceTarget(arguments[0]) is { } itemTarget)
                            target = itemTarget;
                    }
                    collection = target is not null;
                }

                var canContain = target is null && !IsNonModel(memberType);
                var declared = property.GetCustomAttribute<ModelContainmentAttribute>(inherit: true)?.IsContainment;
                if (declared == true && !canContain)
                    throw new InvalidOperationException(
                        $"'{property.DeclaringType}.{property.Name}' cannot be containment: references and scalar values are never containment.");
                return new ModelMember(property, canContain && declared != false,
                    property.GetCustomAttribute<ModelIdentifierAttribute>(inherit: true) is not null,
                    target, collection, property.GetCustomAttribute<ReferenceScopeAttribute>(inherit: true)?.Policy, keyType)
                {
                    ReadMap = keyType is null ? null : CreateMapReader(keyType, target!),
                    DeclaredContainment = declared,
                    CanContain = canContain
                };
            })
            .ToArray();
    }

    private static Func<object, IEnumerable<(object? Key, IModelReference Reference)>> CreateMapReader(Type key, Type target) =>
        typeof(MetamodelDescriptor).GetMethod(nameof(ReadReferenceMap), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(key, target)
            .CreateDelegate<Func<object, IEnumerable<(object?, IModelReference)>>>();

    private static IEnumerable<(object? Key, IModelReference Reference)> ReadReferenceMap<TKey, T>(object value) where T : class
    {
        foreach (var (key, reference) in (IEnumerable<KeyValuePair<TKey, ModelReference<T>>>)value)
            if (reference is not null)
                yield return (key, reference);
    }

    /// <summary>The target type of a <see cref="ModelReference{T}"/> type, otherwise null.</summary>
    internal static Type? GetReferenceTarget(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ModelReference<>)
            ? type.GenericTypeArguments[0]
            : null;

    private static bool IsNonModel(Type type) => type.IsValueType || type == typeof(string)
        || type == typeof(Uri) || type == typeof(Version) || typeof(IModelReference).IsAssignableFrom(type);
}

/// <summary>Static modelling metadata for a serialisable property.</summary>
/// <param name="Property">The CLR property.</param>
/// <param name="IsContainment">Whether the property is actual containment by default: it holds model elements and is not declared otherwise.</param>
/// <param name="IsIdentifier">Whether the property declares an identifier.</param>
/// <param name="ReferenceTargetType">The expected reference target type, or null for a non-reference member.</param>
/// <param name="IsReferenceCollection">Whether the property contains a collection of references.</param>
/// <param name="DeclaredReferencePolicy">The declared policy, or null when the workspace default applies.</param>
/// <param name="ReferenceKeyType">The dictionary key type, or null for scalar and sequence references.</param>
public sealed record ModelMember(PropertyInfo Property, bool IsContainment, bool IsIdentifier,
    Type? ReferenceTargetType, bool IsReferenceCollection, ReferencePolicy? DeclaredReferencePolicy, Type? ReferenceKeyType = null)
{
    /// <summary>The <see cref="ModelContainmentAttribute"/> value, or null when containment follows the property's type.</summary>
    public bool? DeclaredContainment { get; init; }

    // Whether the property's type can hold model elements, whatever its declared or overridden containment.
    internal bool CanContain { get; init; }

    internal Func<object, IEnumerable<(object? Key, IModelReference Reference)>>? ReadMap { get; init; }
}