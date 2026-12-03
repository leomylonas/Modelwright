using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Modelwright.Core;

namespace Modelwright.Yaml;

internal static class YamlModelContract
{
    private static readonly ConcurrentDictionary<Type, Dictionary<string, ContractMember>> Members = new();
    private static readonly ConcurrentDictionary<Type, EnumNames> Enums = new();
    private static readonly ConcurrentDictionary<Type, Func<string, object>> DictionaryKeys = new();

    internal static JsonSerializerOptions Options { get; } = CreateOptions();

    /// <summary>Freezes the shared JSON contract used for YAML parsing, serialization and schema export.</summary>
    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RestrictModelProperties } },
            Converters = { new ModelReferenceConverterFactory(), new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        };
        options.MakeReadOnly();
        return options;
    }

    /// <summary>Looks up a serialized member by its contract name, without resolving by CLR property name.</summary>
    internal static ContractMember? GetMember(Type type, string key) =>
        Members
            .GetOrAdd(type, static type =>
            {
                var members = new Dictionary<string, ContractMember>(StringComparer.Ordinal);
                var contract = Options.GetTypeInfo(type);
                if (contract.Kind != JsonTypeInfoKind.Object)
                    return members;
                var descriptor = MetamodelDescriptor.For(contract.Type);
                NullabilityInfoContext? nullability = null;
                foreach (var property in contract.Properties)
                    if (property.AttributeProvider is PropertyInfo clr && descriptor.FindMember(clr) is { } member)
                    {
                        // Inherited generic annotations can differ when reflected through the model rather than the JSON contract.
                        var shape = clr.ReflectedType == member.Property.ReflectedType ? member.Shape : MemberShape.Of(clr, nullability ??= new());
                        members[property.Name] = new(property, member.Property.Name, shape);
                    }
                return members;
            })
            .GetValueOrDefault(key);

    /// <summary>Requires a type that a YAML mapping can populate, the only root shape the loader accepts and the schema may describe.</summary>
    /// <exception cref="ArgumentException">The type is a scalar, collection or other non-mapping shape.</exception>
    internal static void RequireDocumentRoot(Type type, string parameter)
    {
        // Converter-backed scalars also report kind None, so the unconstrained object type is the only None root.
        if (type != typeof(object) && Options.GetTypeInfo(type).Kind is not (JsonTypeInfoKind.Object or JsonTypeInfoKind.Dictionary))
            throw new ArgumentException(YamlDiagnostics.RootTypeMustBeMapping(type), parameter);
    }

    /// <summary>Tests exact enum spelling when the converter publishes a finite list of names.</summary>
    internal static bool MatchesEnumSpelling(Type type, string name) =>
        Enums
            .GetOrAdd(type, static type =>
            {
                // Use the native string-enum converter's schema names, including explicit member names.
                var schema = Options.GetJsonSchemaAsNode(type);
                return new(
                    schema is JsonObject obj && obj["enum"] is JsonArray names
                        ? names.Select(name => name!.GetValue<string>()).ToHashSet(StringComparer.Ordinal)
                        : null
                );
            })
            .Names?.Contains(name)
        ?? true;

    /// <summary>Returns a cached key reader matching the JSON contract so source locations can use CLR dictionary keys.</summary>
    internal static Func<string, object> GetDictionaryKeyReader(Type type) =>
        DictionaryKeys.GetOrAdd(type, static type =>
            type == typeof(string)
                ? static key => key
                : typeof(YamlModelContract)
                    .GetMethod(nameof(ReadDictionaryKey), BindingFlags.Static | BindingFlags.NonPublic)!
                    .MakeGenericMethod(type)
                    .CreateDelegate<Func<string, object>>()
        );

    /// <summary>Interprets a serialized mapping key using the same converter that populates the model dictionary.</summary>
    private static object ReadDictionaryKey<TKey>(string name)
    {
        // Present the escaped key as a property-name token so converters handle it as a key, not a string value.
        var encoded = JsonEncodedText.Encode(name).EncodedUtf8Bytes;
        var length = encoded.Length + 6;
        Span<byte> json = length <= 256 ? stackalloc byte[length] : new byte[length];
        "{\""u8.CopyTo(json);
        encoded.CopyTo(json[2..]);
        "\":0}"u8.CopyTo(json[(encoded.Length + 2)..]);
        var reader = new Utf8JsonReader(json);
        reader.Read(); // StartObject
        reader.Read(); // PropertyName
        var converter = (JsonConverter<TKey>)Options.GetConverter(typeof(TKey));
        return converter.ReadAsPropertyName(ref reader, typeof(TKey), Options)!;
    }

    /// <summary>Limits the JSON object contract to model properties and disallows unmapped members.</summary>
    private static void RestrictModelProperties(JsonTypeInfo contract)
    {
        if (contract.Kind != JsonTypeInfoKind.Object)
            return;

        contract.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        var descriptor = MetamodelDescriptor.For(contract.Type);
        for (var i = contract.Properties.Count - 1; i >= 0; i--)
        {
            var property = contract.Properties[i];
            if (property.IsExtensionData || property.AttributeProvider is not PropertyInfo clr || descriptor.FindMember(clr) is null)
                contract.Properties.RemoveAt(i);
        }
    }

    /// <summary>A serialised property with its CLR name and shape as reflected by the JSON contract.</summary>
    internal sealed record ContractMember(JsonPropertyInfo Json, string Name, MemberShape Shape);

    private readonly record struct EnumNames(HashSet<string>? Names);

    private sealed class ModelReferenceConverterFactory : JsonConverterFactory
    {
        /// <summary>Handles only model reference wrappers, not arbitrary types that have an identifier.</summary>
        public override bool CanConvert(Type typeToConvert) => MemberShape.GetReferenceTarget(typeToConvert) is not null;

        /// <summary>Creates a converter closed over the target CLR type of the reference.</summary>
        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(ModelReferenceConverter<>).MakeGenericType(typeToConvert.GenericTypeArguments))!;
    }

    private sealed class ModelReferenceConverter<T> : JsonConverter<ModelReference<T>>
        where T : class
    {
        /// <summary>Creates an unresolved reference from a nonblank identifier token.</summary>
        public override ModelReference<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String || reader.GetString() is not { } identifier || string.IsNullOrWhiteSpace(identifier))
                throw new JsonException(YamlDiagnostics.InvalidReferenceIdentifier);
            return new(identifier);
        }

        /// <summary>Serializes the identifier alone, even after the reference has been resolved.</summary>
        public override void Write(Utf8JsonWriter writer, ModelReference<T> value, JsonSerializerOptions options) => writer.WriteStringValue(value.Identifier);
    }
}
