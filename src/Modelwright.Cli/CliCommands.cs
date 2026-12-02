using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>Everything one command needs: the resolved arguments, the configured builders and the output streams.</summary>
internal sealed record CliContext(
    YamlWorkspaceBuilder Yaml,
    GenerationRegistrations Generation,
    GenerationPathOptions Options,
    string Root,
    ParsedCommand Command,
    TextWriter Output,
    TextWriter Error,
    CancellationToken CancellationToken
);

/// <summary>A runnable command. <paramref name="MaxArguments"/> counts the positional words after its name.</summary>
internal sealed record CliCommand(
    string Name,
    Func<CliContext, int> Run,
    int MaxArguments = 0,
    bool AcceptsDryRun = false
);

/// <summary>
/// The commands of the CLI, used both to validate a command line and to dispatch it. A future command
/// (for example an agent or language-server front end) is added here and in <see cref="CliHost.Help"/>, and nowhere else.
/// </summary>
internal static class CliCommands
{
    internal static IReadOnlyList<CliCommand> All { get; } =
    [
        new("schema", SchemaCommand.Run),
        new("validate models", ValidateModelsCommand.Run),
        new("validate files", ValidateFilesCommand.Run, MaxArguments: 1),
        new("validate", context =>
            Math.Max(ValidateModelsCommand.Run(context), ValidateFilesCommand.Run(context))
        ),
        new("check", context => GenerateCommand.Run(GenerateMode.Check, context)),
        new(
            "generate",
            context =>
                GenerateCommand.Run(
                    context.Command.DryRun ? GenerateMode.DryRun : GenerateMode.Apply,
                    context
                ),
            AcceptsDryRun: true
        ),
    ];

    /// <summary>Finds the command named by the longest prefix of <paramref name="words"/>, with the remaining words as its arguments.</summary>
    internal static bool TryMatch(
        IReadOnlyList<string> words,
        out CliCommand command,
        out IReadOnlyList<string> arguments
    )
    {
        command = null!;
        var length = 0;
        foreach (var candidate in All)
        {
            var name = candidate.Name.Split(' ');
            if (
                name.Length > length
                && name.Length <= words.Count
                && name.SequenceEqual(words.Take(name.Length))
            )
                (command, length) = (candidate, name.Length);
        }
        arguments = words.Skip(length).ToArray();
        return command is not null && arguments.Count <= command.MaxArguments;
    }
}
