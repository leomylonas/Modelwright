using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json.Serialization;

namespace Modelwright.Core;

internal static class ContainmentMembers
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Members = new();

    public static IEnumerable<object> GetChildren(object element)
    {
        foreach (var member in Members.GetOrAdd(element.GetType(), Describe))
        {
            var value = member.GetValue(element);
            if (value is null || IsNonModel(value.GetType()))
                continue;

            if (value is IEnumerable collection)
            {
                var items = value is IDictionary map ? map.Values : collection;
                foreach (var item in items)
                {
                    if (item is not null && !IsNonModel(item.GetType()))
                        yield return item;
                }
            }
            else
            {
                yield return value;
            }
        }
    }

    private static PropertyInfo[] Describe(Type type)
    {
        var parameters = type.GetConstructors().SelectMany(constructor => constructor.GetParameters()).ToArray();
        return type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.GetMethod?.IsPublic == true && property.GetIndexParameters().Length == 0
                && (property.SetMethod?.IsPublic == true || parameters.Any(parameter =>
                    parameter.ParameterType == property.PropertyType
                    && StringComparer.OrdinalIgnoreCase.Equals(parameter.Name, property.Name)))
                && !IsNonModel(property.PropertyType)
                && !property.IsDefined(typeof(IgnoreDataMemberAttribute))
                && property.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.Always)
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool IsNonModel(Type type) => type.IsValueType || type == typeof(string)
        || type == typeof(Uri) || type == typeof(Version)
        || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ModelReference<>));
}
