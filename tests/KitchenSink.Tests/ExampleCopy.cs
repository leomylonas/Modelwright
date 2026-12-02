using KitchenSink.Generator;
using KitchenSink.Generator.Formatting;
using Modelwright.Cli;

namespace KitchenSink.Tests;

/// <summary>A temporary copy of the kitchen-sink example, so commands never touch the committed files.</summary>
internal sealed class ExampleCopy : IDisposable
{
    /// <summary>The committed example, which holds the restored Node tools that copies leave behind.</summary>
    public static readonly string Source = FindExample();
    private readonly string parent = Directory.CreateTempSubdirectory("kitchen-sink-").FullName;

    public ExampleCopy()
    {
        Root = Path.Combine(parent, "KitchenSink");
        Copy(Source, Root);
    }

    public string Root { get; }

    public string Path_(string relative) =>
        Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public string Read(string relative) => File.ReadAllText(Path_(relative));

    public void Write(string relative, string text)
    {
        var path = Path_(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public (int Code, string Out, string Err) Run(params string[] args) =>
        Run(KitchenSinkGenerator.CreateBuilder(FormattingOptions.None), args);

    public (int Code, string Out, string Err) Run(CliBuilder builder, params string[] args)
    {
        using StringWriter output = new(),
            error = new();
        var code = builder.Build().Run([.. args, "--root", Root], output, error);
        return (code, output.ToString(), error.ToString());
    }

    /// <summary>Every file under the root by relative path, with content and write time, to prove commands wrote nothing.</summary>
    public Dictionary<string, (string Text, DateTime Time)> Snapshot() =>
        Directory
            .EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .Where(path =>
                !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !path.Contains(
                    $"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}"
                )
            )
            .ToDictionary(
                path => Path.GetRelativePath(Root, path).Replace('\\', '/'),
                path => (File.ReadAllText(path), File.GetLastWriteTimeUtc(path))
            );

    public void Dispose() => Directory.Delete(parent, recursive: true);

    internal static string FindExample()
    {
        for (
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent
        )
            if (File.Exists(Path.Combine(directory.FullName, "Modelwright.slnx")))
                return Path.Combine(directory.FullName, "examples", "KitchenSink");
        throw new InvalidOperationException(
            "Modelwright.slnx was not found above the test binaries."
        );
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var directory in Directory.EnumerateDirectories(from))
        {
            var name = Path.GetFileName(directory);
            if (name is not ("bin" or "obj" or "node_modules"))
                Copy(directory, Path.Combine(to, name));
        }
    }
}
