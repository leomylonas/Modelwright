using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using Modelwright.Core;

namespace Modelwright.Yaml;

/// <summary>A static JSON Schema for one registered root type and the repository-relative file it belongs in.</summary>
/// <param name="RootType">The CLR root type the schema describes.</param>
/// <param name="Path">The repository-relative schema destination from the registration.</param>
/// <param name="Text">The complete schema document: UTF-8 JSON with LF line endings and a trailing newline.</param>
public sealed record ModelSchema(Type RootType, string Path, string Text);

/// <summary>
/// Exports JSON Schema (draft-07) from registered root CLR types. The schema is derived from the same serialisation
/// contract the YAML loader uses and from CLR metadata alone: no model files, instances or registry symbols are read,
/// so identical metadata always yields identical text.
/// </summary>
/// <remarks>
/// <para>Matched with the loader: camelCase names, <c>required</c> members and constructor parameters, nullability of
/// members, collection items and dictionary values, camelCase string enums, no unknown members at any level, and
/// reference wrappers (including inside collections) as non-empty strings. Members appear in declaration order.</para>
/// <para>Tooling-only metadata: <see cref="DescriptionAttribute"/> becomes <c>description</c>; <see cref="RangeAttribute"/>
/// becomes <c>minimum</c>/<c>maximum</c> (with the exclusive variants); <see cref="MinLengthAttribute"/>,
/// <see cref="MaxLengthAttribute"/>, <see cref="LengthAttribute"/> and <see cref="StringLengthAttribute"/> become
/// <c>minLength</c>/<c>maxLength</c> on strings and <c>minItems</c>/<c>maxItems</c> on collections;
/// <see cref="RegularExpressionAttribute"/> becomes <c>pattern</c>; <see cref="DefaultValueAttribute"/> becomes
/// <c>default</c>. The YAML loader does not enforce these annotations, so a document can load while an editor reports
/// a schema warning. Attributes on positional record parameters must target the property (<c>[property: Range(1, 9)]</c>).</para>
/// </remarks>
public static partial class ModelSchemaExporter
{
    /// <summary>The JSON Schema dialect declared by every exported schema.</summary>
    public const string Dialect = "http://json-schema.org/draft-07/schema#";

    private static readonly JsonSchemaExporterOptions ExporterOptions = new() { TreatNullObliviousAsNonNullable = true, TransformSchemaNode = Transform };

    private static readonly JsonSerializerOptions WriterOptions = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Exports the schema text for a root type.</summary>
    /// <param name="rootType">A root CLR type registered with the YAML loader.</param>
    public static string Export(Type rootType)
    {
        ArgumentNullException.ThrowIfNull(rootType);
        var exported = YamlModelContract.Options.GetJsonSchemaAsNode(rootType, ExporterOptions).AsObject();
        var document = new JsonObject { ["$schema"] = Dialect };
        // Move nodes to put the dialect first; a JSON node cannot have two parents.
        foreach (var (name, value) in exported.ToArray())
        {
            exported.Remove(name);
            document[name] = value;
        }
        return document.ToJsonString(WriterOptions) + "\n";
    }

    /// <summary>Lists the registered schema destinations in ordinal order without rendering any schema text.</summary>
    /// <exception cref="InvalidOperationException">Different root types share one schema destination.</exception>
    public static IReadOnlyList<string> Paths(YamlWorkspaceBuilder builder)
    {
        RequireNoSchemaConflict(builder);
        return builder.Registrations.Select(registration => registration.SchemaPath).Distinct().Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>Exports every registered schema, ordered by destination so output never depends on registration order.</summary>
    /// <exception cref="InvalidOperationException">Different root types share one schema destination.</exception>
    public static IReadOnlyList<ModelSchema> Export(YamlWorkspaceBuilder builder)
    {
        RequireNoSchemaConflict(builder);
        var destinations = builder
            .Registrations.Select(registration => (registration.SchemaPath, registration.RootType))
            .Distinct()
            .OrderBy(destination => destination.SchemaPath, StringComparer.Ordinal)
            .ThenBy(destination => destination.RootType.ToString(), StringComparer.Ordinal)
            .ToArray();
        return destinations.Select(destination => new ModelSchema(destination.RootType, destination.SchemaPath, Export(destination.RootType))).ToArray();
    }

    private static void RequireNoSchemaConflict(YamlWorkspaceBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        foreach (var (_, message) in ModelDocumentRegistration.SchemaDestinationConflicts(builder.Registrations))
            throw new InvalidOperationException(message);
    }
}
