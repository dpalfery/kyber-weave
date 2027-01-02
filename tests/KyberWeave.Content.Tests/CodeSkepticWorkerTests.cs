using System.Text.RegularExpressions;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Tests.Corpus;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>The lookups that a review counts are the ones its workers were given.</summary>
public sealed class CodeSkepticWorkerTests
{
    /// <summary>A tool that only one of the two lists names would be counted as never used, or not be counted.</summary>
    [Theory]
    [InlineData(@"mcp__kw-docs__(\w+)")]
    [InlineData(@"(?<=[ \[])kw-docs/(\w+)")]
    public void EveryHarnessGivesTheWorkersTheToolsThatAreCounted(string written)
    {
        string worker = CheckoutCorpusSource.Checkout.ReadText(".claude/agents/kw-code-skeptic-v3-worker.md");
        string tools = Regex.Match(worker, "^tools: (.+)$", RegexOptions.Multiline).Groups[1].Value;

        Assert.Equal(SkepticToolLog.Given, Regex.Matches(tools, written).Select(one => one.Groups[1].Value));
    }
}
