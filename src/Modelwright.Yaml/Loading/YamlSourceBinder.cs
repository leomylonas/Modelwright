using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>Binds the captured YAML nodes to the deserialised model objects by reference identity.</summary>
internal static class YamlSourceBinder
{
    private delegate bool DictionaryLookup(object dictionary, object key, out object? value);
    private delegate SourceCollectionItems SetBinder(
        string path,
        object value,
        YamlSequenceNode sequence,
        string memberPath,
        WorkspaceSourceMapBuilder map,
        ReadOnlySpan<byte> json
    );

    private static readonly ConcurrentDictionary<Type, DictionaryLookup> DictionaryLookups = new();
    private static readonly ConcurrentDictionary<Type, SetBinder?> SetBinders = new();

    /// <summary>Starts source binding at the model root, whose semantic path is <c>$</c>.</summary>
    internal static void Bind(string path, object root, YamlNode tree, WorkspaceSourceMapBuilder map, ReadOnlySpan<byte> json) =>
        BindValue(path, root, tree, "$", map, json);

    /// <summary>Records an object's mapping and its serialized properties under their CLR member names.</summary>
    private static void BindValue(string path, object? value, YamlNode node, string semanticPath, WorkspaceSourceMapBuilder map, ReadOnlySpan<byte> json)
    {
        if (value is null || value.GetType().IsValueType || node is not YamlMappingNode mapping)
            return;
        var contract = YamlModelContract.Options.GetTypeInfo(value.GetType());
        if (contract.Kind != JsonTypeInfoKind.Object)
            return;
        map.AddElement(value, new(path, node.Range, semanticPath));
        foreach (var entry in mapping.Entries)
        {
            if (YamlModelContract.GetMember(value.GetType(), entry.Key) is not { } member)
                continue;
            var memberPath = Append(semanticPath, entry.Key);
            var items = BindMember(path, member.Json.Get?.Invoke(value), entry.Value, memberPath, map, json);
            map.AddMember(value, member.Name, new(path, entry.KeyRange, memberPath), new(path, entry.Value.Range, memberPath), items);
        }
    }

    /// <summary>Pairs collection entries with model values and recursively records nested locations and contained objects.</summary>
    private static SourceCollectionItems? BindMember(
        string path,
        object? value,
        YamlNode node,
        string memberPath,
        WorkspaceSourceMapBuilder map,
        ReadOnlySpan<byte> json
    )
    {
        switch (value)
        {
            case IEnumerable
                when node is YamlMappingNode mapping
                    && YamlModelContract.Options.GetTypeInfo(value.GetType()) is { Kind: JsonTypeInfoKind.Dictionary } contract:
                // The raw YAML key may differ from the CLR key used to look up the value.
                var readKey = YamlModelContract.GetDictionaryKeyReader(contract.KeyType!);
                var dictionary = value as IDictionary;
                var lookup = dictionary is null ? DictionaryLookups.GetOrAdd(value.GetType(), static type =>
                    {
                        var info = YamlModelContract.Options.GetTypeInfo(type);
                        var method = info.Type.IsAssignableTo(typeof(IDictionary<,>).MakeGenericType(info.KeyType!, info.ElementType!))
                            ? nameof(TryGetDictionaryValue)
                            : nameof(TryGetReadOnlyDictionaryValue);
                        return typeof(YamlSourceBinder)
                            .GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!
                            .MakeGenericMethod(info.KeyType!, info.ElementType!)
                            .CreateDelegate<DictionaryLookup>();
                    }) : null;
                var mapItems = new Dictionary<object, SourceItemEntry>(mapping.Entries.Count);
                foreach (var entry in mapping.Entries)
                {
                    var key = readKey(entry.Key);
                    object? item;
                    if (dictionary is not null)
                    {
                        if (!dictionary.Contains(key))
                            continue;
                        item = dictionary[key];
                    }
                    else if (!lookup!(value, key, out item))
                        continue;
                    var itemPath = Append(memberPath, entry.Key);
                    mapItems[key] = new(new(path, entry.Value.Range, itemPath), BindMember(path, item, entry.Value, itemPath, map, json));
                }
                return new(mapItems);
            case IEnumerable items when value is not string && node is YamlSequenceNode sequence:
                var type = value.GetType();
                return SetBinders.GetOrAdd(type, CreateSetBinder) is { } bindSet
                    ? bindSet(path, value, sequence, memberPath, map, json)
                    : BindOrderedSequence(path, items, sequence, memberPath, map, json, EnumeratesInReverse(type));
            default:
                BindValue(path, value, node, memberPath, map, json);
                return null;
        }
    }

    private static SourceCollectionItems BindOrderedSequence(
        string path,
        IEnumerable items,
        YamlSequenceNode sequence,
        string memberPath,
        WorkspaceSourceMapBuilder map,
        ReadOnlySpan<byte> json,
        bool reversed
    )
    {
        var entries = new List<SourceItemEntry?>(sequence.Items.Count);
        foreach (var item in items)
        {
            var index = entries.Count;
            if (index == sequence.Items.Count)
                break;
            entries.Add(BindItem(path, item, sequence, reversed ? sequence.Items.Count - index - 1 : index, memberPath, map, json));
        }
        return new(entries);
    }

    private static SetBinder? CreateSetBinder(Type type)
    {
        foreach (var contract in type.GetInterfaces())
        {
            if (!contract.IsGenericType)
                continue;
            var definition = contract.GetGenericTypeDefinition();
            if (definition == typeof(ISet<>) || definition == typeof(IReadOnlySet<>) || definition == typeof(IImmutableSet<>))
                return typeof(YamlSourceBinder)
                    .GetMethod(nameof(BindSet), BindingFlags.Static | BindingFlags.NonPublic)!
                    .MakeGenericMethod(contract.GenericTypeArguments)
                    .CreateDelegate<SetBinder>();
        }
        return null;
    }

    private static SourceCollectionItems BindSet<T>(
        string path,
        object value,
        YamlSequenceNode sequence,
        string memberPath,
        WorkspaceSourceMapBuilder map,
        ReadOnlySpan<byte> json
    )
        where T : notnull
    {
        var items = (IEnumerable<T>)value;
        // The built-in HashSet retains insertion order when populated without removing items.
        if (value is HashSet<T> hash && value.GetType() == typeof(HashSet<T>) && hash.Count == sequence.Items.Count)
            return BindOrderedSequence(path, items, sequence, memberPath, map, json, reversed: false);

        // Resolve each YAML item through the contract, then use the set's own comparison to find the retained item.
        var hasRepresentativeLookup = value is HashSet<T> or SortedSet<T> or IImmutableSet<T>;
        var comparer =
            hasRepresentativeLookup && !typeof(T).IsValueType ? (IEqualityComparer<T>)(object)ReferenceEqualityComparer.Instance : EqualityComparer<T>.Default;
        var sourceIndexes = new Dictionary<T, int>(comparer);
        int? nullIndex = null;
        var reader = new Utf8JsonReader(json[sequence.JsonStart..]);
        reader.Read(); // StartArray
        for (var sourceIndex = 0; sourceIndex < sequence.Items.Count; sourceIndex++)
        {
            reader.Read();
            var candidate = JsonSerializer.Deserialize<T>(ref reader, YamlModelContract.Options);
            if (!TryGetSetItem(value, candidate, out var retained))
                continue;
            if (retained is null)
                nullIndex ??= sourceIndex;
            else
                sourceIndexes.TryAdd(retained, sourceIndex);
        }

        var entries = new List<SourceItemEntry?>(sourceIndexes.Count + (nullIndex.HasValue ? 1 : 0));
        foreach (var item in items)
        {
            int? sourceIndex =
                item is null ? nullIndex
                : sourceIndexes.TryGetValue(item, out var index) ? index
                : null;
            entries.Add(sourceIndex is { } found ? BindItem(path, item, sequence, found, memberPath, map, json) : null);
        }
        return new(entries);
    }

    private static bool TryGetSetItem<T>(object set, T? candidate, out T? retained)
    {
        switch (set)
        {
            case HashSet<T> hash:
                return hash.TryGetValue(candidate!, out retained);
            case SortedSet<T> sorted:
                return sorted.TryGetValue(candidate!, out retained);
            case IImmutableSet<T> immutable:
                return immutable.TryGetValue(candidate!, out retained);
            default:
                retained = candidate;
                return true;
        }
    }

    private static SourceItemEntry BindItem(
        string path,
        object? item,
        YamlSequenceNode sequence,
        int sourceIndex,
        string memberPath,
        WorkspaceSourceMapBuilder map,
        ReadOnlySpan<byte> json
    )
    {
        var node = sequence.Items[sourceIndex];
        // The map is indexed by model traversal order, but the path describes the YAML occurrence.
        var itemPath = $"{memberPath}[{sourceIndex}]";
        return new(new(path, node.Range, itemPath), BindMember(path, item, node, itemPath, map, json));
    }

    private static bool TryGetDictionaryValue<TKey, TValue>(object dictionary, object key, out object? value)
    {
        var found = ((IDictionary<TKey, TValue>)dictionary).TryGetValue((TKey)key, out var item);
        value = item;
        return found;
    }

    private static bool TryGetReadOnlyDictionaryValue<TKey, TValue>(object dictionary, object key, out object? value)
    {
        var found = ((IReadOnlyDictionary<TKey, TValue>)dictionary).TryGetValue((TKey)key, out var item);
        value = item;
        return found;
    }

    // The JSON contract populates stacks in input order, while stacked items are visited last-in-first-out.
    private static bool EnumeratesInReverse(Type type)
    {
        if (type.IsAssignableTo(typeof(Stack)))
            return true;
        for (var current = type; current is not null; current = current.BaseType)
            if (current.IsGenericType)
            {
                var definition = current.GetGenericTypeDefinition();
                if (definition == typeof(Stack<>) || definition == typeof(ConcurrentStack<>) || definition == typeof(ImmutableStack<>))
                    return true;
            }
        return false;
    }

    /// <summary>Appends a key to a semantic path, quoting and escaping keys that cannot use dot notation.</summary>
    private static string Append(string parent, string key) =>
        key.Length > 0 && (char.IsAsciiLetter(key[0]) || key[0] == '_') && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            ? $"{parent}.{key}"
            : $"{parent}['{key.Replace("\\", "\\\\").Replace("'", "\\'")}']";
}
