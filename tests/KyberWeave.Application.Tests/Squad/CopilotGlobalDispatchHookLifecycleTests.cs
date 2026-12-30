using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Testing.Squad;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// The user-level Copilot hook that inserts a worker's task prompt, through a whole global install with the Arbiter
/// off: install writes it, and uninstall removes it. The shipped source and the real renderer run in memory.
/// </summary>
public sealed class CopilotGlobalDispatchHookLifecycleTests
{
    private readonly InMemorySquadState _state = new();
    private readonly string _root;
    private readonly string _source;
    private readonly SquadGlobalRoots _roots;

    public CopilotGlobalDispatchHookLifecycleTests()
    {
        _root = _state.UserPaths.HomeDirectory;
        _source = Path.Combine(_state.Files.Root, "work", "products", "kyber-squad");
        _roots = new SquadGlobalRoots(_ => null, _root);
        _ = CanonicalSquadTree.CopyInto(_state.Files, _source);
    }

    [Fact]
    public async Task AGlobalInstallWithTheArbiterOff_WritesTheHook_AndUninstallRemovesIt()
    {
        string hookPath = Path.Combine(_roots.ResolveGlobalRoot(SquadTarget.Copilot), "hooks", "kyber-arbiter.json");
        using FakeSquadReleaseSource release = FakeSquadReleaseSource.FromDirectory(_source, _state.Files);
        SquadLifecycleService lifecycle = SquadTestCommands.InMemoryLifecycle(
            _state,
            release,
            new SquadRendererRegistry(
                [new CopilotRenderer()], new InMemorySquadServices(_state.Files).RenderInputReader()),
            _roots);

        SquadLifecycleResult install = await lifecycle.InstallAsync(new SquadInstallRequest(
            _root,
            SquadDeploymentScope.Global,
            [SquadTarget.Copilot],
            Version: "1.2.3",
            Arbiter: new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: 30)));

        Assert.True(install.Success, string.Join("; ", install.Errors ?? []));
        Assert.Contains(
            "kyber-weave-arbiter hook --harness copilot-cli --scope global",
            _state.Files.ReadAllText(hookPath),
            StringComparison.Ordinal);

        SquadLifecycleResult uninstall = await lifecycle.UninstallAsync(
            new SquadUninstallRequest(_root, SquadDeploymentScope.Global));

        Assert.True(uninstall.Success, string.Join("; ", uninstall.Errors ?? []));
        Assert.False(_state.Files.FileExists(hookPath), "Uninstall left the dispatch hook behind.");
    }
}
