using System.Text;
using System.Text.Json.Nodes;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using KyberWeave.Tests.Fixtures;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// With the Arbiter off, every harness whose hook can rewrite a dispatch still gets the dispatch hook, at project and
/// at user scope, and none of the file or worker guards, which run on every tool call.
/// </summary>
public sealed class ArbiterOffHookInstallRenderingTests : IDisposable
{
    private readonly ArbiterSquadFixture _fixture = ArbiterSquadFixture.CreateInMemory(new InMemoryFileSystem());

    public void Dispose() => _fixture.Dispose();

    public static TheoryData<SquadTarget, SquadDeploymentScope, string> Harnesses => new()
    {
        { SquadTarget.Claude, SquadDeploymentScope.Global, "claude" },
        { SquadTarget.Codex, SquadDeploymentScope.Project, "codex" },
        { SquadTarget.Codex, SquadDeploymentScope.Global, "codex" },
        { SquadTarget.Copilot, SquadDeploymentScope.Global, "copilot-cli" },
        { SquadTarget.Cursor, SquadDeploymentScope.Project, "cursor" },
        { SquadTarget.Cursor, SquadDeploymentScope.Global, "cursor" },
        { SquadTarget.Devin, SquadDeploymentScope.Project, "devin" },
        { SquadTarget.Devin, SquadDeploymentScope.Global, "devin" },
        { SquadTarget.Antigravity, SquadDeploymentScope.Project, "antigravity" },
        { SquadTarget.Antigravity, SquadDeploymentScope.Global, "antigravity" },
        { SquadTarget.Factory, SquadDeploymentScope.Project, "factory" },
        { SquadTarget.Factory, SquadDeploymentScope.Global, "factory" },
        { SquadTarget.Kilo, SquadDeploymentScope.Project, "kilo" },
        { SquadTarget.Kilo, SquadDeploymentScope.Global, "kilo" },
        { SquadTarget.OpenCode, SquadDeploymentScope.Project, "opencode" },
        { SquadTarget.OpenCode, SquadDeploymentScope.Global, "opencode" },
        { SquadTarget.Pi, SquadDeploymentScope.Project, "pi" },
        { SquadTarget.Pi, SquadDeploymentScope.Global, "pi" },
        { SquadTarget.CommandCode, SquadDeploymentScope.Project, "commandcode" },
        { SquadTarget.CommandCode, SquadDeploymentScope.Global, "commandcode" },
    };

    [Theory]
    [MemberData(nameof(Harnesses))]
    public async Task RenderAsync_ArbiterOff_InstallsTheDispatchHookAndNoGuard(
        SquadTarget target, SquadDeploymentScope scope, string harness)
    {
        SquadRenderResult result = await _fixture.Registry([Renderer(target)]).RenderAsync(new SquadRenderRequest(
            SourceDirectory: _fixture.Path,
            Targets: [target],
            Scope: scope,
            GlobalRoots: new FixedGlobalRoots(_fixture.Path),
            Arbiter: new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: 5)).Prepared(_fixture));
        Assert.True(result.Success, string.Join("; ", result.Errors));

        List<SquadRenderedBlockEntry> entries = [.. (result.Blocks ?? []).SelectMany(block => block.Entries)];
        List<string> hooks =
        [
            .. entries.Select(entry => entry.Entry.ToJsonString()),
            .. result.Files
                .Where(file => Path.GetFileName(file.RelativePath).StartsWith("kyber-arbiter.", StringComparison.Ordinal))
                .Select(file => Encoding.UTF8.GetString(file.Content.Span)),
        ];

        Assert.Contains(hooks, hook => hook.Contains("kyber-weave-arbiter", StringComparison.Ordinal)
            && hook.Contains(harness, StringComparison.Ordinal));
        Assert.DoesNotContain(hooks, hook => hook.Contains("worker-guard", StringComparison.Ordinal));
        Assert.DoesNotContain(hooks, hook => hook.Contains("\"*\"", StringComparison.Ordinal));
        Assert.DoesNotContain(entries, entry => entry.Container is "SessionStart" or "SessionEnd" or "SubagentStop");
        Assert.DoesNotContain(result.Degradations, record => record.Code == "arbiter-not-enforced");
    }

    private static ISquadRenderer Renderer(SquadTarget target) => target switch
    {
        SquadTarget.Claude => new ClaudeRenderer(),
        SquadTarget.Codex => new CodexRenderer(),
        SquadTarget.Copilot => new CopilotRenderer(),
        SquadTarget.Cursor => new CursorRenderer(),
        SquadTarget.Devin => new DevinRenderer(),
        SquadTarget.Antigravity => new AntigravityRenderer(),
        SquadTarget.Factory => new FactoryRenderer(),
        SquadTarget.Kilo => new KiloRenderer(),
        SquadTarget.OpenCode => new OpenCodeRenderer(),
        SquadTarget.Pi => new PiRenderer(),
        SquadTarget.CommandCode => new CommandCodeRenderer(),
        _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Not a harness this test covers."),
    };

    private sealed class FixedGlobalRoots(string root) : ISquadGlobalRootResolver
    {
        public string ResolveGlobalRoot(SquadTarget target) => Path.Combine(root, SquadTargetCatalog.GetToken(target));
    }
}
