using System.Text.RegularExpressions;
using KyberWeave.Tests.Corpus;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace KyberWeave.Tests;

/// <summary>
/// The <c>skill-docs-gate</c> job checks documents against the code and the change's own text for repeats, in an order
/// that gives both checks the index they need.
/// </summary>
public sealed partial class CiDocsGateTests
{
    private const string CiWorkflowPath = ".github/workflows/ci.yml";

    private const string SkipGuard = "steps.verdict.outputs.skip != 'true'";

    private const string JobName = "skill-docs-gate";

    private const string Cli = "dotnet run --project src/KyberWeave.Cli --no-build -c ${{ env.CONFIGURATION }} -- ";

    [Fact]
    public void TheIndexIsBuiltBeforeTheChecksThatReadIt()
    {
        int index = StepRunning("codegraph init .");

        Assert.True(index < StepRunning("docs drift ."));
        Assert.True(index < StepRunning("docs integrity-check ."));
    }

    [Fact]
    public void CodeGraphIsInstalledBeforeItBuildsTheIndex()
    {
        string[] lines = LinesOf(Steps()[StepRunning("codegraph init .")]);

        int install = Array.FindIndex(lines, line => Runs(line, "npm install --global") && CodeGraphPin().IsMatch(line));
        Assert.True(install >= 0, $"the step that builds the index in {CiWorkflowPath} does not install CodeGraph");
        Assert.True(install < Array.FindIndex(lines, line => Runs(line, "codegraph init .")));
    }

    [Theory]
    [InlineData("codegraph init .", "codegraph init .", true)]
    [InlineData("dotnet run --project src/KyberWeave.Cli --no-build -c ${{ env.CONFIGURATION }} -- docs drift . --format table", "docs drift .", true)]
    [InlineData("echo \"docs drift .\"", "docs drift .", false)]
    [InlineData("# codegraph init .", "codegraph init .", false)]
    [InlineData("echo dotnet run --project src/KyberWeave.Cli -- docs drift .", "docs drift .", false)]
    [InlineData("dotnet run --project src/KyberWeave.Cli # -- docs drift .", "docs drift .", false)]
    [InlineData("dotnet run --project src/KyberWeave.Cli $(echo x -- docs drift . >/dev/null)", "docs drift .", false)]
    [InlineData("dotnet run --project src/KyberWeave.Cli --no-build -c ${{ env.CONFIGURATION }} -- codegraph init .", "codegraph init .", false)]
    [InlineData("codegraph init ./other", "codegraph init .", false)]
    [InlineData("docs drift .foo", "docs drift .", false)]
    [InlineData("codegraph init . || true", "codegraph init .", false)]
    public void OnlyALineThatStartsTheCommandRunsIt(string line, string command, bool expected)
    {
        Assert.Equal(expected, Runs(line, command));
    }

    [Theory]
    [InlineData("set -euo pipefail\ncodegraph init .", true)]
    [InlineData("if false; then\n  codegraph init .\nfi", false)]
    [InlineData("build() {\n  codegraph init .\n}", false)]
    [InlineData("exit 0\ncodegraph init .", false)]
    [InlineData("cat <<EOF\ncodegraph init .\nEOF", false)]
    [InlineData("echo \\\ncodegraph init .", false)]
    [InlineData("false &&\ncodegraph init .", false)]
    [InlineData("true; exit 0\ncodegraph init .", false)]
    [InlineData("echo '\ncodegraph init .\n'", false)]
    public void ALineThatMayNotRunDoesNotCount(string script, bool expected)
    {
        Assert.Equal(expected, LinesOf(script).Any(line => Runs(line, "codegraph init .")));
    }

    [Fact]
    public void TheRepeatCheckFailsOnWarningsAndOnlyForTheChange()
    {
        YamlMappingNode step = Steps()[StepRunning("docs integrity-check .")];

        Assert.Contains("--base \"$BASE\" --fail-on warning", RepositoryYaml.Scalar(step, "run"), StringComparison.Ordinal);
        Assert.Equal(
            "${{ steps.base.outputs.ref }}",
            RepositoryYaml.Scalar(Assert.IsType<YamlMappingNode>(RepositoryYaml.Child(step, "env")), "BASE"));
    }

    [Theory]
    [InlineData("codegraph init .")]
    [InlineData("docs validate .")]
    [InlineData("docs drift .")]
    [InlineData("docs integrity-check .")]
    public void NothingButAReceiptSkipsACheck(string command)
    {
        YamlMappingNode step = Steps()[StepRunning(command)];

        Assert.Equal(SkipGuard, RepositoryYaml.Scalar(step, "if"));
        Assert.Null(RepositoryYaml.Child(step, "continue-on-error"));
    }

    [Fact]
    public void EveryJobInstallsTheSameCodeGraphVersion()
    {
        string[] versions = [.. CodeGraphPin()
            .Matches(CheckoutCorpusSource.Checkout.ReadText(CiWorkflowPath))
            .Select(match => match.Groups["version"].Value)];

        Assert.True(versions.Length > 1, "expected the integration job and the docs job to pin CodeGraph");
        Assert.Single(versions.Distinct(StringComparer.Ordinal));
    }

    /// <summary>The job's steps. A workflow with another shape fails here with its path, not in a type initializer.</summary>
    private static List<YamlMappingNode> Steps()
    {
        if (RepositoryYaml.Child(WorkflowFile.Job(CiWorkflowPath, JobName), "steps") is not YamlSequenceNode steps)
        {
            Assert.Fail($"{CiWorkflowPath} job '{JobName}' has no list of steps");
            return [];
        }

        return [.. steps.Children.Select((step, index) =>
        {
            Assert.True(step is YamlMappingNode, $"{CiWorkflowPath} job '{JobName}' step {index + 1} is not a mapping");
            return (YamlMappingNode)step;
        })];
    }

    private static int StepRunning(string command)
    {
        int index = Steps().FindIndex(step => LinesOf(step).Any(line => Runs(line, command)));
        Assert.True(index >= 0, $"no step of {JobName} in {CiWorkflowPath} runs '{command}'");
        return index;
    }

    private static string[] LinesOf(YamlMappingNode step) => LinesOf(RepositoryYaml.Scalar(step, "run") ?? string.Empty);

    /// <summary>
    /// The lines of a script that always run: those with nothing but plain commands before them. Anything else, such as
    /// a branch, an exit, a quote or a joined command, could skip what follows, so that does not count.
    /// </summary>
    private static string[] LinesOf(string script)
    {
        string[] lines = script.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return [.. lines.Take(lines.TakeWhile(line => PlainCommand().IsMatch(line)).Count() + 1)];
    }

    /// <summary>
    /// Whether a script line is the command, and nothing joined to it can hide its result. A <c>docs</c> command is run
    /// through this repository's own program, with the arguments the job uses.
    /// </summary>
    private static bool Runs(string line, string command)
    {
        string run = command.StartsWith("docs ", StringComparison.Ordinal) && line.StartsWith(Cli, StringComparison.Ordinal)
            ? line[Cli.Length..]
            : line;
        return run.StartsWith(command, StringComparison.Ordinal) && Arguments().IsMatch(run[command.Length..]);
    }

    [GeneratedRegex(@"^(?:\s[^|;&#]*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Arguments();

    [GeneratedRegex(@"^(?!(?:if|for|while|until|case|select|function|exit|return|exec|cd)\b)[\w\s@%+=:,./-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainCommand();

    [GeneratedRegex(@"@colbymchenry/codegraph@(?<version>\S+)", RegexOptions.CultureInvariant)]
    private static partial Regex CodeGraphPin();
}
