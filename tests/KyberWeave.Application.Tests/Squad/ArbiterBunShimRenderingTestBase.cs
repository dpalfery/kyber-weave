using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>What the Bun shim owes each harness that loads it: OpenCode, and Kilo, its fork.</summary>
public abstract class ArbiterBunShimRenderingTestBase : ArbiterShimRenderingTestBase
{
    private protected ArbiterBunShimRenderingTestBase(ISquadRenderer renderer, SquadTarget target, string shimPath)
        : base(renderer, target, shimPath)
    {
        Target = target;
    }

    private SquadTarget Target { get; }

    /// <summary>The shim writes both phases of the plugin-event envelope with every field the hook reads.</summary>
    [Fact]
    public async Task RenderAsync_Shim_SendsBeforeAndAfterEnvelopes()
    {
        string content = await ShimContentAsync();

        Assert.Contains("kyber-arbiter.plugin-event/v1", content, StringComparison.Ordinal);
        Assert.Contains("\"before\"", content, StringComparison.Ordinal);
        Assert.Contains("\"after\"", content, StringComparison.Ordinal);
        Assert.Contains("harness", content, StringComparison.Ordinal);
        Assert.Contains("call-id", content, StringComparison.Ordinal);
        Assert.Contains("session", content, StringComparison.Ordinal);
        Assert.Contains("cwd", content, StringComparison.Ordinal);
        Assert.Contains("args", content, StringComparison.Ordinal);
        Assert.Contains("result", content, StringComparison.Ordinal);
    }

    /// <summary>A shim that cannot start the hook blocks the call.</summary>
    [Fact]
    public async Task RenderAsync_Shim_ThrowsWhenSpawnFails()
    {
        string content = await ShimContentAsync();

        // A shim that cannot spawn the binary must block: the spawn sits inside a
        // try that rethrows, so a spawn failure surfaces as a thrown Error.
        Assert.Contains("try", content, StringComparison.Ordinal);
        Assert.Contains("catch", content, StringComparison.Ordinal);
        Assert.Contains("throw", content, StringComparison.Ordinal);
    }

    /// <summary>Empty output is an allow, tested before anything parses it.</summary>
    [Fact]
    public async Task RenderAsync_Shim_TreatsEmptyStdoutAsAllowBeforeParsing()
    {
        string content = await ShimContentAsync();

        // Exit 0 with empty stdout is the host's allow (arbiter.enabled: false, or a
        // dispatch with no target). Parsing "" would throw and wrongly block. The parse
        // is the parseDecision call, which validates the shape before returning.
        int emptyCheck = content.IndexOf("trim() === \"\"", StringComparison.Ordinal);
        int parse = content.IndexOf("parseDecision(text)", StringComparison.Ordinal);
        Assert.True(emptyCheck >= 0, "shim must test for empty stdout");
        Assert.True(parse > emptyCheck, "the empty-stdout check must precede parsing the decision");
        Assert.Contains("{ decision: \"allow\" }", content, StringComparison.Ordinal);
    }

    /// <summary>
    /// The plugin sees every tool call. It starts the hook only for the calls that start a helper, so a shell or file
    /// call costs no process and cannot be blocked by a hook that does not start.
    /// </summary>
    [Fact]
    public async Task RenderAsync_Shim_StartsTheHookOnlyForCallsThatStartAHelper()
    {
        string content = await ShimContentAsync();

        string tools = Target == SquadTarget.OpenCode ? "[\"task\",\"subagent\"]" : "[\"task\"]";
        string name = Target == SquadTarget.OpenCode ? "event.tool" : "input.tool";
        string skip = $"if (!{tools}.includes({name})) {{";
        Assert.Equal(2, content.Split(skip).Length - 1);
    }

    /// <summary>Without an Arbiter wiring there is no shim, under its own path or any other.</summary>
    [Theory]
    [InlineData("null")]
    public async Task RenderAsync_WhenNotRendered_EmitsNoShim(string mode)
    {
        SquadArbiterWiring? wiring = mode switch
        {
            "disabled" => new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: HookTimeoutSeconds),
            _ => null,
        };
        SquadDeploymentScope scope = SquadDeploymentScope.Project;

        SquadRenderResult result = await RenderAsync(wiring, scope);

        Assert.DoesNotContain(result.Files, f => f.RelativePath == ShimPath);
        Assert.DoesNotContain(result.Files, f => f.RelativePath.EndsWith("kyber-arbiter.ts", StringComparison.Ordinal));
    }
}
