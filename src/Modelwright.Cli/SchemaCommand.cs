using System.Text;
using System.Text.Json;
using Modelwright.Core;
using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>Writes registered schemas whose bytes changed. Never loads models or runs transformations.</summary>
internal sealed class SchemaCommand(YamlWorkspaceBuilder yaml, GenerationPathOptions options)
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private sealed record Pending(ValidatedGenerationPath Destination, byte[] Bytes, bool Changed);

    internal int Run(string root, TextWriter output, TextWriter error)
    {
        var schemas = ModelSchemaExporter.Export(yaml);
        var pathOptions = options with
        {
            ModelPatterns = [.. options.ModelPatterns, .. yaml.Registrations.Select(registration => registration.Pattern)],
            SchemaPaths = [.. options.SchemaPaths, .. schemas.Select(schema => schema.Path)],
        };
        if (!GenerationPathPolicy.TryCreate(root, pathOptions, out var policy, out var failure))
            return Fail(error, failure);

        // Validate and compare everything first so a problem with one schema writes none.
        List<Diagnostic> diagnostics = [];
        List<Pending> pending = [];
        foreach (var schema in schemas)
        {
            if (!policy.TryValidate(schema.Path, GenerationDestinationKind.Schema, out var destination, out var rejected))
            {
                diagnostics.Add(rejected);
                continue;
            }
            var bytes = Utf8.GetBytes(schema.Text);
            try
            {
                var existing = File.Exists(destination.FullPath) ? File.ReadAllBytes(destination.FullPath) : null;
                if (existing is not null && !existing.AsSpan().SequenceEqual(bytes) && !IsGeneratedSchema(existing))
                    diagnostics.Add(new("GEN008", DiagnosticSeverity.Error,
                        "The schema destination holds an existing file that is not a Modelwright schema; move it or delete it first.", Path: schema.Path));
                else
                    pending.Add(new(destination, bytes, existing is null || !existing.AsSpan().SequenceEqual(bytes)));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(IoError(schema.Path, exception));
            }
        }
        if (GenerationPathPolicy.ValidateDistinct(pending.Select(item => item.Destination)) is { } collision)
            diagnostics.Add(collision);
        if (diagnostics.Count == 0)
            foreach (var item in pending.Where(item => item.Changed))
            {
                try
                {
                    Write(policy, item);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    diagnostics.Add(IoError(item.Destination.RelativePath, exception));
                    break;
                }
            }

        var (errors, _) = DiagnosticFormat.Write(diagnostics, error);
        var written = errors == 0 ? pending.Count(item => item.Changed) : 0;
        output.WriteLine($"schema: {schemas.Count} schemas, {written} written, {schemas.Count - written} unchanged, {errors} errors");
        return errors == 0 ? CliHost.Success : CliHost.Failure;

        static int Fail(TextWriter error, Diagnostic diagnostic)
        {
            DiagnosticFormat.Write([diagnostic], error);
            return CliHost.Failure;
        }
    }

    private static void Write(GenerationPathPolicy policy, Pending item)
    {
        // Recheck immediately before the write, as the policy requires for symlink-safe mutation.
        if (policy.TryValidate(item.Destination.RelativePath, GenerationDestinationKind.Schema, out var destination, out var rejected) is false)
            throw new IOException(rejected.Message);

        var parent = Path.GetDirectoryName(destination.FullPath)!;
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent, $".modelwright-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(item.Bytes);
            File.Move(temporary, destination.FullPath, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    // Without a manifest entry, a Modelwright schema is recognised by its declared dialect.
    private static bool IsGeneratedSchema(byte[] content)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("$schema", out var dialect)
                && dialect.ValueKind == JsonValueKind.String
                && dialect.GetString() == ModelSchemaExporter.Dialect;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static Diagnostic IoError(string path, Exception exception) =>
        new("GEN013", DiagnosticSeverity.Error, $"Schema filesystem operation failed: {exception.Message}", Path: path);
}
