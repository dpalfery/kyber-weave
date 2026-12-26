using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Arbiter.Hooks.Adapters;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// Contract for task 12.1: the Pi plugin-envelope adapter. Pi dispatches through the
/// <c>Agent</c> tool (from <c>@tintinweb/pi-subagents</c>), with the target at
/// <c>args.subagent_type</c> and the prompt at <c>args.prompt</c>. Both phases answer
/// as task 4.3 defines, and a malformed envelope blocks carrying
/// <c>KW-ARB-HOOK-001</c> with the harness token recorded.
/// RED: no <c>pi</c> adapter is registered in <c>PluginHookAdapters</c>.
/// </summary>
public sealed class PiHookAdapterTests() : PluginEnvelopeAdapterTestBase("pi", "Agent", "Implement T12")
{
    [Fact]
    public async Task Before_AgentEnvelope_ClassifiedBySubagentTypeAndPrompt()
    {
        const string body = "Implement the plan parser.";
        string prompt = "KYBER-ARBITER: true\nPLAN_FILE: docs/plans/x.md\nTASK: 12.1\n\n" + body;
        (int exit, string stdout) = await Run(
            Envelope("before", "Agent", DispatchArgs("dev-medium", prompt)), "conductor", new ScriptedHookDecisionEngine());

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("allow", doc.RootElement.GetProperty("decision").GetString());
        Assert.False(doc.RootElement.TryGetProperty("reason", out _), "Allow must carry no reason.");
        JsonElement args = doc.RootElement.GetProperty("args");
        Assert.Equal("Implement T12", args.GetProperty("description").GetString());
        Assert.Equal("dev-medium", args.GetProperty("subagent_type").GetString());
        string stripped = args.GetProperty("prompt").GetString() ?? string.Empty;
        Assert.Equal(body, stripped);
        Assert.DoesNotContain("KYBER-ARBITER", stripped, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{oops")]
    [InlineData("[1, 2]")]
    [InlineData("")]
    [InlineData("{\"schema\":\"nope\",\"harness\":\"pi\",\"phase\":\"before\",\"tool\":\"Agent\"}")]
    [InlineData("{\"schema\":\"kyber-arbiter.plugin-event/v1\",\"harness\":\"pi\",\"phase\":\"middle\",\"tool\":\"Agent\"}")]
    public async Task MalformedEnvelope_AllowsAndLogsWithHarnessToken(string stdin)
    {
        ScriptedHookDecisionEngine engine = new();
        PluginHookAdapter adapter = new("pi", "Agent", "subagent_type", "prompt", engine);

        // ADR 0072: an envelope the host cannot read allows, with the code and the harness in the log.
        HarnessHookRun.AssertFaultAllowedAndLogged(
            await HarnessHookRun.RunAsync("pi", new HarnessAdapterRegistry([adapter]), "conductor", stdin));
    }

    [Fact]
    public void PiAdapter_IsRegisteredWithDispatchShape()
    {
        ScriptedHookDecisionEngine engine = new();
        IReadOnlyList<IHarnessHookAdapter> adapters = PluginHookAdapters.All(engine);

        IHarnessHookAdapter adapter = Assert.Single(adapters, a =>
            string.Equals(a.HarnessToken, "pi", StringComparison.Ordinal));
        Assert.IsType<PluginHookAdapter>(adapter);

        Assert.True(
            ArbiterTestServices.Registry(engine).TryGet("pi", out _),
            "The default registry must serve the pi harness.");
    }
}
