using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>Binds the captured YAML nodes of one document to the deserialised model objects by reference identity.</summary>
internal sealed class YamlSourceBinder(string path, WorkspaceSourceMapBuilder map, ReadOnlyMemory<byte> json)
{
    private delegate bool DictionaryLookup(object dictionary, object key, out object? value);
    private delegate SourceCollectionItems SetBinder(YamlSourceBinder binder, object value, YamlSequenceNode sequence, string memberPath);

    private static readonly ConcurrentDictionary<Type, DictionaryLookup> DictionaryLookups = new();
    private static readonly ConcurrentDictionary<Type, SetBinder?> SetBinders = new();

    /// <summary>Starts source binding at the model root, whose semantic path is <c>$</c>.</summary>
    internal static void Bind(string path, object root, YamlNode tree, WorkspaceSourceMapBuilder map, ReadOnlyMemory<byte> json) =>
        new YamlSourceBinder(path, map, json).BindValue(root, tree, "$");

    private ReadOnlySpan<byte> JsonFrom(int start) => json.Span[start..];

    /// <summary>Records an object's mapping and its serialized properties under their CLR member names.</summary>
    private void BindValue(object? value, YamlNode node, string semanticPath)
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
            var items = BindMember(member.Json.Get?.Invoke(value), entry.Value, memberPath);
            map.AddMember(value, member.Name, new(path, entry.KeyRange, memberPath), new(path, entry.Value.Range, memberPath), items);
        }
    }

    /// <summary>Pairs collection entries with model values and recursively records nested locations and contained objects.</summary>
    private SourceCollectionItems? BindMember(object? value, YamlNode node, string memberPath)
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
                    mapItems[key] = new(new(path, entry.Value.Range, itemPath), BindMember(item, entry.Value, itemPath));
                }
                return new(mapItems);
            case IEnumerable items when value is not string && node is YamlSequenceNode sequence:
                var type = value.GetType();
                return SetBinders.GetOrAdd(type, CreateSetBinder) is { } bindSet
                    ? bindSet(this, value, sequence, memberPath)
                    : BindOrderedSequence(items, sequence, memberPath, EnumeratesInReverse(type));
            default:
                BindValue(value, node, memberPath);
                return null;
        }
    }

    private SourceCollectionItems BindOrderedSequence(IEnumerable items, YamlSequenceNode sequence, string memberPath, bool reversed)
    {
        var entries = new List<SourceItemEntry?>(sequence.Items.Count);
        foreach (var item in items)
        {
            var index = entries.Count;
            if (index == sequence.Items.Count)
                break;
            entries.Add(BindItem(item, sequence, reversed ? sequence.Items.Count - index - 1 : index, memberPath));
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

    private static SourceCollectionItems BindSet<T>(YamlSourceBinder binder, object value, YamlSequenceNode sequence, string memberPath)
        where T : notnull
    {
        var items = (IEnumerable<T>)value;
        // The built-in HashSet retains insertion order when populated without removing items.
        if (value is HashSet<T> hash && value.GetType() == typeof(HashSet<T>) && hash.Count == sequence.Items.Count)
            return binder.BindOrderedSequence(items, sequence, memberPath, reversed: false);

        // References compare by instance, so a re-read candidate never finds its retained twin; match them by identifier instead.
        if (typeof(IModelReference).IsAssignableFrom(typeof(T)))
            return binder.BindReferenceSet(items.Cast<IModelReference?>(), sequence, memberPath);

        // Resolve each YAML item through the contract, then use the set's own comparison to find the retained item.
        var hasRepresentativeLookup = value is HashSet<T> or SortedSet<T> or IImmutableSet<T>;
        var comparer =
            hasRepresentativeLookup && !typeof(T).IsValueType ? (IEqualityComparer<T>)(object)ReferenceEqualityComparer.Instance : EqualityComparer<T>.Default;
        var sourceIndexes = new Dictionary<T, int>(comparer);
        int? nullIndex = null;
        var reader = new Utf8JsonReader(binder.JsonFrom(sequence.JsonStart));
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
            entries.Add(sourceIndex is { } found ? binder.BindItem(item, sequence, found, memberPath) : null);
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

    /// <summary>Pairs each retained reference with a YAML occurrence of its identifier; repeated identifiers take occurrences in order.</summary>
    private SourceCollectionItems BindReferenceSet(IEnumerable<IModelReference?> items, YamlSequenceNode sequence, string memberPath)
    {
        Dictionary<string, Queue<int>> occurrences = new(StringComparer.Ordinal);
        var reader = new Utf8JsonReader(JsonFrom(sequence.JsonStart));
        reader.Read(); // StartArray
        for (var sourceIndex = 0; sourceIndex < sequence.Items.Count; sourceIndex++)
        {
            reader.Read();
            if (reader.TokenType == JsonTokenType.String)
            {
                var identifier = reader.GetString()!;
                if (!occurrences.TryGetValue(identifier, out var indexes))
                    occurrences[identifier] = indexes = new();
                indexes.Enqueue(sourceIndex);
            }
        }

        List<SourceItemEntry?> entries = [];
        foreach (var item in items)
            entries.Add(
                item is not null && occurrences.TryGetValue(item.Identifier, out var indexes) && indexes.TryDequeue(out var found)
                    ? BindItem(item, sequence, found, memberPath)
                    : null
            );
        return new(entries);
    }

    private SourceItemEntry BindItem(object? item, YamlSequenceNode sequence, int sourceIndex, string memberPath)
    {
        var node = sequence.Items[sourceIndex];
        // The map is indexed by model traversal order, but the path describes the YAML occurrence.
        var itemPath = $"{memberPath}[{sourceIndex}]";
        return new(new(path, node.Range, itemPath), BindMember(item, node, itemPath));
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
