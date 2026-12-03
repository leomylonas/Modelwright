namespace KitchenSink.Generator.Formatting;

/// <summary>The messages of the exceptions thrown by the example's formatter configuration and ESLint formatter.</summary>
internal static class FormattingErrors
{
    private const string UnknownFormattersTemplate = "{0} lists unknown formatters: {1}. Use csharpier, prettier, eslint or all.";

    internal static string UnknownFormatters(string variable, IEnumerable<string> unknown) =>
        string.Format(UnknownFormattersTemplate, variable, string.Join(", ", unknown));

    private const string InvalidPrettierStageTemplate = "{0} must be before-merge or after-merge, not '{1}'.";

    internal static string InvalidPrettierStage(string variable, string value) => string.Format(InvalidPrettierStageTemplate, variable, value);

    private const string EslintExitedTemplate = "ESLint exited with code {0}.\n{1}\n{2}";

    internal static string EslintExited(int exitCode, string stdout, string stderr) => string.Format(EslintExitedTemplate, exitCode, stdout, stderr).TrimEnd();

    private const string EslintFatalTemplate = "ESLint could not process {0}: {1}";

    internal static string EslintFatal(string destinationPath, string? message) => string.Format(EslintFatalTemplate, destinationPath, message);
}
