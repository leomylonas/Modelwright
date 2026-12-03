using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;

namespace Modelwright.Core;

/// <summary>The structural role of a value in a model.</summary>
internal enum ShapeKind
{
    /// <summary>A value type, string or other leaf that is never traversed as a contained model; a struct's members are still read through its serialization contract.</summary>
    Scalar,

    /// <summary>A model element, or any other object that can hold model elements.</summary>
    Model,

    /// <summary>A <see cref="ModelReference{T}"/>.</summary>
    Reference,

    /// <summary>An ordered collection of items.</summary>
    Sequence,

    /// <summary>A dictionary whose values are the items.</summary>
    Map,
}

/// <summary>Whether a value may be null, as declared by CLR nullable annotations.</summary>
internal enum ShapeNullability
{
    /// <summary>No annotation is available.</summary>
    Unknown,

    /// <summary>The value must not be null.</summary>
    NotNull,

    /// <summary>The value may be null.</summary>
    Nullable,
}

/// <summary>
/// The structure of a statically declared member or collection item type, derived from its CLR type and nullable annotations once and cached.
/// Every consumer that needs to know whether a declared type is a dictionary, sequence, reference or nullable item reads it here.
/// Enumerating the actual values of a model at runtime (<see cref="MetamodelDescriptor.GetChildren"/>, the YAML source binder's <c>IDictionary</c> case)
/// is separate, because the runtime type of a value can differ from the declared one.
/// </summary>
internal sealed class MemberShape
{
    private static readonly ConcurrentDictionary<Type, MemberShape> TypeShapes = new();

    private MemberShape(Type type, ShapeKind kind, ShapeNullability nullability)
    {
        Type = type;
        Kind = kind;
        Nullability = nullability;
    }

    /// <summary>The CLR type described.</summary>
    internal Type Type { get; }

    internal ShapeKind Kind { get; }

    internal ShapeNullability Nullability { get; }

    /// <summary>The item shape of a sequence or map; null otherwise.</summary>
    internal MemberShape? Item { get; private init; }

    /// <summary>The key type of a map; null otherwise.</summary>
    internal Type? KeyType { get; private init; }

    /// <summary>For a reference, its target type; for a collection, the target of the references it eventually reaches; otherwise null.</summary>
    internal Type? ReferenceTarget { get; private init; }

    /// <summary>Whether this is a reference or a collection whose values eventually reach a reference.</summary>
    internal bool ReachesReference => ReferenceTarget is not null;

    /// <summary>Whether this is a sequence or a map.</summary>
    internal bool IsCollection => Kind is ShapeKind.Sequence or ShapeKind.Map;

    /// <summary>Reads the items of a collection that reaches a reference, with their positions; null for other shapes.</summary>
    internal Func<object, IEnumerable<(ReferenceItem Item, object? Value)>>? ReadItems { get; private init; }

    /// <summary>Whether the type can hold model elements, whatever its declared or overridden containment.</summary>
    internal bool CanContain => !ReachesReference && !IsNonModel(Type);

    /// <summary>Describes a type without nullable annotations.</summary>
    internal static MemberShape Of(Type type) => TypeShapes.GetOrAdd(type, static type => Create(type, null, []));

    /// <summary>Describes a property's declared type with its nullable annotations.</summary>
    internal static MemberShape Of(PropertyInfo property, NullabilityInfoContext nullability) =>
        Create(property.PropertyType, nullability.Create(property), []);

    /// <summary>Gets the nullability of an array item, a sequence item or a dictionary value.</summary>
    private static NullabilityInfo? GetItemNullability(NullabilityInfo? nullability) =>
        nullability?.ElementType ?? (nullability?.GenericTypeArguments.Length > 0 ? nullability.GenericTypeArguments[^1] : null);

    private static MemberShape Create(Type type, NullabilityInfo? info, HashSet<Type> ancestors)
    {
        var nullability =
            info is null ? ShapeNullability.Unknown
            : info.WriteState == NullabilityState.NotNull ? ShapeNullability.NotNull
            : ShapeNullability.Nullable;
        if (GetReferenceTarget(type) is { } target)
            return new(type, ShapeKind.Reference, nullability) { ReferenceTarget = target };
        var leaf = new MemberShape(type, IsNonModel(type) ? ShapeKind.Scalar : ShapeKind.Model, nullability);
        // A collection interface can name its own type as the element type; stop on cycles in the active chain.
        if (type == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(type) || !ancestors.Add(type))
            return leaf;
        try
        {
            var contracts = type.GetInterfaces().Prepend(type).Where(static contract => contract.IsGenericType).ToArray();
            var itemInfo = GetItemNullability(info);
            // Dictionary values are collection items; the enumerable key/value pairs are not.
            var map = Pick(contracts, itemInfo, ancestors, static definition =>
                definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>)
            );
            if (map is { } dictionary)
                return Collection(type, ShapeKind.Map, nullability, dictionary.Item, dictionary.Arguments[0], dictionary.Arguments, nameof(ReadMap));
            var sequence = Pick(contracts, itemInfo, ancestors, static definition => definition == typeof(IEnumerable<>));
            return sequence is { } items ? Collection(type, ShapeKind.Sequence, nullability, items.Item, null, items.Arguments, nameof(ReadSequence)) : leaf;
        }
        finally
        {
            ancestors.Remove(type);
        }
    }

    /// <summary>Chooses the first matching collection contract whose items reach a reference, otherwise the first match.</summary>
    private static (MemberShape Item, Type[] Arguments)? Pick(Type[] contracts, NullabilityInfo? itemInfo, HashSet<Type> ancestors, Func<Type, bool> accepts)
    {
        (MemberShape Item, Type[] Arguments)? first = null;
        foreach (var contract in contracts)
        {
            if (!accepts(contract.GetGenericTypeDefinition()))
                continue;
            var arguments = contract.GenericTypeArguments;
            var item = Create(arguments[^1], itemInfo, ancestors);
            if (item.ReachesReference)
                return (item, arguments);
            first ??= (item, arguments);
        }
        return first;
    }

    private static MemberShape Collection(
        Type type,
        ShapeKind kind,
        ShapeNullability nullability,
        MemberShape item,
        Type? keyType,
        Type[] arguments,
        string reader
    ) =>
        new(type, kind, nullability)
        {
            Item = item,
            KeyType = keyType,
            ReferenceTarget = item.ReferenceTarget,
            ReadItems = item.ReachesReference ? CreateItemReader(reader, arguments) : null,
        };

    /// <summary>Closes a generic item reader once per collection shape for reuse across model instances.</summary>
    private static Func<object, IEnumerable<(ReferenceItem Item, object? Value)>> CreateItemReader(string method, Type[] arguments) =>
        typeof(MemberShape)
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

    /// <summary>The target type of a <see cref="ModelReference{T}"/> type, otherwise null.</summary>
    internal static Type? GetReferenceTarget(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ModelReference<>) ? type.GenericTypeArguments[0] : null;

    /// <summary>Recognises value types, strings and reference wrappers that must never be traversed as contained models.</summary>
    internal static bool IsNonModel(Type type) =>
        type.IsValueType || type == typeof(string) || type == typeof(Uri) || type == typeof(Version) || typeof(IModelReference).IsAssignableFrom(type);
}
