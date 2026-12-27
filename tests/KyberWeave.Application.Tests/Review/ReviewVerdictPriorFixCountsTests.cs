using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Review;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review;

/// <summary>
/// Prior cycles whose findings cannot be read keep their slot as an unknown count, so they break a
/// no-progress run instead of manufacturing one, but still count toward the five-cycle cap. Every case
/// runs the verdict in memory over the shared fakes and asserts the <c>fix:</c> versus <c>open:</c>
/// lines the fix round prints for the current cycle.
/// </summary>
public sealed class ReviewVerdictPriorFixCountsTests : IDisposable
{
    private const string FixRoundCode = "KW-REVIEW-056";
    private const string Branch = "feature";
    private const string Base = "aaaaaaa";
    private const string Head = "fffffff";

    private readonly InMemoryReviewServices _services = new();
    private readonly string _repo;
    private readonly string _review;

    public ReviewVerdictPriorFixCountsTests()
    {
        _repo = Path.Combine(_services.Root, "repo");
        _services.Files.CreateDirectory(Path.Combine(_repo, ".kyber-weave"));
        _services.Files.WriteAllText(
            Path.Combine(_repo, ".kyber-weave", "kyber-weave.yml"),
            "ontology:\n  docs-root: docs\nreview:\n  policy:\n    strictness: balanced\n");
        _review = Path.Combine(_repo, ".agent_scratchpad", "task", "review");
        ScriptGitIdentity();
    }

    /// <inheritdoc />
    public void Dispose() => _services.Dispose();

    /// <summary>Three readable priors holding two findings each, with two in the current cycle, stop for no progress.</summary>
    [Fact]
    public async Task ReadablePriorsWithEqualCountsStopForNoProgress()
    {
        WriteCycle(1, "1111111", 2);
        WriteCycle(2, "2222222", 2);
        WriteCycle(3, "3333333", 2);

        ReviewVerdictResult result = await RunVerdictAsync(prior: 3, currentCount: 2);

        AssertOpens(result, "the loop stopped because 3 cycles in a row did not lower the findings to fix");
    }

    /// <summary>A first cycle whose findings are malformed JSON is unknown, so equal later counts do not halt the loop.</summary>
    [Fact]
    public async Task AFirstCycleWithMalformedFindingsDoesNotStopForNoProgress()
    {
        WriteCycle(1, "1111111", 2, malformed: true);
        WriteCycle(2, "2222222", 2);
        WriteCycle(3, "3333333", 2);

        ReviewVerdictResult result = await RunVerdictAsync(prior: 3, currentCount: 2);

        AssertFixes(result, currentCount: 2);
    }

    /// <summary>A first cycle whose findings cannot be read is unknown, so equal later counts do not halt the loop.</summary>
    [Fact]
    public async Task AFirstCycleWhoseFindingsCannotBeReadDoesNotStopForNoProgress()
    {
        WriteCycle(1, "1111111", 2, failRead: true);
        WriteCycle(2, "2222222", 2);
        WriteCycle(3, "3333333", 2);

        ReviewVerdictResult result = await RunVerdictAsync(prior: 3, currentCount: 2);

        AssertFixes(result, currentCount: 2);
    }

    /// <summary>A middle cycle whose findings are malformed JSON is unknown, so equal counts on either side do not halt the loop.</summary>
    [Fact]
    public async Task AMiddleCycleWithMalformedFindingsDoesNotStopForNoProgress()
    {
        WriteCycle(1, "1111111", 2);
        WriteCycle(2, "2222222", 2, malformed: true);
        WriteCycle(3, "3333333", 2);

        ReviewVerdictResult result = await RunVerdictAsync(prior: 3, currentCount: 2);

        AssertFixes(result, currentCount: 2);
    }

    /// <summary>A middle cycle whose findings cannot be read is unknown, so equal counts on either side do not halt the loop.</summary>
    [Fact]
    public async Task AMiddleCycleWhoseFindingsCannotBeReadDoesNotStopForNoProgress()
    {
        WriteCycle(1, "1111111", 2);
        WriteCycle(2, "2222222", 2, failRead: true);
        WriteCycle(3, "3333333", 2);

        ReviewVerdictResult result = await RunVerdictAsync(prior: 3, currentCount: 2);

        AssertFixes(result, currentCount: 2);
    }

    /// <summary>An unreadable first cycle still occupies a slot, so four priors plus the current cycle reach the cap.</summary>
    [Fact]
    public async Task AFirstCycleWithMalformedFindingsStillCountsTowardTheFiveCycleCap()
    {
        WriteCycle(1, "1111111", 1, malformed: true);
        WriteCycle(2, "2222222", 1);
        WriteCycle(3, "3333333", 1);
        WriteCycle(4, "4444444", 1);

        ReviewVerdictResult result = await RunVerdictAsync(prior: 4, currentCount: 1);

        AssertOpens(result, "the loop stopped at its 5-cycle cap");
    }

    /// <summary>An unreadable middle cycle still occupies a slot, so four priors plus the current cycle reach the cap.</summary>
    [Fact]
    public async Task AMiddleCycleWhoseFindingsCannotBeReadStillCountsTowardTheFiveCycleCap()
    {
        WriteCycle(1, "1111111", 1);
        WriteCycle(2, "2222222", 1, failRead: true);
        WriteCycle(3, "3333333", 1);
        WriteCycle(4, "4444444", 1);

        ReviewVerdictResult result = await RunVerdictAsync(prior: 4, currentCount: 1);

        AssertOpens(result, "the loop stopped at its 5-cycle cap");
    }

    private void ScriptGitIdentity()
    {
        _services.Processes
            .Script("git", new ProcessRunResult(0, Branch + "\n", false), "branch", "--show-current")
            .Script("git", new ProcessRunResult(0, Head + "\n", false), "rev-parse", "--verify", "HEAD")
            .Script("git", new ProcessRunResult(0, Base + "\n", false), "merge-base", "origin/HEAD", "HEAD");
    }

    private void WriteCycle(int number, string head, int findingCount, bool malformed = false, bool failRead = false)
    {
        string folder = Path.Combine(_review, $"cycle-{number}");
        _services.Files.CreateDirectory(folder);
        _services.Cycles.WriteIdentity(folder, new ReviewCycleIdentity(Branch, Base, head));
        _services.Processes.Script(
            "git", new ProcessRunResult(0, string.Empty, false), "merge-base", "--is-ancestor", head, "HEAD");

        string findingsPath = Path.Combine(folder, "findings.json");
        if (malformed)
        {
            _services.Files.WriteAllText(findingsPath, "{not json");
        }
        else
        {
            _services.Files.WriteAllText(
                findingsPath,
                ReviewJson.Write(new FindingsReport(
                    FindingsReport.CurrentSchema,
                    [.. Enumerable.Range(0, findingCount).Select(index => Finding($"correctness/cycle{number}-{index}"))],
                    [],
                    0)));
        }

        if (failRead)
        {
            _services.Files.FailWhen(
                operation => operation.Name == "ReadAllText" && string.Equals(operation.Path, findingsPath, StringComparison.Ordinal),
                new IOException("the findings file cannot be read"));
        }
    }

    private async Task<ReviewVerdictResult> RunVerdictAsync(int prior, int currentCount)
    {
        string currentPath = Path.Combine(_services.Root, "current-findings.json");
        _services.Files.WriteAllText(
            currentPath,
            ReviewJson.Write(new FindingsReport(
                FindingsReport.CurrentSchema,
                [.. Enumerable.Range(0, currentCount).Select(index => Finding($"correctness/current-{index}"))],
                [],
                0)));

        return await _services.Get<IReviewVerdictService>().DecideAsync(
            new ReviewVerdictRequest(
                _repo, null, null, currentPath, null, Path.Combine(_review, $"cycle-{prior}"), null,
                "origin/HEAD", null, [], [], false, true, "kyber-weave review verdict ."),
            CancellationToken.None).ConfigureAwait(false);
    }

    private static void AssertFixes(ReviewVerdictResult result, int currentCount)
    {
        Assert.False(result.Report.HasErrors);
        Assert.Equal(0, result.ExitCode);
        IReadOnlyList<string> messages = FixRoundMessages(result);
        Assert.Contains(messages, message => message.StartsWith("fix: correctness/current", StringComparison.Ordinal));
        Assert.DoesNotContain(messages, message => message.StartsWith("open: ", StringComparison.Ordinal));
        Assert.Contains(
            messages,
            message => message.Contains(
                $"fix round: {currentCount} item(s) at fix level minor; fix these, then run a verifier cycle.",
                StringComparison.Ordinal));
    }

    private static void AssertOpens(ReviewVerdictResult result, string stoppedReason)
    {
        Assert.False(result.Report.HasErrors);
        Assert.Equal(0, result.ExitCode);
        IReadOnlyList<string> messages = FixRoundMessages(result);
        Assert.Contains(messages, message => message.StartsWith("open: correctness/current", StringComparison.Ordinal));
        Assert.DoesNotContain(messages, message => message.StartsWith("fix: ", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains(stoppedReason, StringComparison.Ordinal));
    }

    private static IReadOnlyList<string> FixRoundMessages(ReviewVerdictResult result) =>
        [.. result.Report.Items.Where(diagnostic => diagnostic.Code == FixRoundCode).Select(diagnostic => diagnostic.Message)];

    private static ReviewFinding Finding(string id) =>
        new(
            id,
            "correctness",
            ReviewSeverity.Major,
            9,
            "src/Foo.cs",
            12,
            "if (i < count)",
            "The loop bound excludes the final element.",
            "src/Foo.cs:12",
            "The last element is never processed.",
            "Use <= or count + 1.",
            Kind: FindingKind.Defect,
            Basis: "AC-2: every element is processed.");
}
