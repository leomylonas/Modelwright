using System.Text.Json;
using Modelwright.Generation;

namespace Modelwright.Cli;

internal static class RootConfiguration
{
    internal const string FileName = ".modelwright.json";
    private const string Auto = "auto";
    private const string Lf = "lf";
    private const string CrLf = "crlf";

    internal const string LineEndingValues = $"{Lf}, {CrLf}, or {Auto}";
    internal const string LineEndingHelpValues = $"{Auto}, {Lf}, or {CrLf}";

    /// <summary>Maps an exact configuration or command-line spelling to a line-ending mode, or returns null for an unknown value.</summary>
    internal static GenerationLineEnding? ParseLineEnding(string? value) =>
        value switch
        {
            Auto => GenerationLineEnding.Auto,
            Lf => GenerationLineEnding.Lf,
            CrLf => GenerationLineEnding.CrLf,
            _ => null,
        };

    /// <summary>Reads the root's configured line ending, using automatic detection when the file or setting is absent.</summary>
    internal static GenerationLineEnding ReadLineEnding(string root)
    {
        var path = Path.Combine(root, FileName);
        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw InvalidConfiguration(path, "Expected a JSON object.");

            GenerationLineEnding? lineEnding = null;
            // Enumerate instead of looking up the property so duplicates and unknown keys can be rejected.
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!property.NameEquals("lineEnding"))
                    throw InvalidConfiguration(path, $"Unknown property '{property.Name}'. The supported property is 'lineEnding'.");
                if (lineEnding is not null)
                    throw InvalidConfiguration(path, "Property 'lineEnding' appears more than once.");

                if (property.Value.ValueKind == JsonValueKind.String)
                    lineEnding = ParseLineEnding(property.Value.GetString());
                if (lineEnding is null)
                    throw InvalidConfiguration(path, $"Property 'lineEnding' must be a string: {LineEndingValues}.");
            }
            return lineEnding ?? GenerationLineEnding.Auto;
        }
        catch (FileNotFoundException)
        {
            return GenerationLineEnding.Auto;
        }
        catch (DirectoryNotFoundException)
        {
            return GenerationLineEnding.Auto;
        }
        catch (JsonException exception)
        {
            throw InvalidConfiguration(path, $"Invalid JSON: {exception.Message}", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Cannot read root configuration '{path}': {exception.Message}", exception);
        }
    }

    /// <summary>Attaches the configuration path to a syntax or value error reported to the caller.</summary>
    private static InvalidOperationException InvalidConfiguration(string path, string message, Exception? innerException = null) =>
        new($"Invalid root configuration '{path}': {message}", innerException);
}
