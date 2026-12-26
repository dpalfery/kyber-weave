using System.Text.RegularExpressions;
using KyberWeave.Cli.Commands.Arbiter;
using KyberWeave.Tests.Arbiter;
using Spectre.Console.Cli;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>Runs an Arbiter verb over an in-memory host, and reads the per-harness lines the verbs print.</summary>
internal static class ArbiterCommandRuns
{
    /// <summary>Runs <c>arbiter tune</c> against a repository.</summary>
    internal static ArbiterCommandRun RunTune(this InMemoryArbiterHost host, string repo, params string[] extra)
    {
        string[] arguments = ["arbiter", "tune", repo, .. extra];
        CommandApp app = host.App(config =>
            config.AddBranch("arbiter", arbiter => arbiter.AddCommand<ArbiterTuneCommand>("tune")));
        return host.Run(() => app.Run(arguments));
    }

    /// <summary>
    /// Asserts that one output line names <paramref name="harness"/> and carries every fragment, so a
    /// per-harness gating line is checked as a unit rather than as separate words elsewhere in the output.
    /// </summary>
    internal static void AssertHarnessLine(string output, string harness, params string[] fragments)
    {
        IEnumerable<string> named = output.Split('\n')
            .Where(line => Regex.IsMatch(line, $@"\b{harness}\b"));
        bool found = named.Any(line => fragments.All(fragment => line.Contains(fragment, StringComparison.Ordinal)));
        Assert.True(
            found,
            $"Expected a line naming '{harness}' with [{string.Join(", ", fragments)}]. Output:\n{output}");
    }
}
