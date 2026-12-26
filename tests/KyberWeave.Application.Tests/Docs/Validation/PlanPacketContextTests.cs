using KyberWeave.Core.Docs.Validation;
using Xunit;

namespace KyberWeave.Tests;

public sealed class PlanPacketContextTests
{
    [Fact]
    public void AnEscapedPipeDoesNotSplitADecisionCell()
    {
        PlanPacketContext context = PlanPacketContext.Parse(
            """
            ## Decisions

            | ID | Decision | Rationale |
            |---|---|---|
            | D1 | Accept `a \| T1 difficulty` as text | It is one cell |
            """);

        Assert.True(context.TryGetDecision("D1", out PlanDecision? decision));
        Assert.Equal(["D1", "Accept `a \\| T1 difficulty` as text", "It is one cell"], decision.Row.Cells);
        Assert.False(context.HasDecisionStartingWith("T1 difficulty"));
    }

    [Fact]
    public void APipeAfterTwoBackslashesStaysInItsCellAsGitHubRendersIt()
    {
        PlanPacketContext context = PlanPacketContext.Parse(
            """
            ## Decisions

            | ID | Decision | Rationale |
            |---|---|---|
            | D1 | C:\\| T1 difficulty | It is one cell |
            """);

        Assert.True(context.TryGetDecision("D1", out PlanDecision? decision));
        Assert.Equal(["D1", @"C:\\| T1 difficulty", "It is one cell"], decision.Row.Cells);
    }
}
