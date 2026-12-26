using System.Text.RegularExpressions;
using KyberWeave.Tests.Corpus;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace KyberWeave.Tests;

/// <summary>Reads the jobs of the repository's GitHub Actions workflows.</summary>
internal static class WorkflowFile
{
    private const string ReleaseWorkflowPath = ".github/workflows/release.yml";

    /// <summary>One job of a workflow.</summary>
    /// <param name="relativePath">The workflow's path from the repository root.</param>
    /// <param name="jobName">The job.</param>
    /// <returns>The job's mapping.</returns>
    internal static YamlMappingNode Job(string relativePath, string jobName)
    {
        return RepositoryYaml.Child(RepositoryYaml.ReadRoot(relativePath), "jobs") is YamlMappingNode jobs
            && RepositoryYaml.Child(jobs, jobName) is YamlMappingNode job
            ? job
            : throw new InvalidOperationException($"{relativePath} has no job named '{jobName}'.");
    }

    /// <summary>A job's steps, in order; none when it declares none.</summary>
    /// <param name="job">The job's mapping.</param>
    /// <returns>The steps.</returns>
    internal static List<WorkflowStep> Steps(YamlMappingNode job)
    {
        if (RepositoryYaml.Child(job, "steps") is not YamlSequenceNode steps) return [];

        return steps.Children
            .OfType<YamlMappingNode>()
            .Select(step => new WorkflowStep(RepositoryYaml.Scalar(step, "name"), RepositoryYaml.Scalar(step, "run")))
            .ToList();
    }

    /// <summary>The <c>needs</c> of a job, in either the scalar or sequence form.</summary>
    /// <param name="job">The job's mapping.</param>
    /// <returns>The jobs it waits for.</returns>
    internal static IReadOnlyList<string> NeedsOf(YamlMappingNode job)
    {
        return RepositoryYaml.Child(job, "needs") switch
        {
            YamlSequenceNode sequence => sequence.Children
                .OfType<YamlScalarNode>()
                .Select(node => node.Value ?? string.Empty)
                .ToList(),
            YamlScalarNode scalar when scalar.Value is not null => [scalar.Value],
            _ => []
        };
    }

    /// <summary>The text of one release job, comments and layout included.</summary>
    /// <param name="jobName">The job.</param>
    /// <returns>The job's text, up to the next job.</returns>
    internal static string ReadReleaseJob(string jobName)
    {
        string workflow = CheckoutCorpusSource.Checkout.ReadText(ReleaseWorkflowPath).ReplaceLineEndings("\n");
        int start = workflow.IndexOf("\n  " + jobName + ":\n", StringComparison.Ordinal);
        Assert.True(start >= 0, "release.yml has no " + jobName + " job.");
        Match next = Regex.Match(workflow[(start + 1)..], @"\n  [A-Za-z0-9_-]+:\n");
        return next.Success ? workflow.Substring(start, next.Index + 1) : workflow[start..];
    }
}

/// <summary>One step of a workflow job.</summary>
/// <param name="Name">The step's name, if it has one.</param>
/// <param name="Run">The script it runs, if it runs one.</param>
internal sealed record WorkflowStep(string? Name, string? Run);
