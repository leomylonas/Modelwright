using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json.Serialization.Metadata;
using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>Binds the captured YAML nodes to the deserialised model objects by reference identity.</summary>
internal static class YamlSourceBinder
{
    private delegate bool DictionaryLookup(object dictionary, object key, out object? value);

    private static readonly ConcurrentDictionary<Type, DictionaryLookup> DictionaryLookups = new();

    /// <summary>Starts source binding at the model root, whose semantic path is <c>$</c>.</summary>
    internal static void Bind(string path, object root, YamlNode tree, WorkspaceSourceMapBuilder map) => BindValue(path, root, tree, "$", map);

    /// <summary>Records an object's mapping and its serialized properties under their CLR member names.</summary>
    private static void BindValue(string path, object? value, YamlNode node, string semanticPath, WorkspaceSourceMapBuilder map)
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
            var items = BindMember(path, member.Json.Get?.Invoke(value), entry.Value, memberPath, map);
            map.AddMember(value, member.Name, new(path, entry.KeyRange, memberPath), new(path, entry.Value.Range, memberPath), items);
        }
    }

    /// <summary>Pairs collection entries with model values and recursively records nested locations and contained objects.</summary>
    private static SourceCollectionItems? BindMember(string path, object? value, YamlNode node, string memberPath, WorkspaceSourceMapBuilder map)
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
                    mapItems[key] = new(new(path, entry.Value.Range, itemPath), BindMember(path, item, entry.Value, itemPath, map));
                }
                return new(mapItems);
            case IEnumerable items when value is not string && node is YamlSequenceNode sequence:
                var sequenceItems = new List<SourceItemEntry>(sequence.Items.Count);
                var reversed = EnumeratesInReverse(value.GetType());
                foreach (var item in items)
                {
                    var index = sequenceItems.Count;
                    if (index == sequence.Items.Count)
                        break;
                    // The map is indexed by model traversal order, but the path describes the YAML occurrence.
                    var sourceIndex = reversed ? sequence.Items.Count - index - 1 : index;
                    var itemNode = sequence.Items[sourceIndex];
                    var itemPath = $"{memberPath}[{sourceIndex}]";
                    sequenceItems.Add(new(new(path, itemNode.Range, itemPath), BindMember(path, item, itemNode, itemPath, map)));
                }
                return new(sequenceItems);
            default:
                BindValue(path, value, node, memberPath, map);
                return null;
        }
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
