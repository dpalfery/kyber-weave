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

    private static readonly List<YamlMappingNode> Steps =
        [.. ((YamlSequenceNode)RepositoryYaml.Child(WorkflowFile.Job(CiWorkflowPath, "skill-docs-gate"), "steps")!)
            .Children.Cast<YamlMappingNode>()];

    [Fact]
    public void TheIndexIsBuiltBeforeTheChecksThatReadIt()
    {
        int index = StepRunning("codegraph init .");

        Assert.True(index < StepRunning("docs drift ."));
        Assert.True(index < StepRunning("docs integrity-check ."));
    }

    [Fact]
    public void TheRepeatCheckFailsOnWarningsAndOnlyForTheChange()
    {
        YamlMappingNode step = Steps[StepRunning("docs integrity-check .")];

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
        YamlMappingNode step = Steps[StepRunning(command)];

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

    private static int StepRunning(string command)
    {
        int index = Steps.FindIndex(step =>
            RepositoryYaml.Scalar(step, "run")?.Contains(command, StringComparison.Ordinal) == true);
        Assert.True(index >= 0, $"no step of skill-docs-gate runs '{command}'");
        return index;
    }

    [GeneratedRegex(@"@colbymchenry/codegraph@(?<version>\S+)", RegexOptions.CultureInvariant)]
    private static partial Regex CodeGraphPin();
}
