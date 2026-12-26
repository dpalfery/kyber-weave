using System.Text.Json;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Arbiter.Hooks.Adapters;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Tests.Corpus;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// Contract for task 12.3: the Codex harness adapter. Covers the dispatch
/// matcher <c>^(Agent|(.*[._:/])?spawn_agent)$</c> with the target from
/// <c>tool_input.agent_type</c> and the prompt from <c>tool_input.message</c>,
/// the <c>PreToolUse</c> deny/strip/pass shapes, the <c>PostToolUse</c>
/// <c>additionalContext</c> shape (never <c>decision: block</c>), pairing by
/// <c>tool_use_id</c>, and the fail-closed deny shape.
/// Fixture payloads live under <c>Fixtures/arbiter-hooks/codex/</c>, built
/// from [F7] of the task packet.
/// RED: <c>CodexHookAdapter</c> does not exist yet.
/// </summary>
public sealed class CodexHookAdapterTests
{
    private static KyberWeaveConfig EnabledConfig() =>
        new() { Arbiter = new ArbiterConfig { Enabled = true } };

    private static string Fixture(string name) =>
        EmbeddedFixtureText.Read(typeof(CodexHookAdapterTests).Assembly, $"arbiter-hooks/codex/{name}");

    private static Task<(int Exit, string Stdout, string Log)> Run(
        string stdin,
        string? caller,
        IHookDecisionEngine engine,
        Func<string, KyberWeaveConfig>? loader = null) =>
        HarnessHookRun.RunAsync(CodexHookAdapter.Token, ArbiterTestServices.Registry(engine), caller, stdin, loader);

    [Fact]
    public async Task PreDispatch_Deny_WritesDenyShape()
    {
        const string envelope =
            "STATUS: ARBITER_ESCALATION\nTRIGGER: delegate\nANSWER: adds-work (step 0)";
        ScriptedHookDecisionEngine engine = new() { PreResult = new HookOutcome(HookOutcomeKind.Deny, envelope) };

        (int exit, string stdout, _) = await Run(Fixture("pre-spawn-dispatch.json"), null, engine);

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        JsonElement output = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("PreToolUse", output.GetProperty("hookEventName").GetString());
        Assert.Equal("deny", output.GetProperty("permissionDecision").GetString());
        Assert.Equal(envelope, output.GetProperty("permissionDecisionReason").GetString());
    }

    [Fact]
    public async Task PreDispatch_Allow_SpecialistTarget_StripsCompleteInput()
    {
        (int exit, string stdout, _) = await Run(Fixture("pre-spawn-dispatch.json"), null, new ScriptedHookDecisionEngine());

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        JsonElement output = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("PreToolUse", output.GetProperty("hookEventName").GetString());
        Assert.Equal("allow", output.GetProperty("permissionDecision").GetString());

        // updatedInput is the complete tool_input: every original field survives.
        JsonElement updated = output.GetProperty("updatedInput");
        Assert.Equal("dev-medium", updated.GetProperty("agent_type").GetString());
        Assert.Equal("Implement T12.3", updated.GetProperty("task_name").GetString());
        string message = updated.GetProperty("message").GetString() ?? string.Empty;
        Assert.Equal("Implement the adapter.", message);
        Assert.DoesNotContain("KYBER-ARBITER", message, StringComparison.Ordinal);
        Assert.DoesNotContain("PLAN_FILE", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreDispatch_Allow_NonSpecialistTarget_WritesNothing()
    {
        string stdin = Fixture("pre-spawn-dispatch.json").Replace(
            "\"agent_type\": \"dev-medium\"", "\"agent_type\": \"docs-dev\"", StringComparison.Ordinal);

        (int exit, string stdout, _) = await Run(stdin, null, new ScriptedHookDecisionEngine());

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout);
    }

    [Fact]
    public async Task PreDispatch_AgentAlias_TreatedAsDispatch()
    {
        (int exit, string stdout, _) = await Run(Fixture("pre-agent-alias.json"), null, new ScriptedHookDecisionEngine());

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        JsonElement output = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("allow", output.GetProperty("permissionDecision").GetString());
        string message = output.GetProperty("updatedInput").GetProperty("message").GetString() ?? string.Empty;
        Assert.Equal("Implement the adapter.", message);
    }

    [Fact]
    public async Task PreDispatch_PrefixedSpawnAgent_TreatedAsDispatch()
    {
        const string envelope =
            "STATUS: ARBITER_ESCALATION\nTRIGGER: delegate\nANSWER: adds-work (step 0)";
        ScriptedHookDecisionEngine engine = new() { PreResult = new HookOutcome(HookOutcomeKind.Deny, envelope) };
        string stdin = Fixture("pre-spawn-dispatch.json").Replace(
            "\"tool_name\": \"spawn_agent\"", "\"tool_name\": \"my-ns/spawn_agent\"", StringComparison.Ordinal);

        (int exit, string stdout, _) = await Run(stdin, null, engine);

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("deny", doc.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecision").GetString());
    }

    [Fact]
    public async Task PreDispatch_TargetAndPrompt_ComeFromAgentTypeAndMessage()
    {
        ScriptedHookDecisionEngine engine = new();

        (int exit, _, _) = await Run(Fixture("pre-spawn-dispatch.json"), null, engine);

        Assert.Equal(0, exit);
        Assert.Equal("dev-medium", engine.SeenPreTarget);
        Assert.StartsWith("KYBER-ARBITER: true", engine.SeenPrePrompt, StringComparison.Ordinal);
        Assert.Contains("Implement the adapter.", engine.SeenPrePrompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreDispatch_NonDispatchTool_PassesThroughWithoutLoadingConfig()
    {
        int loads = 0;
        ScriptedHookDecisionEngine engine = new();
        HookCommand command = ArbiterTestServices.Command(
            ArbiterTestServices.Registry(engine),
            (string repoRoot) => { loads++; return EnabledConfig(); },
            () => "decision-test-1");
        using StringWriter stdout = new();
        using StringWriter log = new();

        int exit = await command.RunAsync(CodexHookAdapter.Token, null, Fixture("pre-non-dispatch.json"), stdout, log);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(0, loads);
        Assert.Null(engine.SeenPreTarget);
    }

    [Fact]
    public async Task PreDispatch_NoTarget_PassesThroughWithoutLoadingConfig()
    {
        int loads = 0;
        ScriptedHookDecisionEngine engine = new();
        HookCommand command = ArbiterTestServices.Command(
            ArbiterTestServices.Registry(engine),
            (string repoRoot) => { loads++; return EnabledConfig(); },
            () => "decision-test-1");
        using StringWriter stdout = new();
        using StringWriter log = new();

        int exit = await command.RunAsync(CodexHookAdapter.Token, null, Fixture("pre-spawn-no-target.json"), stdout, log);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(0, loads);
    }

    [Fact]
    public async Task PostDispatch_Block_WritesAdditionalContextNeverTopLevelBlock()
    {
        const string note =
            "STATUS: ARBITER_ESCALATION\nTRIGGER: delegate.returned\nANSWER: adds-work (step 0)";
        ScriptedHookDecisionEngine engine = new() { PostResult = new HookOutcome(HookOutcomeKind.PostBlock, note) };

        (int exit, string stdout, _) = await Run(Fixture("post-spawn-completed.json"), null, engine);

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.False(doc.RootElement.TryGetProperty("decision", out _));
        JsonElement output = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("PostToolUse", output.GetProperty("hookEventName").GetString());
        Assert.Equal(note, output.GetProperty("additionalContext").GetString());
    }

    [Fact]
    public async Task PostDispatch_Deny_AlsoWritesAdditionalContext()
    {
        const string note =
            "STATUS: ARBITER_ESCALATION\nTRIGGER: delegate.returned\nANSWER: adds-work (step 0)";
        ScriptedHookDecisionEngine engine = new() { PostResult = new HookOutcome(HookOutcomeKind.Deny, note) };

        (int exit, string stdout, _) = await Run(Fixture("post-spawn-completed.json"), null, engine);

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.False(doc.RootElement.TryGetProperty("decision", out _));
        Assert.Equal(note, doc.RootElement.GetProperty("hookSpecificOutput").GetProperty("additionalContext").GetString());
    }

    [Fact]
    public async Task PostDispatch_Allow_WritesNothing()
    {
        (int exit, string stdout, _) = await Run(Fixture("post-spawn-completed.json"), null, new ScriptedHookDecisionEngine());

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout);
    }

    [Fact]
    public async Task Pairing_PreAndPost_UseToolUseId()
    {
        ScriptedContextualHookDecisionEngine engine = new();

        (int preExit, _, _) = await Run(Fixture("pre-spawn-dispatch.json"), null, engine);
        (int postExit, _, _) = await Run(Fixture("post-spawn-completed.json"), null, engine);

        Assert.Equal(0, preExit);
        Assert.Equal(0, postExit);
        Assert.Equal("toolu-codex-dispatch-1", engine.SeenPreToolCallId);
        Assert.Equal("toolu-codex-post-1", engine.SeenPostToolCallId);
        Assert.Equal("sess-codex-1", engine.SeenPreSessionId);
        Assert.Equal(1, engine.PostCalls);
    }

    [Fact]
    public async Task InternalError_AllowsAndLogs()
    {
        ScriptedHookDecisionEngine engine = new() { ThrowOnPre = true };

        // ADR 0072: a fault the host cannot decide on allows, with the code in the log.
        HarnessHookRun.AssertFaultAllowedAndLogged(await Run(Fixture("pre-spawn-dispatch.json"), null, engine));
    }

    [Fact]
    public void Adapters_AreRegisteredForCodexToken()
    {
        ScriptedHookDecisionEngine engine = new();
        HarnessAdapterRegistry registry = ArbiterTestServices.Registry(engine);

        Assert.True(registry.TryGet(CodexHookAdapter.Token, out IHarnessHookAdapter? adapter));
        Assert.IsType<CodexHookAdapter>(adapter);
    }
}
