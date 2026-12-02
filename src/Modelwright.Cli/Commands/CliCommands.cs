using Modelwright.Generation;
using Modelwright.Yaml;

namespace Modelwright.Cli;

/// <summary>Everything one command needs: the resolved arguments, the configured builders and the output streams.</summary>
internal sealed record CliContext(
    YamlWorkspaceBuilder Yaml,
    GenerationRegistrations Generation,
    GenerationPathOptions Options,
    string Root,
    GenerationLineEnding LineEnding,
    ParsedCommand Command,
    TextWriter Output,
    TextWriter Error,
    CancellationToken CancellationToken
);

/// <summary>A runnable command and its command-specific usage.</summary>
internal sealed class CliCommand(
    string name,
    Func<CliContext, int> run,
    string description,
    string? argumentName = null,
    string? dryRunDescription = null,
    bool acceptsLineEnding = false
)
{
    private readonly string[] words = name.Split(' ');

    internal string Name { get; } = name;
    internal Func<CliContext, int> Run { get; } = run;
    internal bool AcceptsArgument => argumentName is not null;
    internal bool AcceptsDryRun => dryRunDescription is not null;
    internal bool AcceptsLineEnding { get; } = acceptsLineEnding;

    /// <summary>Returns the number of command words consumed, or zero if any command word is missing or different.</summary>
    internal int MatchPrefix(IReadOnlyList<string> input)
    {
        if (words.Length > input.Count)
            return 0;
        for (var i = 0; i < words.Length; i++)
            if (words[i] != input[i])
                return 0;
        return words.Length;
    }

    /// <summary>Yields usage for the base command and, if supported, its dry-run form.</summary>
    internal IEnumerable<(string Usage, string Description)> HelpEntries()
    {
        yield return (argumentName is null ? Name : $"{Name} [{argumentName}]", description);
        if (dryRunDescription is not null)
            yield return ($"{Name} {CliCommands.DryRunOption}", dryRunDescription);
    }
}

/// <summary>The CLI's command descriptions, option eligibility and dispatch.</summary>
internal static class CliCommands
{
    internal const string DryRunOption = "--dry-run";

    // Declaration order is command help order, not matching priority.
    private static readonly CliCommand[] Commands =
    [
        new("schema", SchemaCommand.Run, "Write registered JSON schemas whose content changed.", acceptsLineEnding: true),
        new(
            "validate",
            context => Math.Max(ValidateModelsCommand.Run(context), ValidateFilesCommand.Run(context)),
            "Validate models, then file ownership. Writes nothing."
        ),
        new("validate models", ValidateModelsCommand.Run, "Load, resolve and validate models. Writes nothing."),
        new("validate files", ValidateFilesCommand.Run, "Validate manifest ownership of all managed files, or one file. Writes nothing.", argumentName: "path"),
        new(
            "check",
            context => GenerateCommand.Run(GenerateMode.Check, context),
            "Plan generation and fail if any generated file or the manifest would change. Writes nothing.",
            acceptsLineEnding: true
        ),
        new(
            "generate",
            context => GenerateCommand.Run(context.Command.DryRun ? GenerateMode.DryRun : GenerateMode.Apply, context),
            "Plan and apply generation, writing changed files only.",
            dryRunDescription: "Plan generation and list the operations and warnings. Writes nothing.",
            acceptsLineEnding: true
        ),
    ];

    /// <summary>Enumerates command usage in help-table order, including separate entries for dry-run forms.</summary>
    internal static IEnumerable<(string Usage, string Description)> HelpEntries() => Commands.SelectMany(command => command.HelpEntries());

    internal static string DryRunCommandNames => string.Join(" and ", Commands.Where(command => command.AcceptsDryRun).Select(command => command.Name));

    internal static string LineEndingCommandNames
    {
        get
        {
            // Option help and diagnostics historically list these commands in reverse help-table order.
            var names = Enumerable.Reverse(Commands).Where(command => command.AcceptsLineEnding).Select(command => command.Name).ToArray();
            return names.Length == 1 ? names[0] : $"{string.Join(", ", names, 0, names.Length - 1)} and {names[^1]}";
        }
    }

    /// <summary>Finds the longest matching command prefix, then checks whether it accepts the remaining word, if any.</summary>
    internal static bool TryMatch(IReadOnlyList<string> words, out CliCommand command, out string? argument)
    {
        command = null!;
        argument = null;
        var length = 0;
        foreach (var candidate in Commands)
        {
            var matched = candidate.MatchPrefix(words);
            if (matched > length)
                (command, length) = (candidate, matched);
        }
        if (command is null || words.Count - length > (command.AcceptsArgument ? 1 : 0))
            return false;
        if (words.Count > length)
            argument = words[length];
        return true;
    }
}
