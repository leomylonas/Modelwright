using System.Collections;
using System.Reflection;
using System.Text.Json.Serialization.Metadata;
using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>Binds the captured YAML nodes to the deserialised model objects by reference identity.</summary>
internal static class YamlSourceBinder
{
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
            var property = contract.Properties.FirstOrDefault(candidate => candidate.Name == entry.Key);
            if (property?.AttributeProvider is not PropertyInfo clr)
                continue;
            var memberPath = Append(semanticPath, entry.Key);
            var items = BindMember(path, property.Get?.Invoke(value), entry.Value, memberPath, map);
            map.AddMember(value, clr.Name, new(path, entry.KeyRange, memberPath), new(path, entry.Value.Range, memberPath), items);
        }
    }

    /// <summary>Pairs collection entries with model values and recursively records nested locations and contained objects.</summary>
    private static SourceCollectionItems? BindMember(string path, object? value, YamlNode node, string memberPath, WorkspaceSourceMapBuilder map)
    {
        switch (value)
        {
            case IDictionary dictionary when node is YamlMappingNode mapping:
                // The raw YAML key may differ from the CLR key used to look up the value.
                var keyType = YamlModelContract.Options.GetTypeInfo(value.GetType()).KeyType!;
                var readKey = YamlModelContract.GetDictionaryKeyReader(keyType);
                var mapItems = new Dictionary<object, SourceItemEntry>(mapping.Entries.Count);
                foreach (var entry in mapping.Entries)
                {
                    var key = readKey(entry.Key);
                    if (!dictionary.Contains(key))
                        continue;
                    var itemPath = Append(memberPath, entry.Key);
                    mapItems[key] = new(new(path, entry.Value.Range, itemPath), BindMember(path, dictionary[key], entry.Value, itemPath, map));
                }
                return new(mapItems);
            case IEnumerable items when value is not string && node is YamlSequenceNode sequence:
                var sequenceItems = new List<SourceItemEntry>(sequence.Items.Count);
                foreach (var item in items)
                {
                    var index = sequenceItems.Count;
                    if (index == sequence.Items.Count)
                        break;
                    var itemNode = sequence.Items[index];
                    var itemPath = $"{memberPath}[{index}]";
                    sequenceItems.Add(new(new(path, itemNode.Range, itemPath), BindMember(path, item, itemNode, itemPath, map)));
                }
                return new(sequenceItems);
            default:
                BindValue(path, value, node, memberPath, map);
                return null;
        }
    }

    /// <summary>Appends a key to a semantic path, quoting and escaping keys that cannot use dot notation.</summary>
    private static string Append(string parent, string key) =>
        key.Length > 0 && (char.IsAsciiLetter(key[0]) || key[0] == '_') && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            ? $"{parent}.{key}"
            : $"{parent}['{key.Replace("\\", "\\\\").Replace("'", "\\'")}']";
}
