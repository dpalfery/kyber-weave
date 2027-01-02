using KyberWeave.Core.Review;
using Spectre.Console;

namespace KyberWeave.Cli.Commands.Review;

/// <summary>Prints what a review use case hands back, the same way for each command.</summary>
internal static class ReviewCommandOutput
{
    /// <summary>Prints the refusal, or the report and the lines after it, and returns the exit code.</summary>
    /// <param name="console">The console to print to.</param>
    /// <param name="result">What the use case handed back.</param>
    /// <param name="settings">The command's settings, which choose the format.</param>
    /// <param name="command">The command as typed after <c>kyber-weave</c>.</param>
    /// <param name="subjectLabel">Names what the findings are about.</param>
    internal static int Write(IAnsiConsole console, ReviewCommandResult result, AnalysisSettings settings, string command, string subjectLabel)
    {
        if (result.Report is { } report)
            CommandHelpers.Finish(console, report, settings, command, subjectLabel);
        return Write(console, result, command);
    }

    /// <summary>Prints the refusal or the lines of a use case that hands back no table of findings, and returns the exit code.</summary>
    /// <param name="console">The console to print to.</param>
    /// <param name="result">What the use case handed back.</param>
    /// <param name="command">The command as typed after <c>kyber-weave</c>.</param>
    internal static int Write(IAnsiConsole console, ReviewCommandResult result, string command)
    {
        // WriteLine takes the text as it is, so a path with brackets is not read as markup.
        if (result.ClientError is { } refusal)
            CommandHelpers.WriteUnfolded(console, () => console.WriteLine($"kyber-weave {command}: error: {refusal}"));

        if (result.Epilogue is { Count: > 0 } lines)
        {
            CommandHelpers.WriteUnfolded(console, () =>
            {
                foreach (string line in lines)
                    console.WriteLine(line);
            });
        }

        return result.ExitCode;
    }
}
