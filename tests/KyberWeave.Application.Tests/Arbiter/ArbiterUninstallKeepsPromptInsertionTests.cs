using System.Text;
using KyberWeave.Application.Arbiter;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Arbiter;

/// <summary>
/// Uninstalling the Arbiter keeps the hooks Squad installs with the Arbiter off, which insert a worker's task prompt,
/// and records the target in <c>arbiter.disabled-targets</c> so those same hooks no longer judge anything.
/// </summary>
public sealed class ArbiterUninstallKeepsPromptInsertionTests
{
    private const string Home = "/kw/home";
    private const string ProjectRoot = "/kw/work/repo";
    private const string StateDirectory = "/kw/state";
    private const string Digest = "0000000000000000000000000000000000000000000000000000000000000000";
    private const string ProjectConfig = ProjectRoot + "/.kyber-weave/kyber-weave.yml";
    private const string UserConfig = Home + "/.kyber-weave/kyber-weave.yml";
    private const string CopilotGlobalHook = Home + "/.copilot/hooks/kyber-arbiter.json";

    private readonly InMemoryFileSystem _files = new();
    private readonly FakeProcessEnvironment _environment = new(currentDirectory: ProjectRoot, homeDirectory: Home);

    public ArbiterUninstallKeepsPromptInsertionTests()
    {
        _files.CreateDirectory(ProjectRoot + "/.kyber-weave");
        _files.CreateDirectory(Home + "/.kyber-weave");
        _files.CreateDirectory(Home + "/.copilot/hooks");
        _files.CreateDirectory(StateDirectory);
        _files.WriteAllText(StateDirectory + "/receipt.json", "{}");
    }

    [Theory]
    [InlineData("copilot", ".github/hooks/kyber-arbiter.json")]
    [InlineData("kilo", ".kilo/plugin/kyber-arbiter.ts")]
    [InlineData("opencode", ".opencode/plugins/kyber-arbiter.ts")]
    [InlineData("pi", ".pi/extensions/kyber-arbiter.ts")]
    [InlineData("commandcode", ".commandcode/mods/kyber-arbiter.ts")]
    public void UninstallProject_KeepsThePromptInsertionFile_AndTurnsTheArbiterOffForTheTarget(
        string target, string relativePath)
    {
        string path = ProjectRoot + "/" + relativePath;
        _files.CreateDirectory(Path.GetDirectoryName(path)!);
        _files.WriteAllText(path, "// prompt insertion");
        _files.WriteAllText(ProjectConfig, "arbiter:\n  enabled: true\n");
        FakeSquadStateStore store = ProjectStore([new SquadOwnedFile(relativePath, Digest, target, Adopted: false)]);
        ArbiterUninstaller uninstaller = Uninstaller(store);
        SquadTargetCatalog.TryResolve(target, out SquadTarget parsed);
        Assert.True(uninstaller.HasDeployment(ProjectRoot, parsed, SquadDeploymentScope.Project));

        uninstaller.Uninstall(ProjectRoot, SquadDeploymentScope.Project, target);

        Assert.True(_files.FileExists(path), "Squad's prompt insertion was deleted.");
        Assert.Contains(store.ReadReceipt(ProjectRoot, SquadDeploymentScope.Project)!.Files, f => f.RelativePath == relativePath);
        Assert.Equal([target], ArbiterDisabledTargets.Read(_files, ProjectConfig));
        Assert.False(uninstaller.HasDeployment(ProjectRoot, parsed, SquadDeploymentScope.Project));
    }

    [Theory]
    [InlineData("codex", SquadHookBlockFormat.Codex)]
    [InlineData("cursor", SquadHookBlockFormat.Cursor)]
    public void UninstallProject_KeepsThePromptInsertionBlock(string target, SquadHookBlockFormat format)
    {
        string relativePath = SquadHookJsonBlock.RelativePath(format);
        string path = ProjectRoot + "/" + relativePath;
        _files.CreateDirectory(Path.GetDirectoryName(path)!);
        const string Content = """{"hooks":{"preToolUse":[{"command":"kyber-weave-arbiter hook --harness cursor"}]}}""";
        _files.WriteAllText(path, Content);
        _files.WriteAllText(ProjectConfig, "arbiter:\n  enabled: true\n");
        FakeSquadStateStore store = ProjectStore([], [new SquadOwnedBlock(relativePath, target, CreatedFile: true, [])]);

        Uninstaller(store).Uninstall(ProjectRoot, SquadDeploymentScope.Project, target);

        Assert.Equal(Content, _files.ReadAllText(path));
        Assert.Single(store.ReadReceipt(ProjectRoot, SquadDeploymentScope.Project)!.Blocks);
        Assert.Equal([target], ArbiterDisabledTargets.Read(_files, ProjectConfig));
    }

    [Fact]
    public void UninstallGlobal_KeepsTheCopilotPromptHook_WithoutTheWorkerGuard()
    {
        _files.WriteAllText(CopilotGlobalHook, CopilotHooks(includeWorkerGuard: true));
        _files.WriteAllText(UserConfig, "arbiter:\n  enabled: true\n  global:\n    targets:\n      - copilot\n");
        FakeSquadStateStore store = GlobalStore();

        Uninstaller(store).Uninstall(Home, SquadDeploymentScope.Global, "copilot");

        string content = _files.ReadAllText(CopilotGlobalHook);
        Assert.DoesNotContain("worker-guard", content, StringComparison.Ordinal);
        Assert.True(ArbiterPromptHooks.UserCopilotHookInsertsPrompt(_files, _environment, CopilotGlobalHook));
        SquadOwnedFile owned = Assert.Single(store.ReadReceipt(Home, SquadDeploymentScope.Global)!.Files);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(content))), owned.Sha256);
        Assert.Equal(["copilot"], ArbiterDisabledTargets.Read(_files, UserConfig));
        Assert.False(Uninstaller(store).HasDeployment(Home, SquadTarget.Copilot, SquadDeploymentScope.Global));
    }

    /// <summary>
    /// The user-level hook Squad wrote with the Arbiter off is not an Arbiter install, so there is nothing to uninstall.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("arbiter:\n  enabled: false\n")]
    public void HasDeployment_AUserHookTheArbiterNeverTurnedOn_IsNotADeployment(string? config)
    {
        _files.WriteAllText(CopilotGlobalHook, CopilotHooks(includeWorkerGuard: false));
        if (config is not null)
        {
            _files.WriteAllText(UserConfig, config);
        }

        Assert.False(Uninstaller(GlobalStore()).HasDeployment(Home, SquadTarget.Copilot, SquadDeploymentScope.Global));
        Assert.False(Uninstaller(new FakeSquadStateStore(new FakeSquadUserPaths(Home), _files))
            .HasDeployment(Home, SquadTarget.Copilot, SquadDeploymentScope.Global));
    }

    /// <summary>A worker guard is the Arbiter's whatever the configuration says, with or without a receipt.</summary>
    [Fact]
    public void HasDeployment_AWorkerGuardLeftWithTheArbiterOff_IsADeployment()
    {
        _files.WriteAllText(CopilotGlobalHook, CopilotHooks(includeWorkerGuard: true));
        _files.WriteAllText(UserConfig, "arbiter:\n  enabled: false\n");
        FakeSquadStateStore unreceipted = new(new FakeSquadUserPaths(Home), _files);

        Assert.True(Uninstaller(GlobalStore()).HasDeployment(Home, SquadTarget.Copilot, SquadDeploymentScope.Global));
        Assert.True(Uninstaller(unreceipted).HasDeployment(Home, SquadTarget.Copilot, SquadDeploymentScope.Global));
    }

    private static string CopilotHooks(bool includeWorkerGuard) =>
        Encoding.UTF8.GetString(CopilotRenderer.RenderCliHooksFile(
            10, SquadDeploymentScope.Global, "hooks/kyber-arbiter.json", includeWorkerGuard).Content.Span);

    private FakeSquadStateStore GlobalStore()
    {
        FakeSquadStateStore store = new(new FakeSquadUserPaths(Home), _files);
        store.AddStateDirectory(Home, SquadDeploymentScope.Global, StateDirectory);
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v2",
            SquadDeploymentScope.Global,
            Home,
            DateTimeOffset.UnixEpoch,
            [],
            [new SquadOwnedFile("hooks/kyber-arbiter.json", Digest, "copilot", Adopted: false)]));
        return store;
    }

    private FakeSquadStateStore ProjectStore(
        IReadOnlyList<SquadOwnedFile> files, IReadOnlyList<SquadOwnedBlock>? blocks = null)
    {
        FakeSquadStateStore store = new(new FakeSquadUserPaths(Home), _files);
        store.AddStateDirectory(ProjectRoot, SquadDeploymentScope.Project, StateDirectory);
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Project,
            ProjectRoot,
            DateTimeOffset.UnixEpoch,
            [],
            files)
        {
            Blocks = blocks ?? [],
        });
        return store;
    }

    private ArbiterUninstaller Uninstaller(FakeSquadStateStore store) =>
        new(store, new FakeSquadGlobalRootResolver(Home), _files, new NoUserTargets(), _environment, new FakePathResolver(_files));

    private sealed class NoUserTargets : IUserHostConfigStore
    {
        public string EnsureUserConfig(string home) => string.Empty;

        public void WriteGlobalTargets(string home, IReadOnlyList<string> targets)
        {
        }

        public void RemoveGlobalTarget(string home, string target)
        {
        }

        public IReadOnlyList<string> ReadGlobalTargets(string home) => [];
    }
}
