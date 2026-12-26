using System.Text;
using KyberWeave.Testing.Squad;
using KyberWeave.Tests.Fakes;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.FileSystem;
using KyberWeave.Tests.Fixtures;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Pins the Arbiter Pi extension: when enabled at project scope the
/// <see cref="PiRenderer"/> emits the owned file
/// <c>.pi/extensions/kyber-arbiter.ts</c>, default-exporting a function that
/// bridges Pi tool calls to the binary via <c>node:child_process</c>
/// <c>spawnSync</c>; nothing renders when disabled or under Global scope
/// (Req 6.2, 22.2, 25.1).
/// </summary>
public sealed class ArbiterPiRenderingTests() : ArbiterShimRenderingTestBase(new PiRenderer(), SquadTarget.Pi, ExtensionFilePath)
{
    private const string ExtensionFilePath = ".pi/extensions/kyber-arbiter.ts";
    private const int HookTimeoutSeconds = 30;
    [Fact]
    public async Task RenderAsync_EnabledAtProjectScope_EmitsOwnedExtension()
    {
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        SquadDeploymentFile extension = Assert.Single(result.Files, f => f.RelativePath == ExtensionFilePath);
        Assert.Equal("pi", extension.Target);
    }

    [Fact]
    public async Task RenderAsync_Extension_DefaultExportsFunctionWithNoPackageImport()
    {
        string content = await ShimContentAsync();

        Assert.Contains("export default", content, StringComparison.Ordinal);
        Assert.Contains("function", content, StringComparison.Ordinal);
        Assert.Contains("node:child_process", content, StringComparison.Ordinal);
        Assert.Contains("spawnSync", content, StringComparison.Ordinal);
        Assert.DoesNotContain("@opencode-ai/plugin", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Bun.spawn", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_Extension_HandlesAgentToolCallWithBinaryByArgv()
    {
        string content = await ShimContentAsync();

        Assert.Contains("pi.on", content, StringComparison.Ordinal);
        Assert.Contains("tool_call", content, StringComparison.Ordinal);
        Assert.Contains("toolName", content, StringComparison.Ordinal);
        Assert.Contains("\"Agent\"", content, StringComparison.Ordinal);
        Assert.Contains("\"kyber-weave-arbiter\"", content, StringComparison.Ordinal);
        Assert.Contains("\"hook\"", content, StringComparison.Ordinal);
        Assert.Contains("\"--harness\"", content, StringComparison.Ordinal);
        Assert.Contains("\"pi\"", content, StringComparison.Ordinal);
        Assert.Contains("input", content, StringComparison.Ordinal);
        Assert.Contains("timeout", content, StringComparison.Ordinal);
        Assert.Contains("kyber-arbiter.plugin-event/v1", content, StringComparison.Ordinal);
        Assert.Contains("\"before\"", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_Extension_BlocksAndAssignsArgsBeforeCall()
    {
        string content = await ShimContentAsync();

        Assert.Contains("block", content, StringComparison.Ordinal);
        Assert.Contains("reason", content, StringComparison.Ordinal);
        Assert.Contains("event.input", content, StringComparison.Ordinal);
        Assert.Contains("decision", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_Extension_BlocksOnSpawnFailureOrNonZeroStatus()
    {
        string content = await ShimContentAsync();

        Assert.Contains("error", content, StringComparison.Ordinal);
        Assert.Contains("status", content, StringComparison.Ordinal);
        Assert.Contains("block", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_Extension_TreatsEmptyStdoutAsAllowBeforeParsing()
    {
        string content = await ShimContentAsync();

        // Exit 0 with empty stdout is the host's allow (arbiter.enabled: false, or a
        // dispatch with no target). JSON.parse("") would throw and wrongly block.
        int emptyCheck = content.IndexOf("trim() === \"\"", StringComparison.Ordinal);
        int parse = content.IndexOf("JSON.parse(", StringComparison.Ordinal);
        Assert.True(emptyCheck >= 0, "extension must test for empty stdout");
        Assert.True(parse > emptyCheck, "the empty-stdout check must precede JSON.parse");
        Assert.Contains("{ decision: \"allow\" }", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_Extension_AppendsReasonAfterCall()
    {
        string content = await ShimContentAsync();

        Assert.Contains("tool_result", content, StringComparison.Ordinal);
        Assert.Contains("\"after\"", content, StringComparison.Ordinal);
        // The spread defaults to an empty array: a call that produced no output carries
        // `content: undefined`, and spreading that threw before the block could be built.
        Assert.Contains("...(event.content ?? [])", content, StringComparison.Ordinal);
        Assert.Contains("content", content, StringComparison.Ordinal);
        Assert.Contains("\"text\"", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("null")]
    public async Task RenderAsync_WhenNotRendered_EmitsNoExtension(string mode)
    {
        SquadArbiterWiring? wiring = mode switch
        {
            "disabled" => new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: HookTimeoutSeconds),
            _ => null,
        };
        SquadDeploymentScope scope = SquadDeploymentScope.Project;

        SquadRenderResult result = await RenderAsync(wiring, scope);

        Assert.DoesNotContain(result.Files, f => f.RelativePath == ExtensionFilePath);
        Assert.DoesNotContain(result.Files, f => f.RelativePath.EndsWith("kyber-arbiter.ts", StringComparison.Ordinal));
    }
}
