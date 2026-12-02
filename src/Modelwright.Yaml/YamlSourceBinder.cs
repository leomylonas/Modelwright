using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>Binds the captured YAML nodes to the deserialised model objects by reference identity.</summary>
internal static class YamlSourceBinder
{
    internal static void Bind(string path, object root, YamlNode tree, WorkspaceSourceMapBuilder map) =>
        BindValue(path, root, tree, "$", map);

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
            map.AddMember(value, clr.Name, new(path, entry.KeyRange, memberPath), new(path, entry.Value.Range, memberPath));
            BindMember(path, value, clr.Name, property.Get?.Invoke(value), entry.Value, memberPath, map);
        }
    }

    private static void BindMember(string path, object owner, string member, object? value, YamlNode node, string memberPath,
        WorkspaceSourceMapBuilder map)
    {
        switch (value)
        {
            case IDictionary dictionary when node is YamlMappingNode mapping:
                var keys = dictionary.Keys.Cast<object>().ToDictionary(KeyText, key => key, StringComparer.Ordinal);
                foreach (var entry in mapping.Entries)
                {
                    if (!keys.TryGetValue(entry.Key, out var key))
                        continue;
                    var itemPath = Append(memberPath, entry.Key);
                    map.AddMapItem(owner, member, key, new(path, entry.Value.Range, itemPath));
                    BindValue(path, dictionary[key], entry.Value, itemPath, map);
                }
                break;
            case IEnumerable items when value is not string && node is YamlSequenceNode sequence:
                var index = 0;
                foreach (var item in items)
                {
                    if (index == sequence.Items.Count)
                        break;
                    var itemNode = sequence.Items[index];
                    var itemPath = $"{memberPath}[{index++}]";
                    map.AddSequenceItem(owner, member, new(path, itemNode.Range, itemPath));
                    BindValue(path, item, itemNode, itemPath, map);
                }
                break;
            default:
                BindValue(path, value, node, memberPath, map);
                break;
        }
    }

    private static string KeyText(object key)
    {
        if (key is string text)
            return text;
        var json = JsonSerializer.Serialize(key, key.GetType(), YamlModelContract.Options);
        return json.StartsWith('"') ? JsonSerializer.Deserialize<string>(json)! : Convert.ToString(json, CultureInfo.InvariantCulture)!;
    }

    private static string Append(string parent, string key) =>
        key.Length > 0 && (char.IsAsciiLetter(key[0]) || key[0] == '_') && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            ? $"{parent}.{key}"
            : $"{parent}['{key.Replace("\\", "\\\\").Replace("'", "\\'")}']";
}
