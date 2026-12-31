using System.Text.Json;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Arbiter.Hooks.Adapters;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// The exact text each harness adapter answers with, byte for byte. The adapter tests read the answers as JSON, so a
/// changed property order or escaping would pass them; a harness reads the text itself.
/// </summary>
public sealed class HookAnswerDocumentTests
{
    private const string Reason = "Stop \"it\" — <now>";

    private const string Rewritten = """{"z":1,"prompt":"Rewritten.","message":"Rewritten."}""";

    private const string PromptInput = """{"note":"keep","subagent_type":"dev-medium","agentName":"dev-medium","prompt":"Go.","z":1}""";

    private const string CodexInput = """{"note":"keep","agent_type":"dev-medium","message":"Go.","z":1}""";

    private const string DevinInput = """{"note":"keep","profile":"dev-medium","prompt":"Go.","z":1}""";

    private const string CliInput = """{"note":"keep","agent_type":"dev-medium","prompt":"Go.","z":1}""";

    private const string EscapedReason = """Stop \u0022it\u0022 \u2014 \u003Cnow\u003E""";

    private const string NestedDeny =
        $$$"""{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"deny","permissionDecisionReason":"{{{EscapedReason}}}"}}""";

    private const string FlatDeny = $$"""{"permissionDecision":"deny","permissionDecisionReason":"{{EscapedReason}}"}""";

    private const string Block = $$"""{"decision":"block","reason":"{{EscapedReason}}"}""";

    private const string NestedPostNote =
        $$$"""{"hookSpecificOutput":{"hookEventName":"PostToolUse","additionalContext":"{{{EscapedReason}}}"}}""";

    private const string NestedAllowStart =
        """{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"allow","updatedInput":""";

    private const string NestedNoteStart =
        $$$"""{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"allow","permissionDecisionReason":"{{{EscapedReason}}}""";

    private const string CursorNoteStart =
        $$"""{"permission":"allow","agent_message":"{{EscapedReason}}","user_message":"{{EscapedReason}}""";

    private const string InsertedText = """\u003Ctask\u003Epacket\u003C/task\u003E\n\nKYBER-ARBITER: true\n\nGo.""";

    private const string InsertedPromptInput =
        $$"""{"note":"keep","subagent_type":"dev-medium","agentName":"dev-medium","prompt":"{{InsertedText}}","z":1}""";

    private const string InsertedCodexInput =
        $$"""{"note":"keep","agent_type":"dev-medium","message":"{{InsertedText}}","z":1}""";

    private const string InsertedCliInput =
        $$"""{"note":"keep","agent_type":"dev-medium","prompt":"{{InsertedText}}","z":1}""";

    private const string InsertedRewrite = $$"""{"z":1,"prompt":"{{InsertedText}}","message":"Rewritten."}""";

    private const string InsertedCodexRewrite = $$"""{"z":1,"prompt":"Rewritten.","message":"{{InsertedText}}"}""";

    private sealed class FixedEngine(HookOutcome outcome) : IHookDecisionEngine
    {
        public HookOutcome DecidePreDispatch(string caller, string? target, string prompt, KyberWeaveConfig config) => outcome;

        public HookOutcome DecidePostDispatch(string caller, string? target, string toolOutput, KyberWeaveConfig config) => outcome;

        public Task<HookOutcome> DecidePreDispatchAsync(
            string caller, string? target, string prompt, KyberWeaveConfig config, CancellationToken cancellationToken = default) =>
            Task.FromResult(outcome);

        public Task<HookOutcome> DecidePostDispatchAsync(
            string caller, string? target, string toolOutput, KyberWeaveConfig config, CancellationToken cancellationToken = default) =>
            Task.FromResult(outcome);
    }

    /// <summary>A denied dispatch, in each harness's deny shape.</summary>
    [Theory]
    [InlineData("claude", NestedDeny)]
    [InlineData("codex", NestedDeny)]
    [InlineData("copilot-vscode", NestedDeny)]
    [InlineData("factory", NestedDeny)]
    [InlineData("copilot-cli", FlatDeny)]
    [InlineData("devin", Block)]
    [InlineData("opencode", Block)]
    [InlineData("cursor", $$"""{"permission":"deny","agent_message":"{{EscapedReason}}","user_message":"{{EscapedReason}}"}""")]
    public async Task PreDispatch_Deny(string harness, string expected) =>
        Assert.Equal(expected, await Answer(harness, post: false, new HookOutcome(HookOutcomeKind.Deny, Reason)));

    /// <summary>An allowed dispatch to a specialist, which resends the complete input without its routing header.</summary>
    [Theory]
    [InlineData("claude", NestedAllowStart + PromptInput + "}}")]
    [InlineData("codex", NestedAllowStart + CodexInput + "}}")]
    [InlineData("copilot-vscode", NestedAllowStart + PromptInput + "}}")]
    [InlineData("factory", NestedAllowStart + PromptInput + "}}")]
    [InlineData("copilot-cli", """{"permissionDecision":"allow","modifiedArgs":""" + CliInput + "}")]
    [InlineData("devin", """{"hookSpecificOutput":{"hookEventName":"PreToolUse","updatedInput":{"prompt":"Go."}}}""")]
    [InlineData("opencode", """{"decision":"allow","args":""" + PromptInput + "}")]
    [InlineData("cursor", """{"permission":"allow","updated_input":""" + PromptInput + "}")]
    public async Task PreDispatch_Allow(string harness, string expected) =>
        Assert.Equal(
            expected,
            await Handle(
                harness,
                Payload(harness, post: false).Replace("\"Go.\"", "\"KYBER-ARBITER: delegate\\n\\nGo.\"", StringComparison.Ordinal),
                new HookOutcome(HookOutcomeKind.Allow),
                insert: false));

    /// <summary>An allowed dispatch whose identity line the hook replaced with the built prompt.</summary>
    [Theory]
    [InlineData("claude", NestedAllowStart + InsertedPromptInput + "}}")]
    [InlineData("codex", NestedAllowStart + InsertedCodexInput + "}}")]
    [InlineData("copilot-vscode", NestedAllowStart + InsertedPromptInput + "}}")]
    [InlineData("factory", NestedAllowStart + InsertedPromptInput + "}}")]
    [InlineData("copilot-cli", """{"permissionDecision":"allow","modifiedArgs":""" + InsertedCliInput + "}")]
    [InlineData("opencode", """{"decision":"allow","args":""" + InsertedPromptInput + "}")]
    [InlineData("cursor", """{"permission":"allow","updated_input":""" + InsertedPromptInput + "}")]
    public async Task PreDispatch_Allow_WithInsertedPrompt(string harness, string expected) =>
        Assert.Equal(expected, await Answer(harness, post: false, new HookOutcome(HookOutcomeKind.Allow), insert: true));

    /// <summary>An allowed dispatch the engine rewrote, sent as the engine wrote it.</summary>
    [Theory]
    [InlineData("claude", NestedAllowStart + Rewritten + "}}")]
    [InlineData("codex", NestedAllowStart + Rewritten + "}}")]
    [InlineData("copilot-vscode", NestedAllowStart + Rewritten + "}}")]
    [InlineData("factory", NestedAllowStart + Rewritten + "}}")]
    [InlineData("copilot-cli", """{"permissionDecision":"allow","modifiedArgs":""" + Rewritten + "}")]
    [InlineData("devin", """{"hookSpecificOutput":{"hookEventName":"PreToolUse","updatedInput":{"prompt":"Rewritten."}}}""")]
    [InlineData("opencode", """{"decision":"allow","args":""" + Rewritten + "}")]
    [InlineData("cursor", """{"permission":"allow","updated_input":""" + Rewritten + "}")]
    public async Task PreDispatch_Rewrite(string harness, string expected) =>
        Assert.Equal(expected, await Answer(harness, post: false, Rewrite(Rewritten)));

    /// <summary>A rewrite and an inserted prompt together: the inserted prompt replaces the rewritten one in place.</summary>
    [Theory]
    [InlineData("claude", NestedAllowStart + InsertedRewrite + "}}")]
    [InlineData("codex", NestedAllowStart + InsertedCodexRewrite + "}}")]
    [InlineData("copilot-vscode", NestedAllowStart + InsertedRewrite + "}}")]
    [InlineData("factory", NestedAllowStart + InsertedRewrite + "}}")]
    [InlineData("copilot-cli", """{"permissionDecision":"allow","modifiedArgs":""" + InsertedRewrite + "}")]
    [InlineData("opencode", """{"decision":"allow","args":""" + InsertedRewrite + "}")]
    [InlineData("cursor", """{"permission":"allow","updated_input":""" + InsertedRewrite + "}")]
    public async Task PreDispatch_Rewrite_WithInsertedPrompt(string harness, string expected) =>
        Assert.Equal(expected, await Answer(harness, post: false, Rewrite(Rewritten), insert: true));

    /// <summary>An allowed dispatch that carries a visible note.</summary>
    [Theory]
    [InlineData("claude", NestedNoteStart + "\",\"updatedInput\":" + PromptInput + "},\"systemMessage\":\"" + EscapedReason + "\"}")]
    [InlineData("codex", NestedNoteStart + "\"}}")]
    [InlineData("copilot-vscode", NestedNoteStart + "\"}}")]
    [InlineData("factory", NestedNoteStart + "\"}}")]
    [InlineData("copilot-cli", $$"""{"permissionDecision":"allow","permissionDecisionReason":"{{EscapedReason}}"}""")]
    [InlineData("devin", $$"""{"decision":"allow","reason":"{{EscapedReason}}"}""")]
    [InlineData("opencode", $$"""{"decision":"allow","note":"{{EscapedReason}}"}""")]
    [InlineData("cursor", CursorNoteStart + "\"}")]
    public async Task PreDispatch_Note(string harness, string expected) =>
        Assert.Equal(expected, await Answer(harness, post: false, new HookOutcome(HookOutcomeKind.AllowWithNote, Reason)));

    /// <summary>A note and an inserted prompt together.</summary>
    [Theory]
    [InlineData("claude", NestedNoteStart + "\",\"updatedInput\":" + InsertedPromptInput + "},\"systemMessage\":\"" + EscapedReason + "\"}")]
    [InlineData("codex", NestedNoteStart + "\",\"updatedInput\":" + InsertedCodexInput + "}}")]
    [InlineData("copilot-vscode", NestedNoteStart + "\",\"updatedInput\":" + InsertedPromptInput + "}}")]
    [InlineData("factory", NestedNoteStart + "\",\"updatedInput\":" + InsertedPromptInput + "}}")]
    [InlineData("copilot-cli", $$"""{"permissionDecision":"allow","permissionDecisionReason":"{{EscapedReason}}","modifiedArgs":""" + InsertedCliInput + "}")]
    [InlineData("opencode", $$"""{"decision":"allow","note":"{{EscapedReason}}","args":""" + InsertedPromptInput + "}")]
    [InlineData("cursor", CursorNoteStart + "\",\"updated_input\":" + InsertedPromptInput + "}")]
    public async Task PreDispatch_Note_WithInsertedPrompt(string harness, string expected) =>
        Assert.Equal(
            expected,
            await Answer(harness, post: false, new HookOutcome(HookOutcomeKind.AllowWithNote, Reason), insert: true));

    /// <summary>A blocked return: only Claude and the VS Code schema have a block shape for one.</summary>
    [Theory]
    [InlineData("claude", Block)]
    [InlineData("copilot-vscode", Block)]
    [InlineData("codex", NestedPostNote)]
    [InlineData("factory", NestedPostNote)]
    public async Task PostDispatch_Block(string harness, string expected) =>
        Assert.Equal(expected, await Answer(harness, post: true, new HookOutcome(HookOutcomeKind.PostBlock, Reason)));

    /// <summary>A return the engine annotated.</summary>
    [Theory]
    [InlineData("claude", NestedPostNote)]
    [InlineData("codex", NestedPostNote)]
    [InlineData("copilot-vscode", NestedPostNote)]
    [InlineData("factory", NestedPostNote)]
    [InlineData("copilot-cli", $$"""{"additionalContext":"{{EscapedReason}}"}""")]
    [InlineData("cursor", $$"""{"additional_context":"{{EscapedReason}}"}""")]
    public async Task PostDispatch_Annotation(string harness, string expected) =>
        Assert.Equal(expected, await Answer(harness, post: true, new HookOutcome(HookOutcomeKind.PostAnnotation, Reason)));

    /// <summary>A rewrite that is not a JSON object is refused with a message naming what was wrong.</summary>
    [Theory]
    [InlineData("claude")]
    [InlineData("codex")]
    [InlineData("copilot-vscode")]
    [InlineData("copilot-cli")]
    [InlineData("factory")]
    [InlineData("devin")]
    [InlineData("opencode")]
    [InlineData("cursor")]
    public async Task PreDispatch_Rewrite_Malformed(string harness)
    {
        InvalidOperationException invalid = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Answer(harness, post: false, Rewrite("{")));
        Assert.StartsWith("Hook engine returned invalid rewritten input JSON: ", invalid.Message, StringComparison.Ordinal);
        Assert.IsAssignableFrom<JsonException>(invalid.InnerException);

        InvalidOperationException missing = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Answer(harness, post: false, Rewrite("null")));
        Assert.Equal("Rewritten input parsed to null.", missing.Message);

        InvalidOperationException array = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Answer(harness, post: false, Rewrite("[]")));
        Assert.Equal("Hook engine rewritten input must be a JSON object.", array.Message);
    }

    /// <summary>A dispatch event with no tool input object is refused with the harness's own name in the message.</summary>
    [Theory]
    [InlineData("claude", "Agent", "Claude")]
    [InlineData("codex", "spawn_agent", "Codex")]
    [InlineData("copilot-vscode", "runSubagent", "Copilot")]
    [InlineData("cursor", "Task", "Cursor")]
    [InlineData("devin", "run_subagent", "Devin")]
    [InlineData("factory", "Task", "Factory")]
    public async Task PreDispatch_WithoutToolInput(string harness, string tool, string name)
    {
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Handle(
                harness,
                $$"""{"hook_event_name":"PreToolUse","tool_name":"{{tool}}","tool_input":"text"}""",
                new HookOutcome(HookOutcomeKind.Allow),
                insert: false));

        Assert.Equal($"Malformed {name} hook event: the tool event carries no tool_input object.", error.Message);
    }

    private static HookOutcome Rewrite(string json) =>
        new(HookOutcomeKind.AllowWithRewrite, RewrittenInputJson: json);

    private static Task<string> Answer(string harness, bool post, HookOutcome outcome, bool insert = false) =>
        Handle(harness, insert ? Labelled(Payload(harness, post)) : Payload(harness, post), outcome, insert);

    /// <summary>The same payload with the label a Squad agent writes, without which nothing is inserted.</summary>
    private static string Labelled(string payload) =>
        payload.Replace("\"Go.\"", "\"KYBER-ARBITER: true\\n\\nGo.\"", StringComparison.Ordinal);

    private static async Task<string> Handle(string harness, string payload, HookOutcome outcome, bool insert)
    {
        FixedEngine engine = new(outcome);
        IHarnessHookAdapter adapter = harness switch
        {
            "claude" => new ClaudeHookAdapter(engine),
            "codex" => new CodexHookAdapter(engine),
            "copilot-vscode" => new CopilotHookAdapter(engine, CopilotHookAdapter.VsCodeToken),
            "copilot-cli" => new CopilotHookAdapter(engine, CopilotHookAdapter.CliToken),
            "cursor" => new CursorHookAdapter(engine),
            "devin" => new DevinHookAdapter(engine),
            "factory" => ArbiterTestServices.FactoryAdapter(engine),
            "opencode" => new PluginHookAdapter("opencode", "task", "subagent_type", "prompt", engine),
            _ => throw new ArgumentOutOfRangeException(nameof(harness), harness, "Not a harness this test covers."),
        };
        HookContext context = new(
            "/repo",
            () => "decision-test-1",
            TextWriter.Null,
            BuildDispatchPrompt: insert ? _ => new DispatchPromptExpansion(true, "<task>packet</task>", null) : null);
        using JsonDocument document = JsonDocument.Parse(payload);
        return await adapter.HandleAsync(
            document.RootElement, payload, "conductor", new KyberWeaveConfig { Arbiter = new ArbiterConfig { Enabled = true } }, context, TestContext.Current.CancellationToken);
    }

    private static string Payload(string harness, bool post)
    {
        string eventName = post ? "PostToolUse" : "PreToolUse";
        string response = post ? ",\"tool_response\":{\"status\":\"completed\",\"content\":\"Done.\"}" : string.Empty;
        return harness switch
        {
            "claude" => Event(eventName, "Agent", PromptInput, response),
            "codex" => Event(eventName, "spawn_agent", CodexInput, response),
            "copilot-vscode" => Event(eventName, "runSubagent", PromptInput, response),
            "cursor" => Event(
                post ? "postToolUse" : "preToolUse", "Task", PromptInput, post ? ",\"tool_output\":\"Done.\"" : string.Empty),
            "devin" => Event(eventName, "run_subagent", DevinInput, response),
            "factory" => Event(eventName, "Task", PromptInput, response),
            "copilot-cli" =>
                $$"""{"toolName":"task","toolArgs":{{CliInput}}{{(post ? ",\"toolResult\":{\"textResultForLlm\":\"Done.\"}" : string.Empty)}}}""",
            "opencode" =>
                $$"""{"schema":"kyber-arbiter.plugin-event/v1","harness":"opencode","phase":"{{(post ? "after" : "before")}}","tool":"task","args":{{PromptInput}}}""",
            _ => throw new ArgumentOutOfRangeException(nameof(harness), harness, "Not a harness this test covers."),
        };
    }

    private static string Event(string eventName, string tool, string input, string response) =>
        $$"""{"hook_event_name":"{{eventName}}","tool_name":"{{tool}}","tool_input":{{input}}{{response}}}""";
}
