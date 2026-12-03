using Modelwright.Generation;

namespace Modelwright.Cli;

/// <summary>Defines global options and parses arguments before resolving a command.</summary>
internal static class CommandLine
{
    internal const string HelpOptionName = "--help";
    private const string LineEndingOptionName = "--line-ending";

    private enum OptionKind
    {
        Root,
        LineEnding,
        Help,
    }

    /// <summary>A global option's spellings, value syntax, and help text.</summary>
    private sealed record Option(
        OptionKind Kind,
        string Name,
        string Description,
        string? ValueName = null,
        string? Alias = null,
        bool AllowOptionLikeValue = false
    )
    {
        private string? AssignmentPrefix { get; } = ValueName is null ? null : Name + "=";

        internal string Usage => $"{(Alias is null ? "" : Alias + ", ")}{Name}{(ValueName is null ? "" : $" <{ValueName}>")}";

        /// <summary>Matches an option name, alias, or inline assignment without interpreting its value.</summary>
        internal bool Matches(string argument) =>
            argument == Name
            || (Alias is not null && argument == Alias)
            || (AssignmentPrefix is not null && argument.StartsWith(AssignmentPrefix, StringComparison.Ordinal));

        /// <summary>Reads an inline or separate value for an already matched value-taking option.</summary>
        internal string? ReadValue(string[] args, ref int index)
        {
            var argument = args[index];
            if (argument != Name)
                return argument[AssignmentPrefix!.Length..];
            return index + 1 < args.Length && (AllowOptionLikeValue || !args[index + 1].StartsWith('-')) ? args[++index] : null;
        }
    }

    private static readonly Option[] GlobalOptions =
    [
        new(
            OptionKind.Root,
            "--root",
            "Repository root. Defaults to the configured root, then the working directory.",
            ValueName: "path",
            AllowOptionLikeValue: true
        ),
        new(
            OptionKind.LineEnding,
            LineEndingOptionName,
            $"{RootConfiguration.LineEndingHelpValues}. Overrides {RootConfiguration.FileName} for {CliCommands.LineEndingCommandNames}.",
            ValueName: "value"
        ),
        new(OptionKind.Help, HelpOptionName, "Show this help.", Alias: "-h"),
    ];

    /// <summary>Enumerates global option usage in display order.</summary>
    internal static IEnumerable<(string Usage, string Description)> HelpEntries() => GlobalOptions.Select(option => (option.Usage, option.Description));

    /// <summary>Finds the global option matching an argument, if any.</summary>
    private static Option? FindOption(string argument)
    {
        foreach (var option in GlobalOptions)
            if (option.Matches(argument))
                return option;
        return null;
    }

    /// <summary>Parses global and command-specific arguments, or reports why the arguments are invalid.</summary>
    internal static bool TryParse(string[] args, out ParsedCommand command, out string? error)
    {
        command = new(null, null, false);
        error = null;
        string? root = null;
        GenerationLineEnding? lineEnding = null;
        var help = false;
        var dryRun = false;
        List<string> words = [];
        for (var i = 0; i < args.Length; i++)
        {
            var argument = args[i];
            var option = argument.StartsWith('-') ? FindOption(argument) : null;
            if (option is { Kind: OptionKind.Help } || argument == "help" && words.Count == 0)
                help = true;
            else if (argument == CliCommands.DryRunOption)
                dryRun = true;
            else if (option is { Kind: OptionKind.Root })
            {
                var value = option.ReadValue(args, ref i);
                if (string.IsNullOrEmpty(value))
                {
                    error = CliDiagnostics.MissingPath(option.Name);
                    return false;
                }
                if (root is not null)
                {
                    error = CliDiagnostics.DuplicateOption(option.Name);
                    return false;
                }
                root = value;
            }
            else if (option is { Kind: OptionKind.LineEnding })
            {
                if (lineEnding is not null)
                {
                    error = CliDiagnostics.DuplicateOption(option.Name);
                    return false;
                }

                var value = option.ReadValue(args, ref i);
                if (string.IsNullOrEmpty(value))
                {
                    error = CliDiagnostics.MissingLineEnding(option.Name);
                    return false;
                }
                lineEnding = RootConfiguration.ParseLineEnding(value);
                if (lineEnding is null)
                {
                    error = CliDiagnostics.InvalidLineEnding(option.Name, value);
                    return false;
                }
            }
            else if (argument.StartsWith('-'))
            {
                error = CliDiagnostics.UnknownOption(argument);
                return false;
            }
            else
                words.Add(argument);
        }

        if (help)
        {
            command = new(null, null, true);
            return true;
        }
        if (!CliCommands.TryMatch(words, out var match, out var file))
        {
            error = words.Count == 0 ? CliDiagnostics.NoCommand : CliDiagnostics.UnknownCommand(words);
            return false;
        }
        if (dryRun && !match.AcceptsDryRun)
        {
            error = CliDiagnostics.DryRunNotSupported();
            return false;
        }
        if (lineEnding is not null && !match.AcceptsLineEnding)
        {
            error = CliDiagnostics.LineEndingNotSupported(LineEndingOptionName);
            return false;
        }
        command = new(match, root, false, dryRun, file, lineEnding);
        return true;
    }
}
