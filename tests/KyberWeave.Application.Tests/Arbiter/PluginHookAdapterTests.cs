using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Arbiter.Hooks.Adapters;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// Contract for task 4.3: the OpenCode plugin-envelope adapter. The plugin shim
/// sends a <c>kyber-arbiter.plugin-event/v1</c> envelope and reads back
/// <c>{decision, reason, args}</c>: <c>before</c> gates the dispatch (stripping the
/// header block returns the complete args), <c>after</c> blocks on any non-allow
/// outcome with the envelope or note as reason, and a malformed envelope blocks
/// carrying <c>KW-ARB-HOOK-001</c> with the harness token recorded.
/// RED: <c>PluginEnvelope</c> and <c>PluginHookAdapter</c> do not exist yet.
/// </summary>
public sealed class PluginHookAdapterTests() : PluginEnvelopeAdapterTestBase("opencode", "task", "Implement T4")
{
    private static KyberWeaveConfig EnabledConfig() =>
        new() { Arbiter = new ArbiterConfig { Enabled = true } };

    private static async Task<(int Exit, string Stdout)> RunProduction(
        string harness, string stdin, ScriptedHookDecisionEngine engine)
    {
        (int exit, string stdout, _) = await HarnessHookRun.RunAsync(
            harness, new HarnessAdapterRegistry(PluginHookAdapters.All(engine)), "conductor", stdin);
        return (exit, stdout);
    }

    /// <summary>OpenCode 2.2.5 dispatches with tool <c>subagent</c> and <c>args.agent</c>; the Arbiter must gate it.</summary>
    [Fact]
    public async Task OpenCode225SubagentShapeIsGatedAndItsHeaderBlockStripped()
    {
        ScriptedHookDecisionEngine engine = new();
        JsonObject args = new()
        {
            ["description"] = "Implement T4",
            ["prompt"] = "KYBER-ARBITER: true\nPLAN_FILE: docs/plans/x.md\nTASK: 4.3\n\nImplement the parser.",
            ["agent"] = "dev-medium",
        };

        (int exit, string stdout) = await RunProduction("opencode", Envelope("before", "subagent", args), engine);

        Assert.Equal(0, exit);
        Assert.Equal("dev-medium", engine.SeenPreTarget);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        JsonElement returned = doc.RootElement.GetProperty("args");
        Assert.Equal("dev-medium", returned.GetProperty("agent").GetString());
        Assert.Equal("Implement the parser.", returned.GetProperty("prompt").GetString());
    }

    [Fact]
    public async Task OpenCode225SubagentShapeIsBlockedWhenTheEngineDenies()
    {
        ScriptedHookDecisionEngine engine = new() { PreResult = new HookOutcome(HookOutcomeKind.Deny, Reason: "not in plan") };
        JsonObject args = new() { ["prompt"] = "Do it.", ["agent"] = "dev-medium" };

        (_, string stdout) = await RunProduction("opencode", Envelope("before", "subagent", args), engine);

        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("block", doc.RootElement.GetProperty("decision").GetString());
    }

    [Fact]
    public async Task OpenCodeStillGatesTheOlderTaskShapeAndKiloKeepsItsOwn()
    {
        ScriptedHookDecisionEngine engine = new();
        await RunProduction("opencode", Envelope("before", "task", DispatchArgs("dev-medium", "Do it.")), engine);
        Assert.Equal("dev-medium", engine.SeenPreTarget);

        ScriptedHookDecisionEngine kilo = new();
        await RunProduction("kilo", Envelope("before", "subagent", new JsonObject { ["prompt"] = "Do it.", ["agent"] = "dev-medium" }, sentBy: "kilo"), kilo);
        Assert.Null(kilo.SeenPreTarget);
    }

    [Fact]
    public async Task Before_Allow_SpecialistTarget_StripsHeaderBlockAndReturnsCompleteArgs()
    {
        const string body = "Implement the plan parser.";
        string prompt = "KYBER-ARBITER: true\nPLAN_FILE: docs/plans/x.md\nTASK: 4.3\n\n" + body;
        (int exit, string stdout) = await Run(
            Envelope("before", "task", DispatchArgs("dev-medium", prompt)), "conductor", new ScriptedHookDecisionEngine());

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("allow", doc.RootElement.GetProperty("decision").GetString());
        Assert.False(doc.RootElement.TryGetProperty("reason", out _), "Allow must carry no reason.");
        JsonElement args = doc.RootElement.GetProperty("args");
        Assert.Equal("Implement T4", args.GetProperty("description").GetString());
        Assert.Equal("dev-medium", args.GetProperty("subagent_type").GetString());
        string stripped = args.GetProperty("prompt").GetString() ?? string.Empty;
        Assert.Equal(body, stripped);
        Assert.DoesNotContain("KYBER-ARBITER", stripped, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Before_Allow_NonSpecialistTarget_WritesAllowWithoutArgs()
    {
        (int exit, string stdout) = await Run(
            Envelope("before", "task", DispatchArgs("docs-dev", "Write the docs.")),
            "conductor",
            new ScriptedHookDecisionEngine());

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("allow", doc.RootElement.GetProperty("decision").GetString());
        Assert.False(doc.RootElement.TryGetProperty("args", out _), "Unstripped allow must carry no args.");
    }

    [Fact]
    public async Task Before_NonDispatchTool_PassesThroughWithoutLoadingConfig()
    {
        int loads = 0;
        ScriptedHookDecisionEngine engine = new();
        PluginHookAdapter adapter = new("opencode", "task", "subagent_type", "prompt", engine);
        HookCommand command = ArbiterTestServices.Command(
            new HarnessAdapterRegistry([adapter]),
            (string repoRoot) => { loads++; return EnabledConfig(); },
            () => "decision-test-1");
        using StringWriter stdout = new();
        using StringWriter log = new();

        int exit = await command.RunAsync(
            "opencode",
            "conductor",
            Envelope("before", "read", new JsonObject { ["path"] = "x" }),
            stdout,
            log);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(0, loads);
    }

    [Fact]
    public async Task Before_DispatchWithoutTarget_PassesThroughWithoutLoadingConfig()
    {
        int loads = 0;
        ScriptedHookDecisionEngine engine = new();
        PluginHookAdapter adapter = new("opencode", "task", "subagent_type", "prompt", engine);
        HookCommand command = ArbiterTestServices.Command(
            new HarnessAdapterRegistry([adapter]),
            (string repoRoot) => { loads++; return EnabledConfig(); },
            () => "decision-test-1");
        using StringWriter stdout = new();
        using StringWriter log = new();

        int exit = await command.RunAsync(
            "opencode",
            "conductor",
            Envelope("before", "task", new JsonObject { ["description"] = "no target" }),
            stdout,
            log);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(0, loads);
    }

    [Theory]
    [InlineData("{oops")]
    [InlineData("[1, 2]")]
    [InlineData("")]
    [InlineData("{\"schema\":\"nope\",\"harness\":\"opencode\",\"phase\":\"before\",\"tool\":\"task\"}")]
    [InlineData("{\"schema\":\"kyber-arbiter.plugin-event/v1\",\"harness\":\"opencode\",\"phase\":\"middle\",\"tool\":\"task\"}")]
    public async Task MalformedEnvelope_AllowsAndLogsWithHarnessToken(string stdin)
    {
        HarnessAdapterRegistry registry = new(PluginHookAdapters.All(new ScriptedHookDecisionEngine()));

        // ADR 0072: an envelope the host cannot read allows, with the code and the harness in the log.
        (int Exit, string Stdout, string Log) run =
            await HarnessHookRun.RunAsync("opencode", registry, "conductor", stdin);
        HarnessHookRun.AssertFaultAllowedAndLogged(run);
        Assert.Contains("on 'opencode'", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void OpencodeAdapter_IsRegisteredWithDispatchShape()
    {
        ScriptedHookDecisionEngine engine = new();
        IReadOnlyList<IHarnessHookAdapter> adapters = PluginHookAdapters.All(engine);

        IHarnessHookAdapter adapter = Assert.Single(adapters, a =>
            string.Equals(a.HarnessToken, "opencode", StringComparison.Ordinal));
        Assert.IsType<PluginHookAdapter>(adapter);

        Assert.True(
            ArbiterTestServices.Registry(engine).TryGet("opencode", out _),
            "The default registry must serve the opencode harness.");
    }

    /// <summary>Command Code dispatches custom agents with tool <c>agent</c> and the target at <c>args.subagent_type</c>; the Arbiter must gate it and strip the header block.</summary>
    [Fact]
    public async Task CommandCodeAgentDispatchIsGatedAndItsHeaderBlockStripped()
    {
        ScriptedHookDecisionEngine engine = new();
        JsonObject args = new()
        {
            ["description"] = "Implement T2",
            ["prompt"] = "KYBER-ARBITER: true\nPLAN_FILE: docs/plans/x.md\nTASK: 2.1\n\nImplement the mod.",
            ["subagent_type"] = "dev-medium",
        };

        (int exit, string stdout) = await RunProduction(
            "commandcode", Envelope("before", "agent", args, sentBy: "commandcode"), engine);

        Assert.Equal(0, exit);
        Assert.Equal("dev-medium", engine.SeenPreTarget);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        JsonElement returned = doc.RootElement.GetProperty("args");
        Assert.Equal("dev-medium", returned.GetProperty("subagent_type").GetString());
        Assert.Equal("Implement the mod.", returned.GetProperty("prompt").GetString());
        Assert.Equal("Implement T2", returned.GetProperty("description").GetString());
    }

    [Fact]
    public async Task CommandCodeAgentDispatchIsBlockedWhenTheEngineDenies()
    {
        ScriptedHookDecisionEngine engine = new() { PreResult = new HookOutcome(HookOutcomeKind.Deny, Reason: "not in plan") };
        JsonObject args = new() { ["prompt"] = "Do it.", ["subagent_type"] = "dev-medium" };

        (_, string stdout) = await RunProduction(
            "commandcode", Envelope("before", "agent", args, sentBy: "commandcode"), engine);

        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("block", doc.RootElement.GetProperty("decision").GetString());
        Assert.Equal("not in plan", doc.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public void CommandCodeAdapter_IsRegisteredWithDispatchShape()
    {
        ScriptedHookDecisionEngine engine = new();
        IReadOnlyList<IHarnessHookAdapter> adapters = PluginHookAdapters.All(engine);

        IHarnessHookAdapter adapter = Assert.Single(adapters, a =>
            string.Equals(a.HarnessToken, "commandcode", StringComparison.Ordinal));
        Assert.IsType<PluginHookAdapter>(adapter);

        Assert.True(
            ArbiterTestServices.Registry(engine).TryGet("commandcode", out _),
            "The default registry must serve the commandcode harness.");
    }
}
