using System.Text.RegularExpressions;
using KyberWeave.Tests.Corpus;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Pins the fallback sections (packet 17.4) the conductor and the review council follow when
/// they hold <c>arbiter_evaluate_agent_dispatch_or_return</c> instead of a hook: the tool, marker
/// and status tokens they name, the review call points, the keep-the-headers rule, and no harness
/// names (the signal is the tool, not the harness). Keying on the tool, handling notes as a hook
/// would, and status provenance are graded from the prose rule catalog.
/// </summary>
public sealed class ArbiterFallbackContractTests
{
    private const string FallbackHeading = "## Arbiter fallback";

    private static readonly string[] HarnessNames =
    [
        "claude",
        "copilot",
        "cursor",
        "codex",
        "opencode",
        "antigravity",
        "devin",
        "zcode",
        "factory",
        "warp",
        "pi",
    ];

    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    private static string ConductorContract =>
        Corpus.ReadText("products/kyber-squad/agents/conductor.md");

    private static string ReviewerContract =>
        Corpus.ReadText("products/kyber-squad/agents/code-reviewer.md");

    private static string SkillContract =>
        Corpus.ReadText("products/kyber-squad/skills/code-review/SKILL.md");

    [Fact]
    public void ConductorFallback_NamesArbiterEvaluate()
    {
        Assert.Contains("arbiter_evaluate_agent_dispatch_or_return", FallbackSection(ConductorContract), StringComparison.Ordinal);
    }

    [Fact]
    public void ConductorFallback_NamesTheEscalationStatus()
    {
        Assert.Contains("STATUS: ARBITER_ESCALATION", FallbackSection(ConductorContract), StringComparison.Ordinal);
    }

    [Fact]
    public void ReviewerFallback_NamesArbiterEvaluate()
    {
        string section = FallbackSection(ReviewerContract);

        Assert.Contains("arbiter_evaluate_agent_dispatch_or_return", section, StringComparison.Ordinal);
    }

    [Fact]
    public void ReviewerFallback_NamesEveryReviewNoteStatus()
    {
        string section = FallbackSection(ReviewerContract);

        Assert.Contains("STATUS: ARBITER_SKIP", section, StringComparison.Ordinal);
        Assert.Contains("STATUS: ARBITER_VERIFIED", section, StringComparison.Ordinal);
        Assert.Contains("STATUS: ARBITER_ANNOTATION", section, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("conductor")]
    [InlineData("code-reviewer")]
    [InlineData("code-review")]
    public void FallbackSections_NameNoHarness(string document)
    {
        string section = FallbackSection(Contract(document));

        foreach (string harness in HarnessNames)
        {
            Assert.DoesNotMatch(
                $@"\b{Regex.Escape(harness)}\b",
                section);
        }
    }

    /// <summary>
    /// The call replaces no header: a harness can have both the tool and a dispatch hook, and the hook reads the headers
    /// to give the worker its instructions. The sentence that says so names every marker the path contracts define.
    /// </summary>
    [Theory]
    [InlineData("KYBER-ARBITER")]
    [InlineData("PLAN_FILE:")]
    [InlineData("TASK:")]
    [InlineData("INTAKE:")]
    [InlineData("FEATURE:")]
    [InlineData("PHASE:")]
    [InlineData("FINALIZE")]
    [InlineData("FINDINGS:")]
    public void ConductorFallback_NamesEveryRoutingMarkerTheDispatchKeeps(string marker)
    {
        Assert.Contains(marker, FallbackSection(ConductorContract), StringComparison.Ordinal);
    }

    /// <summary>
    /// The fallback names every contract whose markers the dispatch keeps, so a reader can find the rule
    /// that requires each. The execution rules moved into the shared <c>delivery-execution</c>
    /// skill; the path contracts keep their own references beside the conductor.
    /// </summary>
    /// <remarks>
    /// Each contract is named, not linked by a path into another directory: the conductor's
    /// body ships to targets that mount it away from this tree, so a relative link out of
    /// <c>agents/</c> would break there. The names are what a reader follows.
    /// </remarks>
    [Fact]
    public void ConductorFallback_PointsAtTheContractThatDefinesTheMarkers()
    {
        string section = FallbackSection(ConductorContract);

        foreach (string contract in new[]
        {
            "delivery-execution",
            "intake-path",
            "plan-path",
            "spec-path",
        })
        {
            Assert.Contains(contract, section, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("conductor")]
    [InlineData("code-reviewer")]
    [InlineData("code-review")]
    public void FallbackSections_NeverDropTheRoutingHeaders(string document)
    {
        string section = FallbackSection(Contract(document));

        Assert.DoesNotContain("no routing header", section, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("without those header", section, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// No contract may make the label depend on which tools the agent holds: the hook knows a Squad dispatch with no
    /// task or technology line only by it, and Antigravity reads no other.
    /// </summary>
    [Theory]
    [InlineData("agents/code-reviewer.md")]
    [InlineData("agents/conductor/references/intake-path.md")]
    [InlineData("agents/conductor/references/plan-path.md")]
    [InlineData("agents/conductor/references/spec-path.md")]
    [InlineData("skills/code-review/SKILL.md")]
    [InlineData("skills/delivery-execution/SKILL.md")]
    [InlineData("skills/kw-review-council/SKILL.md")]
    public void Contracts_DoNotExcuseAToolHolderFromTheLabel(string path)
    {
        string text = Corpus.ReadText($"products/kyber-squad/{path}");

        Assert.DoesNotContain(
            "Unless you hold `arbiter_evaluate_agent_dispatch_or_return`", text, StringComparison.Ordinal);
    }

    private static string Contract(string document) => document switch
    {
        "conductor" => ConductorContract,
        "code-reviewer" => ReviewerContract,
        _ => SkillContract,
    };

    private static string FallbackSection(string document)
    {
        int start = document.IndexOf(FallbackHeading + "\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Document has no '{FallbackHeading}' section.");

        int end = document.IndexOf("\n## ", start + FallbackHeading.Length, StringComparison.Ordinal);
        return end < 0 ? document[start..] : document[start..end];
    }
}
