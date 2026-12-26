using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// States the expected session figures directly. The SQLite and in-memory stores share
/// <see cref="SessionFigureMath"/>, so comparing the two stores cannot catch an error in it.
/// </summary>
public sealed class SessionFigureMathTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 14, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ResolveTurnEntries_WithProjectedTurns_KeepsTheirPositionsAndSkipsMissingRecords()
    {
        CollectedRecord[] records = [Record("a"), Record("b")];
        StoredSessionTurn[] turns = [new("s", 4, "b"), new("s", 5, "gone"), new("s", 7, "a")];

        List<(int Position, CollectedRecord Record)> entries = SessionFigureMath.ResolveTurnEntries(turns, records);

        Assert.Equal([(4, "b"), (7, "a")], entries.Select(static entry => (entry.Position, entry.Record.RecordId)));
    }

    [Fact]
    public void ResolveTurnEntries_WithoutProjectedTurns_NumbersModelCallsByStartThenId()
    {
        CollectedRecord[] records =
        [
            Record("late") with { StartedAt = Start.AddMinutes(1) },
            Record("b"),
            Record("tool") with { Op = RecordOp.ToolInvoke },
            Record("a"),
        ];

        List<(int Position, CollectedRecord Record)> entries = SessionFigureMath.ResolveTurnEntries([], records);

        Assert.Equal([(0, "a"), (1, "b"), (2, "late")], entries.Select(static entry => (entry.Position, entry.Record.RecordId)));
    }

    [Fact]
    public void BuildTurnSummary_SumsInputClassesAndReturnsBothCosts()
    {
        CollectedRecord record = Record("a") with
        {
            StartedAt = new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.FromHours(2)),
            Model = "test-model",
            ReportedDurationMs = 250,
            Tokens =
            [
                new CollectedTokenCount(TokenClass.Input, 100),
                new CollectedTokenCount(TokenClass.CacheRead, 20),
                new CollectedTokenCount(TokenClass.CacheWrite, 3),
                new CollectedTokenCount(TokenClass.Output, 40),
                new CollectedTokenCount(TokenClass.Reasoning, 5),
            ],
            ReportedCost = new CollectedCost(0.75, "USD"),
        };

        ReadTimeTurnSummary summary = SessionFigureMath.BuildTurnSummary(
            record,
            position: 3,
            "claude-code",
            new FlatRate(input: 2, output: 10, cacheWrite: 4, cacheRead: 1),
            out CostBlock published,
            out CostBlock? harness);

        Assert.Equal((3, "a", "2026-11-14T10:00:00.0000000+00:00", "test-model"), (summary.Position, summary.SpanId, summary.TimestampUtc, summary.Model));
        Assert.Equal((123L, 100L, 20L, 3L), (summary.InputTokens, summary.FreshInputTokens, summary.CacheReadTokens, summary.CacheCreationTokens));
        Assert.Equal((40L, 5L, 250L), (summary.OutputTokens, summary.ReasoningTokens, summary.DurationMs));
        Assert.Equal((CostBasis.Harness, 0.75), (harness!.Basis, harness.Value));
        Assert.Equal([new ReadTimeModelCost("test-model", 0.75)], summary.ReportedCost!.ByModel);
        Assert.Equal((CostBasis.Published, CostStatus.Priced, 632d), (published.Basis, published.Status, published.Value));
        Assert.Equal(632d, summary.PublishedCost!.Value);
    }

    [Fact]
    public void BuildTurnSummary_WithNoTokensOrCost_ReportsThemAsNotMeasured()
    {
        ReadTimeTurnSummary summary = SessionFigureMath.BuildTurnSummary(
            Record("a"), 0, "claude-code", null, out CostBlock published, out CostBlock? harness);

        Assert.Null(summary.InputTokens);
        Assert.Null(summary.OutputTokens);
        Assert.Null(summary.DurationMs);
        Assert.Null(summary.ReportedCost);
        Assert.Null(harness);
        Assert.Equal(CostStatus.NoRate, published.Status);
        Assert.Null(published.Value);
    }

    [Theory]
    [InlineData(1500, 9L, 1500L)]
    [InlineData(-1500, 9L, 0L)]
    [InlineData(null, 9L, 9L)]
    [InlineData(null, null, null)]
    public void ComputeDurationMs_PrefersTheMeasuredSpan(int? endOffsetMs, long? reported, long? expected)
    {
        CollectedRecord record = Record("a") with
        {
            EndedAt = endOffsetMs is int offset ? Start.AddMilliseconds(offset) : null,
            ReportedDurationMs = reported,
        };

        Assert.Equal(expected, SessionFigureMath.ComputeDurationMs(record));
    }

    [Fact]
    public void AggregateCostBlocks_SumsPerModelInOrdinalOrder()
    {
        List<Problem> problems = [];
        CostBlock[] blocks =
        [
            new(CostBasis.Harness, CostStatus.Priced, 1.5, "USD", new Dictionary<string, double>(StringComparer.Ordinal) { ["b"] = 1.5 }),
            new(CostBasis.Harness, CostStatus.Priced, 0.5, "USD", new Dictionary<string, double>(StringComparer.Ordinal) { ["a"] = 0.5 }),
        ];

        ReadTimeCostSummary total = SessionFigureMath.AggregateCostBlocks(blocks, CostBasis.Published, problems);

        Assert.Equal((CostBasis.Harness, CostStatus.Priced, 2d, "USD"), (total.Basis, total.Status, total.Value, total.Currency));
        Assert.Equal([new ReadTimeModelCost("a", 0.5), new ReadTimeModelCost("b", 1.5)], total.ByModel);
        Assert.Empty(problems);
    }

    [Fact]
    public void AggregateCostBlocks_WithMixedBases_ReturnsPartialAndRecordsTheProblem()
    {
        List<Problem> problems = [];
        CostBlock[] blocks =
        [
            new(CostBasis.Harness, CostStatus.Priced, 1, "USD"),
            new(CostBasis.Published, CostStatus.Priced, 1, "USD"),
        ];

        ReadTimeCostSummary total = SessionFigureMath.AggregateCostBlocks(blocks, CostBasis.Harness, problems);

        Assert.Equal((CostBasis.Harness, CostStatus.Partial), (total.Basis, total.Status));
        Assert.Null(total.Value);
        Assert.Empty(total.ByModel);
        _ = Assert.Single(problems);
    }

    [Fact]
    public void CollectDescendantSpanIds_FollowsChildrenAndSurvivesACycle()
    {
        CollectedRecord[] records =
        [
            Record("root") with { ParentRecordId = "leaf" },
            Record("child") with { ParentRecordId = "root" },
            Record("leaf") with { ParentRecordId = "child" },
            Record("other"),
        ];

        HashSet<string> subtree = SessionFigureMath.CollectDescendantSpanIds("root", records);

        Assert.Equal(["child", "leaf", "root"], subtree.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void BuildRequestSummaries_TakesModelTimeAndPromptFromOwnedTurnsWhenTheRequestHasNone()
    {
        CollectedRecord agent = Record("req") with { Op = RecordOp.AgentInvoke };
        CollectedRecord turn = Record("turn") with
        {
            ParentRecordId = "req",
            Model = "test-model",
            StartedAt = Start.AddMinutes(1),
            Parts = [Part(ContentBucket.UserMessage, " hello ")],
        };
        CollectedRecord orphanTurn = Record("orphan-turn") with { ParentRecordId = "missing", StartedAt = Start.AddMinutes(2) };
        CollectedRecord[] records = [agent, turn, orphanTurn];

        List<ReadTimeSessionRequestSummary> requests = SessionFigureMath.BuildRequestSummaries(
            ["req", "missing", "empty"],
            records,
            records.ToDictionary(static record => record.RecordId, StringComparer.Ordinal),
            [(0, turn), (1, orphanTurn)]);

        Assert.Equal(
            [
                new ReadTimeSessionRequestSummary("req", "2026-11-14T10:00:00.0000000+00:00", 1, "test-model", "hello"),
                new ReadTimeSessionRequestSummary("missing", "2026-11-14T10:02:00.0000000+00:00", 1, null, null),
                new ReadTimeSessionRequestSummary("empty", string.Empty, 0, null, null),
            ],
            requests);
    }

    [Fact]
    public void ExtractPromptPreview_UsesTheRequestsOwnPromptPartsEvenWhenTheyHaveNoText()
    {
        CollectedRecord request = Record("req") with { Parts = [Part(ContentBucket.UserPrompt, "  ")] };
        CollectedRecord turn = Record("turn") with { Parts = [Part(ContentBucket.UserPrompt, "from the turn")] };

        Assert.Null(SessionFigureMath.ExtractPromptPreview(request, [turn]));
        Assert.Equal("from the turn", SessionFigureMath.ExtractPromptPreview(null, [turn]));
    }

    [Fact]
    public void ExtractPrompt_ReadsBucketsByPriorityAndStopsAtAPartWithoutText()
    {
        Assert.Equal(
            "prompt",
            SessionFigureMath.ExtractPrompt(
            [
                (ContentBucket.ConversationHistory, "history"),
                (ContentBucket.UserMessage, "message"),
                (ContentBucket.UserPrompt, " "),
                (ContentBucket.UserPrompt, "prompt"),
            ]));
        Assert.Null(SessionFigureMath.ExtractPrompt([(ContentBucket.UserMessage, "message"), (ContentBucket.UserPrompt, null)]));
        Assert.Null(SessionFigureMath.ExtractPrompt([(ContentBucket.SystemPrompt, "system")]));
    }

    [Fact]
    public void ExtractPrompt_TruncatesTo200CharactersWithoutSplittingASurrogatePair()
    {
        string atLimit = new('x', 200);
        string splitsPair = new string('x', 199) + "\U0001F600";

        Assert.Equal(atLimit, SessionFigureMath.ExtractPrompt([(ContentBucket.UserPrompt, atLimit + "y")]));
        Assert.Equal(new string('x', 199), SessionFigureMath.ExtractPrompt([(ContentBucket.UserPrompt, splitsPair)]));
    }

    [Theory]
    [InlineData(2, 77L)]
    [InlineData(9, null)]
    public void BuildContextBucketSummary_PairsBucketsWithTheSameTurnsReportedInput(int contextPosition, long? expectedInput)
    {
        StoredSessionContextTurn context = new(
            Position: contextPosition,
            InputTokens: 0,
            BucketedTokens: 0,
            ResidualTokens: 0,
            ResidualAttribution: "unattributed",
            BuiltinToolDefinitionTokens: 0,
            FreshInput: 0,
            Buckets: [new StoredTurnBucketTokens("user_prompt", 30)],
            ServerDefinitions: []);

        ReadTimeContextBucketSummary summary = SessionFigureMath.BuildContextBucketSummary(
            context,
            [(1, Record("a") with { ReportedInputTokens = 11 }), (2, Record("b") with { ReportedInputTokens = 77 })]);

        Assert.Equal([new ReadTimeContextBucketTokens("user_prompt", 30)], summary.Buckets);
        Assert.Equal(expectedInput, summary.ReportedInput);
    }

    private static CollectedContentPart Part(ContentBucket bucket, string text) =>
        new(0, bucket, text, null, null, null, null, null, null);

    private static CollectedRecord Record(string id) => new(
        RecordId: id,
        HarnessId: "claude-code",
        Op: RecordOp.LlmInvoke,
        Kind: RecordKind.Client,
        Name: "llm.invoke",
        StartedAt: Start,
        Status: RecordStatus.Ok,
        SessionKey: "s",
        ParentRecordId: null,
        TraceId: null,
        Model: null,
        EndedAt: null,
        ReportedDurationMs: null,
        Tokens: [],
        ReportedCost: null,
        Parts: [],
        Tool: null,
        Agent: null,
        SkillsInvoked: [],
        AgentInstanceId: null,
        ToolDefinitions: [],
        Signals: new CollectedRecordSignals(null, null, null, null));

    private sealed class FlatRate(double input, double output, double cacheWrite, double cacheRead) : IModelPricingLookup
    {
        public ModelCosts? GetModelCosts(string model) => new(input, output, cacheWrite, cacheRead, 0, 1, true);
    }
}
