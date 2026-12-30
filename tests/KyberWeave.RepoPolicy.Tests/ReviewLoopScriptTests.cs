using System.Diagnostics;
using KyberWeave.Core.Processes;
using KyberWeave.Tests.Corpus;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Runs the Python tests of the review-loop skill's <c>pr_threads.py</c>, so CI covers a script that
/// posts to pull requests. The cases are in <c>tests/scripts/test_pr_threads.py</c>, over a fake
/// <c>gh</c>: no network and no real clock.
/// </summary>
public sealed class ReviewLoopScriptTests
{
    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    /// <summary>Every Python case passes, and the run was not empty.</summary>
    [Fact]
    public async Task ThePullRequestThreadScriptPassesItsPythonTests()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The script tests need python3 on a POSIX host.");

        ProcessStartInfo startInfo = new("python3")
        {
            WorkingDirectory = Corpus.Root,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string argument in new[] { "-B", "-m", "unittest", "discover", "-s", "tests/scripts" })
        {
            startInfo.ArgumentList.Add(argument);
        }

        ProcessResult result = await ProcessRunner.RunAsync(startInfo, string.Empty, TimeSpan.FromSeconds(30));

        string output = result.StandardOutput + result.StandardError;
        Assert.True(result.ExitCode == 0, output);
        Assert.Matches(@"Ran [1-9]\d* tests?", output);
    }
}
