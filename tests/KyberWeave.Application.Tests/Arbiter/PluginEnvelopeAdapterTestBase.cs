using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Arbiter.Hooks.Adapters;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// What the plugin-envelope adapter owes every harness whose shim sends the
/// <c>kyber-arbiter.plugin-event/v1</c> envelope: a denied dispatch blocks with its reason, and a return is allowed or
/// blocked with the envelope or note as reason. Each harness subclasses it, so each reports its own cases.
/// </summary>
/// <param name="harness">The harness token the shim sends.</param>
/// <param name="dispatchTool">The harness's dispatch tool.</param>
/// <param name="description">The <c>description</c> argument the harness's dispatches carry.</param>
public abstract class PluginEnvelopeAdapterTestBase(string harness, string dispatchTool, string description)
{
    private static readonly string Cwd = Path.GetFullPath(Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "repo"));

    /// <summary>A denied dispatch blocks and carries the escalation as its reason.</summary>
    [Fact]
    public async Task Before_Deny_WritesBlockWithReason()
    {
        const string envelope =
            "STATUS: ARBITER_ESCALATION\nTRIGGER: delegate\nANSWER: adds-work (step 0)";
        ScriptedHookDecisionEngine engine = new() { PreResult = new HookOutcome(HookOutcomeKind.Deny, envelope) };

        (int exit, string stdout) = await Run(
            Envelope("before", dispatchTool, DispatchArgs("dev-medium", "Implement the parser.")),
            "conductor",
            engine);

        AssertBlocked(exit, stdout, envelope);
        Assert.Equal("dev-medium", engine.SeenPreTarget);
    }

    /// <summary>An allowed return says so and carries no reason.</summary>
    [Fact]
    public async Task After_Allow_WritesAllow()
    {
        (int exit, string stdout) = await RunReturn("conductor", new ScriptedHookDecisionEngine());

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("allow", doc.RootElement.GetProperty("decision").GetString());
        Assert.False(doc.RootElement.TryGetProperty("reason", out _), "Allow must carry no reason.");
    }

    /// <summary>A blocked return carries the escalation as its reason.</summary>
    [Fact]
    public async Task After_NonAllow_WritesBlockWithEnvelopeAsReason()
    {
        const string envelope =
            "STATUS: ARBITER_ESCALATION\nTRIGGER: delegate.returned\nANSWER: adds-work (step 0)";
        ScriptedHookDecisionEngine engine = new() { PostResult = new HookOutcome(HookOutcomeKind.PostBlock, envelope) };

        (int exit, string stdout) = await RunReturn("conductor", engine);

        AssertBlocked(exit, stdout, envelope);
    }

    /// <summary>An annotated return blocks with the note as its reason, which is how the shim appends it.</summary>
    [Fact]
    public async Task After_Annotation_WritesBlockWithNoteAsReason()
    {
        const string note = "STATUS: ARBITER_ANNOTATION\nFINDING: correctness/null-plan-task";
        ScriptedHookDecisionEngine engine = new() { PostResult = new HookOutcome(HookOutcomeKind.PostAnnotation, note) };

        (int exit, string stdout) = await RunReturn("code-reviewer", engine);

        AssertBlocked(exit, stdout, note);
    }

    private protected string Envelope(
        string phase,
        string tool,
        JsonObject args,
        JsonNode? result = null,
        string? sentBy = null)
    {
        JsonObject envelope = new()
        {
            ["schema"] = PluginEnvelope.SchemaV1,
            ["harness"] = sentBy ?? harness,
            ["phase"] = phase,
            ["tool"] = tool,
            ["call-id"] = "call-1",
            ["session"] = "sess-1",
            ["cwd"] = Cwd,
            ["args"] = args,
        };
        if (result is not null)
        {
            envelope["result"] = result;
        }

        return envelope.ToJsonString();
    }

    private protected JsonObject DispatchArgs(string target, string prompt) => new()
    {
        ["description"] = description,
        ["prompt"] = prompt,
        ["subagent_type"] = target,
    };

    private protected async Task<(int Exit, string Stdout)> Run(string stdin, string? caller, IHookDecisionEngine engine)
    {
        PluginHookAdapter adapter = new(harness, dispatchTool, "subagent_type", "prompt", engine);
        (int exit, string stdout, _) = await HarnessHookRun.RunAsync(
            harness, new HarnessAdapterRegistry([adapter]), caller, stdin);
        return (exit, stdout);
    }

    private Task<(int Exit, string Stdout)> RunReturn(string caller, IHookDecisionEngine engine) =>
        Run(
            Envelope(
                "after",
                dispatchTool,
                DispatchArgs("dev-medium", "Implement the parser."),
                new JsonObject { ["output"] = "done" }),
            caller,
            engine);

    private static void AssertBlocked(int exit, string stdout, string reason)
    {
        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("block", doc.RootElement.GetProperty("decision").GetString());
        Assert.Equal(reason, doc.RootElement.GetProperty("reason").GetString());
    }
}
