namespace Modelwright.Cli;

/// <summary>Renders the usage text shown by <c>help</c>, <c>--help</c> and <c>-h</c>.</summary>
internal static class CliHelp
{
    internal static void Write(TextWriter output)
    {
        var commands = CliCommands.HelpEntries().ToArray();
        var options = CommandLine.HelpEntries().ToArray();
        var usageWidth = Math.Max(commands.Max(entry => entry.Usage.Length), options.Max(entry => entry.Usage.Length));

        output.Write("Usage: <executable> <command> [options]\n\n");
        WriteSection("Commands", commands);
        WriteSection("Options", options);
        output.Write($"Exit codes: {CliHost.Success} success, {CliHost.Failure} failure, {CliHost.UsageError} usage error.\n");
        output.WriteLine("Summaries go to stdout; diagnostics go to stderr.");

        void WriteSection(string heading, (string Usage, string Description)[] entries)
        {
            output.Write(heading);
            output.Write(":\n");
            foreach (var (usage, description) in entries)
            {
                output.Write("  ");
                output.Write(usage.PadRight(usageWidth));
                output.Write("  ");
                output.Write(description);
                output.Write('\n');
            }
            output.Write('\n');
        }
    }
}
