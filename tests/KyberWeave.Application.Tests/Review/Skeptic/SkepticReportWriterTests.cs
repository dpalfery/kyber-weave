using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Skeptic;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>The report puts the worst first and keeps what is not proven apart.</summary>
public sealed class SkepticReportWriterTests
{
    [Fact]
    public void TheWorstComesFirstAndOpinionsComeLast()
    {
        SkepticReport report = new(
            SkepticStatus.Complete,
            [],
            [
                new SkepticFinding(ReviewFixLevel.Minor, SkepticKind.Documents, "docs/a.md:3", "says four"),
                new SkepticFinding(ReviewFixLevel.Critical, SkepticKind.Security, "src/a.cs:9", "anyone can read it") { Proof = "no check before the read" }
            ])
        {
            Opinions = [new SkepticFinding(ReviewFixLevel.Major, SkepticKind.Bug, "src/b.cs:1", "may lose a row")],
            Dropped = ["src/c.cs:2: handled by the caller"]
        };

        string text = string.Join('\n', SkepticReportWriter.Lines(report));

        int[] order =
        [
            text.IndexOf("FINDINGS: 1 critical, 0 major, 1 minor, 0 nitpick", StringComparison.Ordinal),
            text.IndexOf("- **Critical** — security — `src/a.cs:9`: anyone can read it. Proof: no check before the read.", StringComparison.Ordinal),
            text.IndexOf("- **Minor** — documents — `docs/a.md:3`: says four.", StringComparison.Ordinal),
            text.IndexOf("OPINIONS: 1, not proven", StringComparison.Ordinal),
            text.IndexOf("- **Major** — bug — `src/b.cs:1`: may lose a row.", StringComparison.Ordinal),
            text.IndexOf("DROPPED: 1", StringComparison.Ordinal)
        ];
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);
    }

    [Fact]
    public void AnEmptyPartOfTheReportHasNoHeading()
    {
        string text = string.Join('\n', SkepticReportWriter.Lines(new SkepticReport(SkepticStatus.Complete, [], [])));

        Assert.DoesNotContain("OPINIONS", text, StringComparison.Ordinal);
        Assert.DoesNotContain("DROPPED", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ABlockedReviewReportsNothingElse()
    {
        SkepticReport report = new(SkepticStatus.Blocked, ["no test run is on record"], []);

        Assert.StartsWith("STATUS: BLOCKED", Assert.Single(SkepticReportWriter.Lines(report)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SkepticKind.Bug, "bug")]
    [InlineData(SkepticKind.Promise, "promise")]
    [InlineData(SkepticKind.Repeated, "repeated code")]
    [InlineData(SkepticKind.Clarity, "clarity")]
    public void EachKindHasItsName(SkepticKind kind, string name) => Assert.Contains(
        $"— {name} —",
        string.Join('\n', SkepticReportWriter.Lines(new SkepticReport(SkepticStatus.Complete, [], [new SkepticFinding(ReviewFixLevel.Minor, kind, "a", "b")]))),
        StringComparison.Ordinal);
}
