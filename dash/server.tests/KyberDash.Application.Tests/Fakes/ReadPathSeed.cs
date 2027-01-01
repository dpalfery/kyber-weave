using KyberDash.Data.Collector;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>Seeds a store with turns at fixed times and builds the services that read them back.</summary>
public static class ReadPathSeed
{
    /// <summary>Start time of the turn at minute zero.</summary>
    public static readonly DateTimeOffset TurnBase = new(2026, 11, 19, 10, 0, 0, TimeSpan.Zero);

    /// <summary>Builds a model turn record.</summary>
    /// <returns>The record.</returns>
    public static CollectedRecord Turn(
        string spanId,
        string sessionKey,
        int minuteOffset,
        long inputTokens = 0,
        long cacheRead = 0,
        long outputTokens = 0,
        string? model = "claude-sonnet-4-6",
        double? reportedCostUsd = null,
        IReadOnlyList<CollectedContentPart>? parts = null,
        long? declaredContextWindow = null,
        string harnessId = "claude-code",
        IReadOnlyList<CollectedTokenCount>? tokenCounts = null,
        long? reportedInputTokens = null,
        long? reportedOutputTokens = null,
        long cacheCreation = 0)
    {
        // An explicit tokenCounts list overrides the default per-class rows, so a test can seed
        // a token-less turn (no rows at all) or an exact class breakdown; the reported totals
        // then default to absent instead of the derived checksum.
        List<CollectedTokenCount> tokens = tokenCounts is null
            ?
            [
                new CollectedTokenCount(TokenClass.Input, inputTokens),
                new CollectedTokenCount(TokenClass.CacheRead, cacheRead),
                new CollectedTokenCount(TokenClass.CacheWrite, cacheCreation),
                new CollectedTokenCount(TokenClass.Output, outputTokens),
            ]
            : [.. tokenCounts];

        return new CollectedRecord(
            RecordId: spanId,
            HarnessId: harnessId,
            Op: RecordOp.LlmInvoke,
            Kind: RecordKind.Client,
            Name: "chat.turn",
            StartedAt: TurnBase.AddMinutes(minuteOffset),
            Status: RecordStatus.Ok,
            SessionKey: sessionKey,
            ParentRecordId: null,
            TraceId: null,
            Model: model,
            EndedAt: null,
            ReportedDurationMs: 1_000,
            Tokens: tokens,
            ReportedCost: reportedCostUsd.HasValue
                ? new CollectedCost(reportedCostUsd.Value, "USD")
                : null,
            Parts: parts ?? [],
            Tool: null,
            Agent: null,
            SkillsInvoked: [],
            AgentInstanceId: null,
            ToolDefinitions: [],
            Signals: new CollectedRecordSignals(ErrorMessage: null, EditFailures: null, CorrectionRule: null, DeclaredContextWindow: declaredContextWindow),
            ReportedInputTokens: reportedInputTokens ?? (tokenCounts is null ? inputTokens + cacheRead : null),
            ReportedOutputTokens: reportedOutputTokens ?? (tokenCounts is null ? outputTokens : null));
    }

    /// <summary>Builds the projection service over one store.</summary>
    /// <param name="store">Store to read and write.</param>
    /// <param name="pricing">Pricing source.</param>
    /// <returns>The service.</returns>
    public static CanonProjectionService CreateProjection(InMemoryRelationalStore store, FakePricingRepository pricing) =>
        new(
            store,
            store,
            store,
            new CanonSessionProjectorEngine(store, store, store, pricing, new FakeTextTokenizer(), store),
            new CanonRollupsEngine(store, store, store, pricing));

    /// <summary>Builds an engine over one store whose clock reads two hours after <see cref="TurnBase"/>.</summary>
    /// <param name="store">Store to read and write.</param>
    /// <param name="pricing">Pricing source.</param>
    /// <returns>The engine.</returns>
    public static KyberBridgeEngine CreateBridge(InMemoryRelationalStore store, FakePricingRepository pricing) =>
        new(
            store,
            store,
            store,
            pricing,
            new CanonSessionProjectorEngine(store, store, store, pricing, new FakeTextTokenizer(), store),
            new CanonRollupsEngine(store, store, store, pricing),
            clock: () => TurnBase.AddHours(2),
            instanceId: "test-instance");
}
