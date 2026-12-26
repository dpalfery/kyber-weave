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
/// Pins the Arbiter Kilo plugin shim: when enabled at project scope the
/// <see cref="KiloRenderer"/> emits the owned file <c>.kilo/plugin/kyber-arbiter.ts</c>
/// from <see cref="ArbiterPluginShim"/> for harness <c>kilo</c>, spawning the binary by
/// argv with Bun, writing the <c>kyber-arbiter.plugin-event/v1</c> envelope, throwing on
/// block, assigning <c>output.args</c> and appending to <c>output.output</c>. Kilo's fork
/// keeps the 1.x <c>{ id, server }</c> default export and the 1.x hook object byte for
/// byte; nothing renders when disabled (Req 6.3, 22.2, 25.1).
/// </summary>
public sealed class ArbiterKiloRenderingTests() : ArbiterBunShimRenderingTestBase(new KiloRenderer(), SquadTarget.Kilo, ShimFilePath)
{
    private const string ShimFilePath = ".kilo/plugin/kyber-arbiter.ts";
    private const int HookTimeoutSeconds = 30;
    [Fact]
    public async Task RenderAsync_EnabledAtProjectScope_EmitsOwnedShimFromGenerator()
    {
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        SquadDeploymentFile shim = Assert.Single(result.Files, f => f.RelativePath == ShimFilePath);
        Assert.Equal("kilo", shim.Target);

        string content = Encoding.UTF8.GetString(shim.Content.Span);
        Assert.Equal(ArbiterPluginShim.Render("kilo"), content);
    }

    [Fact]
    public async Task RenderAsync_Shim_SpawnsBinaryByArgvWithPipes()
    {
        string content = await ShimContentAsync();

        Assert.Contains("Bun.spawn", content, StringComparison.Ordinal);
        Assert.Contains("\"kyber-weave-arbiter\"", content, StringComparison.Ordinal);
        Assert.Contains("\"hook\"", content, StringComparison.Ordinal);
        Assert.Contains("\"--harness\"", content, StringComparison.Ordinal);
        Assert.Contains("\"kilo\"", content, StringComparison.Ordinal);
        Assert.Contains("stdin", content, StringComparison.Ordinal);
        Assert.Contains("stdout", content, StringComparison.Ordinal);
        Assert.Contains("\"pipe\"", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_Shim_ExportsPluginWithBothHooksBlockingOnBlock()
    {
        string content = await ShimContentAsync();

        Assert.Contains("tool.execute.before", content, StringComparison.Ordinal);
        Assert.Contains("tool.execute.after", content, StringComparison.Ordinal);
        Assert.Contains("\"block\"", content, StringComparison.Ordinal);
        Assert.Contains("decision", content, StringComparison.Ordinal);
        Assert.Contains("throw", content, StringComparison.Ordinal);
        Assert.Contains("Error", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_Kilo_EmitsDefaultExportObjectWithServer()
    {
        // Kilo is an OpenCode fork whose loader reads the default export as
        // { id, server }, not OpenCode's { id, setup }.
        string content = ArbiterPluginShim.Render("kilo");

        Assert.Contains("export default", content, StringComparison.Ordinal);
        Assert.Contains("id: \"kyber-arbiter\"", content, StringComparison.Ordinal);
        Assert.Contains("server: KyberArbiter", content, StringComparison.Ordinal);
        Assert.DoesNotContain("setup: KyberArbiter", content, StringComparison.Ordinal);
        Assert.Contains("export const KyberArbiter", content, StringComparison.Ordinal);

        // Contains alone passes with two defaults (SyntaxError in the host) or
        // a default ahead of the named export it references (TDZ
        // ReferenceError at import). Pin exactly one default, after it.
        int defaultExport = content.IndexOf("export default", StringComparison.Ordinal);
        Assert.True(defaultExport >= 0, "shim must default-export the plugin for the Kilo loader");
        Assert.Equal(-1, content.IndexOf("export default", defaultExport + 1, StringComparison.Ordinal));
        int namedExport = content.IndexOf("export const KyberArbiter", StringComparison.Ordinal);
        Assert.True(
            namedExport >= 0 && defaultExport > namedExport,
            "default export must follow the named export it references");
    }

    [Fact]
    public void Render_Pi_ThrowsInsteadOfEmittingAnOpenCodeShapedBody()
    {
        // Pi's Arbiter is rendered by PiRenderer.RenderArbiterExtension (Pi API,
        // pi.on tool_call/tool_result), never by this Bun/OpenCode shaped shim.
        // Default-exporting the Plugin body for "pi" would bind directory to
        // undefined under the Pi host and register no Pi hooks: fail-open, the
        // same silent-never-loads class this generator exists to fix.
        Assert.Throws<ArgumentException>(() => ArbiterPluginShim.Render("pi"));
    }

    [Fact]
    public void Render_UnknownHarnessToken_ThrowsInsteadOfGuessingALoaderShape()
    {
        Assert.Throws<ArgumentException>(() => ArbiterPluginShim.Render("warp"));
    }

    [Fact]
    public void Render_Kilo_ProjectScope_KeepsTheOneXServerBody()
    {
        // Kilo is an OpenCode fork on the 1.x plugin API: the server function returns the
        // hook object, which carries the writable output.args/output.output. The 2.x
        // ctx.tool.hook registration must never leak into this render.
        string content = ArbiterPluginShim.Render("kilo", SquadDeploymentScope.Project);

        Assert.Contains(
            "export const KyberArbiter: Plugin = async ({ directory }) => ({",
            content,
            StringComparison.Ordinal);
        Assert.Contains("\"tool.execute.before\": async (input, output) => {", content, StringComparison.Ordinal);
        Assert.Contains("\"tool.execute.after\": async (input, output) => {", content, StringComparison.Ordinal);
        Assert.Contains("output.args = decision.args;", content, StringComparison.Ordinal);
        Assert.Contains("output.output = (output.output ?? \"\") + \"\\n\" + reason;", content, StringComparison.Ordinal);
        Assert.DoesNotContain("ctx.tool.hook", content, StringComparison.Ordinal);
        Assert.True(
            content.EndsWith(
                "});\nexport default {\n  id: \"kyber-arbiter\",\n  server: KyberArbiter,\n};",
                StringComparison.Ordinal),
            "Kilo's project-scope default export must stay the 1.x { id, server } object");
    }

    [Fact]
    public async Task RenderAsync_Shim_AssignsArgsAndAppendsOutputOnBlock()
    {
        string content = await ShimContentAsync();

        Assert.Contains("output.args", content, StringComparison.Ordinal);
        Assert.Contains("output.output", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_Shim_BlocksWhenNoRepositoryRootResolves()
    {
        // A host whose cwd is not the repo leaves the shim with no repository
        // root. The shim must throw a block with a clear reason instead of
        // spawning the hook, so the failure reads as a refusal rather than a
        // crash that fails closed with KW-ARB-HOOK-001.
        string content = await ShimContentAsync();

        Assert.Contains("throw", content, StringComparison.Ordinal);
        Assert.Contains("root", content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(".kyber-weave", content, StringComparison.Ordinal);

        int rootGuard = content.IndexOf("root", StringComparison.OrdinalIgnoreCase);
        int spawn = content.IndexOf("Bun.spawn", StringComparison.Ordinal);
        Assert.True(
            rootGuard >= 0 && spawn > rootGuard,
            "shim must resolve the repository root before spawning the hook so an unresolvable root blocks");
    }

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

        Assert.DoesNotContain(result.Files, f => f.RelativePath == ShimFilePath);
        Assert.DoesNotContain(result.Files, f => f.RelativePath.EndsWith("kyber-arbiter.ts", StringComparison.Ordinal));
    }
}
