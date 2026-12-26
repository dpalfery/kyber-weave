using System.Text.Json;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Arbiter.Hooks.Adapters;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Tests.Corpus;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// Contract for task 12.5: the Cursor harness adapter. Covers the dispatch
/// gate on <c>preToolUse</c> with <c>tool_name == "Task"</c>, the prompt from
/// <c>tool_input.prompt</c> and the undocumented target from
/// <c>tool_input.subagent_type</c> (absent means the target fact is absent and
/// the rules answer <c>undecidable</c>), pairing by <c>tool_use_id</c>, the
/// always-answer shapes (<c>permission</c> deny with <c>agent_message</c> and
/// <c>user_message</c>, <c>allow</c>, <c>allow</c> with the complete
/// <c>updated_input</c>, post-dispatch <c>additional_context</c> or
/// <c>{}</c>), and the fail-closed deny shape.
/// Fixture payloads live under <c>Fixtures/arbiter-hooks/cursor/</c>, built
/// from [F6] of the task packet.
/// RED: <c>CursorHookAdapter</c> does not exist yet.
/// </summary>
public sealed class CursorHookAdapterTests
{
    private static KyberWeaveConfig EnabledConfig() =>
        new() { Arbiter = new ArbiterConfig { Enabled = true } };

    private static string Fixture(string name) =>
        EmbeddedFixtureText.Read(typeof(CursorHookAdapterTests).Assembly, $"arbiter-hooks/cursor/{name}");

    private static Task<(int Exit, string Stdout, string Log)> Run(
        string stdin,
        string? caller,
        IHookDecisionEngine engine,
        Func<string, KyberWeaveConfig>? loader = null) =>
        HarnessHookRun.RunAsync(CursorHookAdapter.Token, ArbiterTestServices.Registry(engine), caller, stdin, loader);

    [Fact]
    public async Task PreDispatch_Deny_WritesDenyShape()
    {
        const string envelope =
            "STATUS: ARBITER_ESCALATION\nTRIGGER: delegate\nANSWER: adds-work (step 0)";
        ScriptedHookDecisionEngine engine = new() { PreResult = new HookOutcome(HookOutcomeKind.Deny, envelope) };

        (int exit, string stdout, _) = await Run(Fixture("pre-task-dispatch.json"), null, engine);

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("deny", doc.RootElement.GetProperty("permission").GetString());
        Assert.Equal(envelope, doc.RootElement.GetProperty("agent_message").GetString());
        Assert.Equal("STATUS: ARBITER_ESCALATION", doc.RootElement.GetProperty("user_message").GetString());
    }

    [Fact]
    public async Task PreDispatch_Allow_SpecialistTarget_StripsCompleteInput()
    {
        (int exit, string stdout, _) = await Run(Fixture("pre-task-dispatch.json"), null, new ScriptedHookDecisionEngine());

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("allow", doc.RootElement.GetProperty("permission").GetString());

        // updated_input is the complete tool_input: every original field survives.
        JsonElement updated = doc.RootElement.GetProperty("updated_input");
        Assert.Equal("dev-medium", updated.GetProperty("subagent_type").GetString());
        Assert.Equal("Implement T12.5", updated.GetProperty("description").GetString());
        string prompt = updated.GetProperty("prompt").GetString() ?? string.Empty;
        Assert.Equal("Implement the adapter.", prompt);
        Assert.DoesNotContain("KYBER-ARBITER", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("PLAN_FILE", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreDispatch_Allow_NonSpecialistTarget_WritesAllowOnly()
    {
        string stdin = Fixture("pre-task-dispatch.json").Replace(
            "\"subagent_type\": \"dev-medium\"", "\"subagent_type\": \"docs-dev\"", StringComparison.Ordinal);

        (int exit, string stdout, _) = await Run(stdin, null, new ScriptedHookDecisionEngine());

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("allow", doc.RootElement.GetProperty("permission").GetString());
        Assert.False(doc.RootElement.TryGetProperty("updated_input", out _));
    }

    [Fact]
    public async Task PreDispatch_AllowWithRewrite_WritesRewrittenInput()
    {
        const string rewritten = """{"prompt":"Hello.","subagent_type":"dev-medium"}""";
        ScriptedHookDecisionEngine engine = new()
        {
            PreResult = new HookOutcome(HookOutcomeKind.AllowWithRewrite, RewrittenInputJson: rewritten),
        };

        (int exit, string stdout, _) = await Run(Fixture("pre-task-dispatch.json"), null, engine);

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("allow", doc.RootElement.GetProperty("permission").GetString());
        Assert.Equal("Hello.", doc.RootElement.GetProperty("updated_input").GetProperty("prompt").GetString());
    }

    [Fact]
    public async Task PreDispatch_TargetAndPrompt_ComeFromSubagentTypeAndPrompt()
    {
        ScriptedHookDecisionEngine engine = new();

        (int exit, _, _) = await Run(Fixture("pre-task-dispatch.json"), null, engine);

        Assert.Equal(0, exit);
        Assert.Equal("dev-medium", engine.SeenPreTarget);
        Assert.StartsWith("KYBER-ARBITER: true", engine.SeenPrePrompt, StringComparison.Ordinal);
        Assert.Contains("Implement the adapter.", engine.SeenPrePrompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreDispatch_MissingTarget_CallsEngineWithAbsentTarget()
    {
        const string envelope =
            "STATUS: ARBITER_ESCALATION\nTRIGGER: delegate\nANSWER: undecidable (step 0)";
        ScriptedHookDecisionEngine engine = new() { PreResult = new HookOutcome(HookOutcomeKind.Deny, envelope) };
        int loads = 0;
        HookCommand command = ArbiterTestServices.Command(
            ArbiterTestServices.Registry(engine),
            (string repoRoot) => { loads++; return EnabledConfig(); },
            () => "decision-test-1");
        using StringWriter stdout = new();
        using StringWriter log = new();

        // The target fact is absent, so the rules answer undecidable (escalated
        // here): the event is classified, not pass-through.
        int exit = await command.RunAsync(CursorHookAdapter.Token, null, Fixture("pre-task-no-target.json"), stdout, log);

        Assert.Equal(0, exit);
        Assert.Equal(1, loads);
        Assert.Null(engine.SeenPreTarget);
        Assert.StartsWith("KYBER-ARBITER: true", engine.SeenPrePrompt, StringComparison.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
        Assert.Equal("deny", doc.RootElement.GetProperty("permission").GetString());
        Assert.Equal(envelope, doc.RootElement.GetProperty("agent_message").GetString());
        Assert.Equal("STATUS: ARBITER_ESCALATION", doc.RootElement.GetProperty("user_message").GetString());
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

        int exit = await command.RunAsync(CursorHookAdapter.Token, null, Fixture("pre-non-dispatch.json"), stdout, log);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(0, loads);
        Assert.Null(engine.SeenPreTarget);
    }

    [Fact]
    public async Task PreDispatch_LowercaseTaskTool_PassesThroughWithoutLoadingConfig()
    {
        int loads = 0;
        ScriptedHookDecisionEngine engine = new();
        string stdin = Fixture("pre-task-dispatch.json").Replace(
            "\"tool_name\": \"Task\"", "\"tool_name\": \"task\"", StringComparison.Ordinal);
        HookCommand command = ArbiterTestServices.Command(
            ArbiterTestServices.Registry(engine),
            (string repoRoot) => { loads++; return EnabledConfig(); },
            () => "decision-test-1");
        using StringWriter stdout = new();
        using StringWriter log = new();

        // The dispatch tool matches exactly: lowercase "task" is not a dispatch.
        int exit = await command.RunAsync(CursorHookAdapter.Token, null, stdin, stdout, log);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(0, loads);
    }

    [Fact]
    public async Task PostDispatch_Block_WritesAdditionalContext()
    {
        const string note =
            "STATUS: ARBITER_ESCALATION\nTRIGGER: delegate.returned\nANSWER: adds-work (step 0)";
        ScriptedHookDecisionEngine engine = new() { PostResult = new HookOutcome(HookOutcomeKind.PostBlock, note) };

        (int exit, string stdout, _) = await Run(Fixture("post-task-completed.json"), null, engine);

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal(note, doc.RootElement.GetProperty("additional_context").GetString());
    }

    [Fact]
    public async Task PostDispatch_Deny_AlsoWritesAdditionalContext()
    {
        const string note =
            "STATUS: ARBITER_ESCALATION\nTRIGGER: delegate.returned\nANSWER: adds-work (step 0)";
        ScriptedHookDecisionEngine engine = new() { PostResult = new HookOutcome(HookOutcomeKind.Deny, note) };

        (int exit, string stdout, _) = await Run(Fixture("post-task-completed.json"), null, engine);

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal(note, doc.RootElement.GetProperty("additional_context").GetString());
    }

    [Fact]
    public async Task PostDispatch_Allow_WritesEmptyObject()
    {
        (int exit, string stdout, _) = await Run(Fixture("post-task-completed.json"), null, new ScriptedHookDecisionEngine());

        Assert.Equal(0, exit);
        Assert.Equal("{}", stdout);
    }

    [Fact]
    public async Task PostDispatch_AnExplicitNullToolOutput_AllowsRatherThanScanningTheWordNull()
    {
        // An explicit `"tool_output": null` is not the four-letter string "null". Reading
        // it through GetRawText() handed the engine that literal and nothing else, so the
        // post-dispatch scan judged an absent result by its own spelling.
        ScriptedHookDecisionEngine engine = new();

        (int exit, string stdout, string log) = await Run(
            """
            {"hook_event_name":"postToolUse","tool_name":"Task","tool_use_id":"toolu-cursor-post-1",
             "tool_input":{"prompt":"Implement the adapter.","subagent_type":"dev-medium"},
             "tool_output":null}
            """,
            null,
            engine);

        // ADR 0072: a fault the host cannot decide on allows, with the code in the log.
        HarnessHookRun.AssertFaultAllowedAndLogged((exit, stdout, log));
        Assert.Contains("carries a null tool_output", log, StringComparison.Ordinal);
        Assert.NotEqual("null", engine.SeenPostOutput);
    }

    [Fact]
    public async Task Pairing_PreAndPost_UseToolUseId()
    {
        ScriptedContextualHookDecisionEngine engine = new();

        (int preExit, _, _) = await Run(Fixture("pre-task-dispatch.json"), null, engine);
        (int postExit, _, _) = await Run(Fixture("post-task-completed.json"), null, engine);

        Assert.Equal(0, preExit);
        Assert.Equal(0, postExit);
        Assert.Equal("toolu-cursor-dispatch-1", engine.SeenPreToolCallId);
        Assert.Equal("toolu-cursor-post-1", engine.SeenPostToolCallId);
        Assert.Equal("conv-cursor-1", engine.SeenPreSessionId);
        Assert.Equal("conv-cursor-4", engine.SeenPostSessionId);
        Assert.Equal(1, engine.PostCalls);
    }

    [Fact]
    public async Task InternalError_AllowsAndLogs()
    {
        ScriptedHookDecisionEngine engine = new() { ThrowOnPre = true };

        // ADR 0072: a fault the host cannot decide on allows, with the code in the log.
        HarnessHookRun.AssertFaultAllowedAndLogged(await Run(Fixture("pre-task-dispatch.json"), null, engine));
    }

    [Fact]
    public void Adapters_AreRegisteredForCursorToken()
    {
        ScriptedHookDecisionEngine engine = new();
        HarnessAdapterRegistry registry = ArbiterTestServices.Registry(engine);

        Assert.True(registry.TryGet(CursorHookAdapter.Token, out IHarnessHookAdapter? adapter));
        Assert.IsType<CursorHookAdapter>(adapter);
    }
}
