using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Modelwright.Core;

namespace Modelwright.Yaml;

internal static class YamlModelContract
{
    private static readonly ConcurrentDictionary<Type, Dictionary<string, Member>> Members = new();

    internal static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RestrictModelProperties } },
            Converters = { new ModelReferenceConverterFactory(), new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
        };
        options.MakeReadOnly();
        return options;
    }

    internal static Member GetMember(JsonTypeInfo contract, string key) =>
        Members.GetOrAdd(contract.Type, _ =>
        {
            var nullability = new NullabilityInfoContext();
            return contract.Properties.ToDictionary(property => property.Name, property =>
                new Member(property.PropertyType, property.AttributeProvider is PropertyInfo clrProperty
                    ? nullability.Create(clrProperty)
                    : null), StringComparer.Ordinal);
        }).GetValueOrDefault(key);

    private static void RestrictModelProperties(JsonTypeInfo contract)
    {
        if (contract.Kind != JsonTypeInfoKind.Object)
            return;

        contract.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        var members = MetamodelDescriptor.For(contract.Type).Members;
        for (var i = contract.Properties.Count - 1; i >= 0; i--)
        {
            var property = contract.Properties[i];
            if (property.IsExtensionData || property.AttributeProvider is not PropertyInfo clrProperty
                || !members.Any(member => member.Property.DeclaringType == clrProperty.DeclaringType
                    && member.Property.HasSameMetadataDefinitionAs(clrProperty)))
                contract.Properties.RemoveAt(i);
        }
    }

    internal readonly record struct Member(Type? Type, NullabilityInfo? Nullability);

    private sealed class ModelReferenceConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(ModelReference<>);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(ModelReferenceConverter<>).MakeGenericType(typeToConvert.GenericTypeArguments))!;
    }

    private sealed class ModelReferenceConverter<T> : JsonConverter<ModelReference<T>> where T : class
    {
        public override ModelReference<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String || reader.GetString() is not { } identifier || string.IsNullOrWhiteSpace(identifier))
                throw new JsonException("A model reference must be a nonempty string identifier.");
            return new(identifier);
        }

        public override void Write(Utf8JsonWriter writer, ModelReference<T> value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Identifier);
    }
}
