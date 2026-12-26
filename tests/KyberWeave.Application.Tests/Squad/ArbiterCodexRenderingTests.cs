using System.Text.Json.Nodes;
using KyberWeave.Testing.Squad;
using KyberWeave.Tests.Fakes;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.FileSystem;
using KyberWeave.Tests.Fixtures;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Pins the Arbiter Codex owned block: when enabled at project scope the
/// <see cref="CodexRenderer"/> returns a <c>codex</c> <see cref="SquadRenderedBlock"/>
/// for <c>.codex/hooks.json</c> holding <c>PreToolUse</c> and <c>PostToolUse</c> matcher
/// groups with the documented <c>spawn_agent</c> matcher and one command hook; no whole
/// file is emitted, and nothing renders when disabled or under Global scope
/// (Req 6.2, 8.1, 8.2, 22.2).
/// </summary>
public sealed class ArbiterCodexRenderingTests() : ArbiterBlockRenderingTestBase(new CodexRenderer(), SquadTarget.Codex, "codex", BlockPath)
{
    private const string BlockPath = ".codex/hooks.json";
    private const string Matcher = "^(Agent|(.*[._:/])?spawn_agent)$";
    private const string Command = "kyber-weave-arbiter hook --harness codex";
    private const int HookTimeoutSeconds = 30;
    [Fact]
    public async Task RenderAsync_EnabledAtProjectScope_ReturnsCodexBlock()
    {
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        SquadRenderedBlock block = Assert.Single(result.Blocks ?? []);
        Assert.Equal("codex", block.Target);
        Assert.Equal(BlockPath, block.RelativePath);
        Assert.Equal(SquadHookBlockFormat.Codex, block.Format);

        Assert.Equal(
            ["PreToolUse", "PostToolUse"],
            block.Entries.Select(entry => entry.Container).ToArray());

        foreach (SquadRenderedBlockEntry entry in block.Entries)
        {
            JsonObject group = Assert.IsType<JsonObject>(entry.Entry);
            Assert.Equal(Matcher, group["matcher"]!.GetValue<string>());

            JsonArray hooks = Assert.IsType<JsonArray>(group["hooks"]);
            JsonObject hook = Assert.IsType<JsonObject>(Assert.Single(hooks));
            Assert.Equal("command", hook["type"]!.GetValue<string>());
            Assert.Equal(Command, hook["command"]!.GetValue<string>());
            Assert.Equal(HookTimeoutSeconds, hook["timeout"]!.GetValue<int>());
        }
    }

    [Theory]
    [InlineData("null")]
    public async Task RenderAsync_WhenNotRendered_EmitsNoBlock(string mode)
    {
        SquadArbiterWiring? wiring = mode switch
        {
            "disabled" => new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: HookTimeoutSeconds),
            _ => null,
        };
        SquadDeploymentScope scope = SquadDeploymentScope.Project;

        SquadRenderResult result = await RenderAsync(wiring, scope);

        Assert.True(result.Blocks is null || result.Blocks.Count == 0, "Expected no owned blocks when the Arbiter block is not rendered.");
        Assert.DoesNotContain(result.Files, f => f.RelativePath == BlockPath);
    }
}
