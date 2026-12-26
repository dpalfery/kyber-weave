using KyberWeave.Contracts.Repositories;
using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Arbiter.Hooks.Adapters;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Arbiter.ModelTargets;
using KyberWeave.Core.Arbiter.Providers;
using KyberWeave.Core.Arbiter.Rules;
using KyberWeave.Core.Configuration;
using KyberWeave.Tests.Fakes;
using Xunit;
using KyberWeave.Tests.Corpus;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// Contract for task 2.7 (RED): delivering the resolved model token to a Claude sub-agent dispatch,
/// as seen by the hook decision engine. Claude's <c>PreToolUse</c> hook takes an <c>updatedInput</c>
/// that replaces the whole tool input (<c>https://code.claude.com/docs/en/hooks</c>), and the Agent
/// tool's <c>model</c> parameter takes an alias: sonnet, opus, haiku or fable
/// (<c>https://code.claude.com/docs/en/sub-agents</c>).
/// RED: <see cref="HookOutcome.ModelToken"/> is never set on an allow, and
/// <c>IContextualHookDecisionEngine.DecidePreDispatch</c> takes no <c>dispatchModel</c> yet.
/// </summary>
/// <remarks>
/// The engine is driven end to end with a fake provider and a plan stub, against a temp repository
/// that holds a model-targets table, so the delivered token is the one the resolver produced.
/// </remarks>
public sealed class ArbiterModelDeliveryTests : IDisposable
{
    private const string Prompt = "KYBER-ARBITER: true\nPLAN_FILE: docs/plans/x.md\nTASK: T2\n\nImplement T2.";
    private const string DifficultyRule = "KW-ARB-DIFFICULTY-001";
    private const string ScopeRule = "KW-ARB-SCOPE-002";
    private const string ModelTrigger = "delegate.model";

    private readonly InMemoryArbiterHost _host = InMemoryArbiterHost.Create();

    public void Dispose() => _host.Dispose();

    private string ArbiterDirectory => _host.ArbiterDirectory;

    private ArbiterHookDecisionEngine Engine(IArbiterProvider provider) => _host.Engine(
        providerFactory: _ => provider,
        planReaderFactory: _ => new RecordedTaskPlan("hard"),
        homeDirectory: () => _host.RepoRoot);

    private async Task<HookOutcome> Decide(IArbiterProvider provider, string mode, string? dispatchModel = null) =>
        await Engine(provider).DecidePreDispatchAsync(
            "claude",
            "conductor",
            "dev-medium",
            Prompt,
            ClaudeModelTargeting.Config(ClaudeModelTargeting.Section(mode)),
            ClaudeModelTargeting.Context(_host),
            toolCallId: "tool-27",
            sessionId: "s1",
            dispatchModel: dispatchModel);

    private ArbiterDecisionRecord DelegateModelRecord() =>
        Assert.Single(_host.Decisions, record => record.Trigger == ModelTrigger);

    [Fact]
    public async Task EnforceWithADeliveringResolver_CarriesTheResolvedTokenOnAllow()
    {
        ClaudeModelTargeting.WriteTable(_host);

        HookOutcome outcome = await Decide(
            new FakeArbiterProvider
            {
                Answers = { [ScopeRule] = "within-task", [DifficultyRule] = "hard" },
                Scores = { [DifficultyRule] = new([0.05, 0.05, 0.9], 0.9, 0.8) },
            },
            "enforce");

        Assert.Equal(HookOutcomeKind.Allow, outcome.Kind);
        Assert.Equal("opus", outcome.ModelToken);
    }

    [Fact]
    public async Task CallerNamedModel_IsHandedToTheDecisionAsDispatchModel_AndTheTokenIsNotDelivered()
    {
        ClaudeModelTargeting.WriteTable(_host);

        HookOutcome outcome = await Decide(
            new FakeArbiterProvider
            {
                Answers = { [ScopeRule] = "within-task", [DifficultyRule] = "hard" },
                Scores = { [DifficultyRule] = new([0.05, 0.05, 0.9], 0.9, 0.8) },
            },
            "enforce",
            dispatchModel: "claude-opus-5-5");

        Assert.Null(outcome.ModelToken);
        ArbiterModelBlock block = Assert.IsType<ArbiterModelBlock>(DelegateModelRecord().Model);
        Assert.False(block.Delivered);
        Assert.Equal("caller-named-model", block.Reason);
    }

    [Fact]
    public async Task ModeShadow_HookOutcomeCarriesNoToken_ButTheDecisionStillHoldsTheModelBlock()
    {
        ClaudeModelTargeting.WriteTable(_host);

        HookOutcome outcome = await Decide(
            new FakeArbiterProvider
            {
                Answers = { [ScopeRule] = "within-task", [DifficultyRule] = "hard" },
                Scores = { [DifficultyRule] = new([0.05, 0.05, 0.9], 0.9, 0.8) },
            },
            "shadow");

        Assert.Equal(HookOutcomeKind.Allow, outcome.Kind);
        Assert.Null(outcome.Reason);
        Assert.Null(outcome.ModelToken);
        ArbiterModelBlock block = Assert.IsType<ArbiterModelBlock>(DelegateModelRecord().Model);
        Assert.False(block.Delivered);
        Assert.Equal("shadow", block.Reason);
    }

    // Delivered truthfulness: the decision says delivered only for a token the adapter writes.

    [Fact]
    public async Task ATokenTheHarnessDoesNotAccept_IsNotRecordedDelivered()
    {
        // t-deep is not an alias the Agent tool accepts, so no adapter writes it. The decision must not claim it was delivered.
        ClaudeModelTargeting.WriteTable(_host, "t-deep");

        HookOutcome outcome = await Decide(
            new FakeArbiterProvider
            {
                Answers = { [ScopeRule] = "within-task", [DifficultyRule] = "hard" },
                Scores = { [DifficultyRule] = new([0.05, 0.05, 0.9], 0.9, 0.8) },
            },
            "enforce");

        Assert.Null(outcome.ModelToken);
        ArbiterModelBlock block = Assert.IsType<ArbiterModelBlock>(DelegateModelRecord().Model);
        Assert.False(block.Delivered);
        Assert.Equal("token-not-accepted", block.Reason);
    }

    [Fact]
    public async Task AnAcceptedAlias_UnderEnforce_IsRecordedDelivered()
    {
        ClaudeModelTargeting.WriteTable(_host, "haiku");

        HookOutcome outcome = await Decide(
            new FakeArbiterProvider
            {
                Answers = { [ScopeRule] = "within-task", [DifficultyRule] = "hard" },
                Scores = { [DifficultyRule] = new([0.05, 0.05, 0.9], 0.9, 0.8) },
            },
            "enforce");

        Assert.Equal("haiku", outcome.ModelToken);
        ArbiterModelBlock block = Assert.IsType<ArbiterModelBlock>(DelegateModelRecord().Model);
        Assert.True(block.Delivered);
        Assert.Null(block.Reason);
    }

    [Fact]
    public async Task AWriteThatFails_ThroughTheClaudeAdapter_IsNotRecordedDelivered()
    {
        // The engine decides before the adapter writes. When the adapter's write fails the dispatch runs without
        // the model, so the decision must not say the model was delivered.
        ClaudeModelTargeting.WriteTable(_host, "haiku");
        ClaudeHookAdapter adapter = new(Engine(
            new FakeArbiterProvider
            {
                Answers = { [ScopeRule] = "within-task", [DifficultyRule] = "hard" },
                Scores = { [DifficultyRule] = new([0.05, 0.05, 0.9], 0.9, 0.8) },
            }))
        {
            ModelWriteFault = new IOException("write refused"),
        };
        string raw = AgentDispatchPayload();
        using JsonDocument doc = JsonDocument.Parse(raw);

        _ = await adapter.HandleAsync(doc.RootElement, raw, "conductor", ClaudeModelTargeting.Config(ClaudeModelTargeting.Section("enforce")), ClaudeModelTargeting.Context(_host));

        ArbiterModelBlock block = Assert.IsType<ArbiterModelBlock>(DelegateModelRecord().Model);
        Assert.False(block.Delivered);
    }

    private static string AgentDispatchPayload()
    {
        JsonNode root = JsonNode.Parse(EmbeddedFixtureText.Read(
            typeof(ArbiterModelDeliveryTests).Assembly,
            "arbiter-hooks/claude/pre-agent-dispatch.json"))
            ?? throw new InvalidOperationException("The shipped Claude fixture is not a JSON document.");
        root["tool_input"] = new JsonObject
        {
            ["subagent_type"] = "dev-medium",
            ["prompt"] = Prompt,
            ["description"] = "Implement T2",
        };
        return root.ToJsonString();
    }
}
