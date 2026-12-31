using KyberWeave.Application.Arbiter;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Arbiter;

/// <summary>
/// The uninstaller over the shared path, file-system, environment and state fakes: the root it works in is the one the
/// test's working directory names, and the files it removes are the ones in memory.
/// </summary>
public sealed class ArbiterUninstallerSeamsTests
{
    private const string WorkingDirectory = "/kw/work";
    private const string Home = "/kw/home";
    private const string ProjectRoot = "/kw/work/repo";
    private const string OwnedFile = ".kilo/plugin/kyber-arbiter.ts";
    private const string StateDirectory = "/kw/state";
    private const string Digest = "0000000000000000000000000000000000000000000000000000000000000000";

    private readonly InMemoryFileSystem _files = new();
    private readonly FakePathResolver _paths;
    private readonly FakeProcessEnvironment _environment = new(currentDirectory: WorkingDirectory, homeDirectory: Home);

    public ArbiterUninstallerSeamsTests()
    {
        _files.CreateDirectory(WorkingDirectory);
        _files.CreateDirectory(Home);
        _files.CreateDirectory("/kw/work/repo/.kilo/plugin");
        _files.CreateDirectory(StateDirectory);
        _paths = new FakePathResolver(_files);
    }

    /// <summary>
    /// A relative root is resolved against the working directory the environment seam names, so the file the target
    /// owns is found and removed. Before the class took the path seam it resolved the root against the process's own
    /// working directory, and a test could only prove this by starting in the directory it wanted.
    /// </summary>
    [Fact]
    public void Uninstall_RemovesTheOwnedFileUnderTheRootResolvedFromTheInjectedWorkingDirectory()
    {
        _files.WriteAllText(ProjectRoot + "/" + OwnedFile, "// kyber-arbiter");

        Uninstaller(Store()).Uninstall("repo", SquadDeploymentScope.Project, "kilo");

        Assert.False(_files.FileExists(ProjectRoot + "/" + OwnedFile), "The target's owned file was left behind.");
    }

    /// <summary>
    /// A receipt that owns the file is honoured, and a receipt left with nothing of this target is removed with it,
    /// through the state directory the store answers.
    /// </summary>
    [Fact]
    public void Uninstall_DeletesTheReceiptWhenNoOtherTargetRemains()
    {
        const string modelTargets = "artifacts/arbiter/model-targets.kilo.json";
        _files.CreateDirectory(ProjectRoot + "/artifacts/arbiter");
        _files.WriteAllText(ProjectRoot + "/" + modelTargets, "{}");
        _files.WriteAllText(StateDirectory + "/receipt.json", "{}");
        FakeSquadStateStore store = new(new FakeSquadUserPaths(Home), _files);
        store.AddStateDirectory(ProjectRoot, SquadDeploymentScope.Project, StateDirectory);
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Project,
            ProjectRoot,
            DateTimeOffset.UnixEpoch,
            [],
            [new SquadOwnedFile(modelTargets, Digest, "kilo", Adopted: false)]));

        Uninstaller(store).Uninstall(ProjectRoot, SquadDeploymentScope.Project, "kilo");

        Assert.False(_files.FileExists(ProjectRoot + "/" + modelTargets), "The target's owned file was left behind.");
        Assert.False(_files.FileExists(StateDirectory + "/receipt.json"), "The receipt with nothing left was kept.");
        Assert.Null(store.ReadReceipt(ProjectRoot, SquadDeploymentScope.Project));
    }

    /// <summary>
    /// A registered project spelled by a relative path is the project being asked about, so a receipt that holds only
    /// this target's files does not read as another target's deployment.
    /// </summary>
    [Fact]
    public void AnotherTargetIsDeployed_TreatsTheRegisteredProjectAsCurrent_WhateverItsSpelling()
    {
        FakeSquadStateStore store = Store();
        store.AddProject(new SquadProjectRegistryEntry(ProjectRoot, ProjectRoot, DateTimeOffset.UnixEpoch, [], Stale: false, StaleReason: null));
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Project,
            ProjectRoot,
            DateTimeOffset.UnixEpoch,
            [],
            [new SquadOwnedFile(OwnedFile, Digest, "kilo", Adopted: false)]));

        bool another = Uninstaller(store).AnotherTargetIsDeployed("repo", SquadTarget.Kilo);

        Assert.False(another, "The project's own Kilo files were read as another target's deployment.");
    }

    /// <summary>
    /// On a volume that keeps names apart, <c>/repo</c> and <c>/REPO</c> are two projects: the one under <c>/REPO</c>
    /// must not be read as the registered project, or another target's deployment goes unseen.
    /// </summary>
    [Fact]
    public void AnotherTargetIsDeployed_TreatsADifferentlyCasedRootAsAnotherProject_OnACaseSensitiveVolume()
    {
        InMemoryFileSystem files = new(caseSensitive: true);
        files.CreateDirectory("/repo");
        FakeSquadStateStore store = Store();
        store.AddProject(new SquadProjectRegistryEntry("/repo", "/repo", DateTimeOffset.UnixEpoch, [], Stale: false, StaleReason: null));
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Project,
            "/repo",
            DateTimeOffset.UnixEpoch,
            [],
            [new SquadOwnedFile(OwnedFile, Digest, "kilo", Adopted: false)]));
        ArbiterUninstaller uninstaller = new(
            store,
            new FakeSquadGlobalRootResolver(Home),
            files,
            new NoGlobalTargets(),
            _environment,
            new FakePathResolver(files));

        bool another = uninstaller.AnotherTargetIsDeployed("/REPO", SquadTarget.Kilo);

        Assert.True(another, "A different project's Kilo files were read as the current project's own.");
    }

    /// <summary>
    /// The project's own receipt is read at the root the environment seam resolves, so a project the registry does not
    /// list still reports another target's deployment when its receipt names one.
    /// </summary>
    [Fact]
    public void AnotherTargetIsDeployed_ReadsTheCurrentProjectsReceiptThroughTheResolvedRoot()
    {
        FakeSquadStateStore store = Store();
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Project,
            ProjectRoot,
            DateTimeOffset.UnixEpoch,
            [],
            [new SquadOwnedFile(OwnedFile, Digest, "claude", Adopted: false)]));

        bool another = Uninstaller(store).AnotherTargetIsDeployed("repo", SquadTarget.Kilo);

        Assert.True(another, "The project's own receipt names another target and was not read.");
    }

    /// <summary>
    /// The state fake reads a receipt the way the store does: once the receipt file is gone the receipt is gone, so a
    /// test that removes a deployment cannot be answered from memory afterwards.
    /// </summary>
    [Fact]
    public void ReadReceipt_AnswersNoReceiptOnceTheReceiptFileIsGone()
    {
        FakeSquadStateStore store = new(new FakeSquadUserPaths(Home), _files);
        store.AddStateDirectory(ProjectRoot, SquadDeploymentScope.Project, StateDirectory);
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Project,
            ProjectRoot,
            DateTimeOffset.UnixEpoch,
            [],
            []));
        _files.WriteAllText(StateDirectory + "/receipt.json", "{}");
        Assert.NotNull(store.ReadReceipt(ProjectRoot, SquadDeploymentScope.Project));

        _files.DeleteFile(StateDirectory + "/receipt.json");

        Assert.Null(store.ReadReceipt(ProjectRoot, SquadDeploymentScope.Project));
    }

    /// <summary>
    /// A global receipt is the Squad deployment's receipt, so uninstalling one harness removes only
    /// the Arbiter's own plugin file: the Squad agents and skills stay on disk and in the receipt,
    /// and another target's entries are untouched.
    /// </summary>
    [Fact]
    public void UninstallGlobal_RemovesOnlyTheArbitersPluginFile_KeepingSquadAgentsAndSkills()
    {
        const string openCodeRoot = Home + "/.opencode";
        string pluginPath = openCodeRoot + "/plugins/kyber-arbiter.ts";
        _files.CreateDirectory(openCodeRoot + "/agents");
        _files.CreateDirectory(openCodeRoot + "/skills/review");
        _files.CreateDirectory(openCodeRoot + "/plugins");
        _files.CreateDirectory(Home + "/.claude/agents");
        _files.WriteAllText(openCodeRoot + "/agents/conductor.md", "conductor agent");
        _files.WriteAllText(openCodeRoot + "/agents/architect.md", "architect agent");
        _files.WriteAllText(openCodeRoot + "/skills/review/SKILL.md", "review skill");
        _files.WriteAllText(pluginPath, "// kyber-arbiter");
        _files.WriteAllText(Home + "/.claude/agents/conductor.md", "claude conductor");
        string modelTargets = Home + "/.kyber-weave/arbiter/model-targets.opencode.json";
        _files.CreateDirectory(Home + "/.kyber-weave/arbiter");
        _files.WriteAllText(modelTargets, "{}");

        FakeSquadStateStore store = GlobalStore();
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Global,
            Home,
            DateTimeOffset.UnixEpoch,
            [],
            [
                FileEntry("agents/conductor.md", "opencode"),
                FileEntry("agents/architect.md", "opencode"),
                FileEntry("skills/review/SKILL.md", "opencode"),
                FileEntry("plugins/kyber-arbiter.ts", "opencode"),
                FileEntry(".kyber-weave/arbiter/model-targets.opencode.json", "opencode"),
                FileEntry("agents/conductor.md", "claude"),
            ]));

        Uninstaller(store).Uninstall(Home, SquadDeploymentScope.Global, "opencode");

        Assert.True(_files.FileExists(pluginPath), "The plugin that inserts the task prompt was deleted.");
        Assert.False(_files.FileExists(modelTargets), "The Arbiter's model-targets file was left behind.");
        Assert.True(_files.FileExists(openCodeRoot + "/agents/conductor.md"), "A Squad agent was deleted.");
        Assert.True(_files.FileExists(openCodeRoot + "/agents/architect.md"), "A Squad agent was deleted.");
        Assert.True(_files.FileExists(openCodeRoot + "/skills/review/SKILL.md"), "A Squad skill was deleted.");
        Assert.True(_files.FileExists(Home + "/.claude/agents/conductor.md"), "Another target's file was deleted.");

        SquadReceipt receipt = Assert.IsType<SquadReceipt>(
            store.ReadReceipt(Home, SquadDeploymentScope.Global));
        Assert.Contains(receipt.Files, file => file.RelativePath == "plugins/kyber-arbiter.ts");
        Assert.DoesNotContain(receipt.Files, file => file.RelativePath.Contains("model-targets", StringComparison.Ordinal));
        Assert.Contains(receipt.Files, file => file.Target == "opencode" && file.RelativePath == "agents/conductor.md");
        Assert.Contains(receipt.Files, file => file.Target == "opencode" && file.RelativePath == "skills/review/SKILL.md");
        Assert.Contains(receipt.Files, file => file.Target == "claude" && file.RelativePath == "agents/conductor.md");
    }

    /// <summary>
    /// A target whose Arbor hooks live in a shared settings file keeps its Squad agents while the
    /// command cuts only the guard hooks from that target's block. The hook that inserts the task prompt stays recorded.
    /// </summary>
    [Fact]
    public void UninstallGlobal_CutsTheTargetsGuardHooks_KeepingThePromptHookAndSquadAgents()
    {
        const string claudeRoot = Home + "/.claude";
        string settingsPath = claudeRoot + "/settings.json";
        _files.CreateDirectory(claudeRoot + "/agents");
        _files.CreateDirectory(claudeRoot + "/skills/review");
        _files.WriteAllText(claudeRoot + "/agents/conductor.md", "conductor agent");
        _files.WriteAllText(claudeRoot + "/skills/review/SKILL.md", "review skill");
        _files.WriteAllText(
            settingsPath,
            """
            {"hooks":{"PreToolUse":[{"matcher":"^(Agent|Task)$","hooks":[{"type":"command","command":"kyber-weave-arbiter hook --harness claude"}]},{"matcher":"*","hooks":[{"type":"command","command":"kyber-weave-arbiter worker-guard --harness claude"}]}]}}
            """);

        FakeSquadStateStore store = GlobalStore();
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Global,
            Home,
            DateTimeOffset.UnixEpoch,
            [],
            [
                FileEntry("agents/conductor.md", "claude"),
                FileEntry("skills/review/SKILL.md", "claude"),
            ])
        {
            Blocks = [new SquadOwnedBlock("settings.json", "claude", CreatedFile: false, [])],
        });

        Uninstaller(store).Uninstall(Home, SquadDeploymentScope.Global, "claude");

        Assert.True(_files.FileExists(claudeRoot + "/agents/conductor.md"), "A Squad agent was deleted.");
        Assert.True(_files.FileExists(settingsPath), "The shared settings file was deleted.");
        string settings = _files.ReadAllText(settingsPath);
        Assert.Contains("kyber-weave-arbiter hook --harness claude", settings, StringComparison.Ordinal);
        Assert.DoesNotContain("worker-guard", settings, StringComparison.Ordinal);

        SquadReceipt receipt = Assert.IsType<SquadReceipt>(
            store.ReadReceipt(Home, SquadDeploymentScope.Global));
        Assert.Equal("claude", Assert.Single(receipt.Blocks).Target);
        Assert.Contains(receipt.Files, file => file.RelativePath == "agents/conductor.md");
    }

    /// <summary>
    /// At project scope the Squad agent and skill files and the plugin that inserts the task prompt stay on disk and
    /// stay recorded, while the Arbiter's model-targets file is deleted.
    /// </summary>
    [Fact]
    public void UninstallProject_KeepsThePromptPlugin_AndSquadFiles_RemovingTheModelTargets()
    {
        string pluginPath = ProjectRoot + "/.opencode/plugins/kyber-arbiter.ts";
        _files.CreateDirectory(ProjectRoot + "/.opencode/agents");
        _files.CreateDirectory(ProjectRoot + "/.opencode/skills/review");
        _files.CreateDirectory(ProjectRoot + "/.opencode/plugins");
        _files.CreateDirectory(ProjectRoot + "/.claude/agents");
        _files.WriteAllText(ProjectRoot + "/.opencode/agents/conductor.md", "conductor agent");
        _files.WriteAllText(ProjectRoot + "/.opencode/skills/review/SKILL.md", "review skill");
        _files.WriteAllText(pluginPath, "// kyber-arbiter");
        _files.WriteAllText(ProjectRoot + "/.claude/agents/conductor.md", "claude conductor");
        string modelTargets = ProjectRoot + "/artifacts/arbiter/model-targets.opencode.json";
        _files.CreateDirectory(ProjectRoot + "/artifacts/arbiter");
        _files.WriteAllText(modelTargets, "{}");
        _files.CreateDirectory(ProjectRoot + "/.kyber-weave");
        _files.WriteAllText(ProjectRoot + "/.kyber-weave/kyber-weave.yml", "arbiter:\n  enabled: true\n");

        FakeSquadStateStore store = new(new FakeSquadUserPaths(Home), _files);
        store.AddStateDirectory(ProjectRoot, SquadDeploymentScope.Project, StateDirectory);
        _files.WriteAllText(StateDirectory + "/receipt.json", "{}");
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Project,
            ProjectRoot,
            DateTimeOffset.UnixEpoch,
            [],
            [
                FileEntry(".opencode/agents/conductor.md", "opencode"),
                FileEntry(".opencode/skills/review/SKILL.md", "opencode"),
                FileEntry(".opencode/plugins/kyber-arbiter.ts", "opencode"),
                FileEntry("artifacts/arbiter/model-targets.opencode.json", "opencode"),
                FileEntry(".claude/agents/conductor.md", "claude"),
            ]));

        Uninstaller(store).Uninstall(ProjectRoot, SquadDeploymentScope.Project, "opencode");

        Assert.True(_files.FileExists(pluginPath), "The plugin that inserts the task prompt was deleted.");
        Assert.False(_files.FileExists(modelTargets), "The Arbiter's project model-targets file was left behind.");
        Assert.True(_files.FileExists(ProjectRoot + "/.opencode/agents/conductor.md"), "A Squad agent was deleted.");
        Assert.True(
            _files.FileExists(ProjectRoot + "/.opencode/skills/review/SKILL.md"),
            "A Squad skill was deleted.");

        SquadReceipt receipt = Assert.IsType<SquadReceipt>(
            store.ReadReceipt(ProjectRoot, SquadDeploymentScope.Project));
        Assert.Contains(receipt.Files, file => file.RelativePath == ".opencode/plugins/kyber-arbiter.ts");
        Assert.DoesNotContain(receipt.Files, file => file.RelativePath.StartsWith("artifacts/", StringComparison.Ordinal));
        Assert.Contains(receipt.Files, file => file.RelativePath == ".opencode/agents/conductor.md");
        Assert.Contains(receipt.Files, file => file.RelativePath == ".opencode/skills/review/SKILL.md");
        Assert.Contains(receipt.Files, file => file.Target == "claude");
    }

    /// <summary>The global receipt is deleted only when it held nothing but the Arbiter's own entries.</summary>
    [Fact]
    public void UninstallGlobal_DeletesTheReceiptWhenOnlyArbiterEntriesRemain()
    {
        string modelTargets = Home + "/.kyber-weave/arbiter/model-targets.opencode.json";
        _files.CreateDirectory(Home + "/.kyber-weave/arbiter");
        _files.WriteAllText(modelTargets, "{}");

        FakeSquadStateStore store = GlobalStore();
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Global,
            Home,
            DateTimeOffset.UnixEpoch,
            [],
            [FileEntry(".kyber-weave/arbiter/model-targets.opencode.json", "opencode")]));

        Uninstaller(store).Uninstall(Home, SquadDeploymentScope.Global, "opencode");

        Assert.False(_files.FileExists(modelTargets), "The Arbiter's model-targets file was left behind.");
        Assert.False(_files.FileExists(StateDirectory + "/receipt.json"), "An empty receipt was kept.");
        Assert.Null(store.ReadReceipt(Home, SquadDeploymentScope.Global));
    }

    /// <summary>
    /// A global receipt that lists only Squad agents is not an Arbiter deployment, so the command
    /// must not offer to uninstall an Arbiter that was never there.
    /// </summary>
    [Fact]
    public void HasDeployment_Global_DoesNotCountSquadAgentFilesAsAnArbiterDeployment()
    {
        FakeSquadStateStore store = GlobalStore();
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Global,
            Home,
            DateTimeOffset.UnixEpoch,
            [],
            [FileEntry("agents/conductor.md", "opencode")]));

        bool deployed = Uninstaller(store).HasDeployment(Home, SquadTarget.OpenCode, SquadDeploymentScope.Global);

        Assert.False(deployed, "The Squad's own agent file was read as an Arbiter deployment.");
    }

    /// <summary>A model-targets file another target's Arbiter left is still that target's deployment.</summary>
    [Fact]
    public void AnotherTargetIsDeployed_CountsAnotherTargetsModelTargetsFile()
    {
        FakeSquadStateStore store = Store();
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Project,
            ProjectRoot,
            DateTimeOffset.UnixEpoch,
            [],
            [FileEntry("artifacts/arbiter/model-targets.opencode.json", "opencode")]));

        bool another = Uninstaller(store).AnotherTargetIsDeployed(ProjectRoot, SquadTarget.Claude);

        Assert.True(another, "Another target's Arbiter model-targets file was not read as its deployment.");
    }

    /// <summary>
    /// A receipt that lists only another target's Squad agents is not that target's Arbiter
    /// deployment, so this uninstall is not refused on its account.
    /// </summary>
    [Fact]
    public void AnotherTargetIsDeployed_DoesNotReadSquadAgentFilesAsAnArbiterDeployment()
    {
        FakeSquadStateStore store = Store();
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Project,
            ProjectRoot,
            DateTimeOffset.UnixEpoch,
            [],
            [FileEntry(".opencode/agents/conductor.md", "opencode")]));

        bool another = Uninstaller(store).AnotherTargetIsDeployed(ProjectRoot, SquadTarget.Claude);

        Assert.False(another, "Another target's Squad agent file was read as its Arbiter deployment.");
    }

    private FakeSquadStateStore GlobalStore()
    {
        FakeSquadStateStore store = new(new FakeSquadUserPaths(Home), _files);
        store.AddStateDirectory(Home, SquadDeploymentScope.Global, StateDirectory);
        _files.WriteAllText(StateDirectory + "/receipt.json", "{}");
        return store;
    }

    private static SquadOwnedFile FileEntry(string relativePath, string target) =>
        new(relativePath, Digest, target, Adopted: false);

    private ArbiterUninstaller Uninstaller(FakeSquadStateStore store) =>
        new(store, new FakeSquadGlobalRootResolver(Home), _files, new NoGlobalTargets(), _environment, _paths);

    private static FakeSquadStateStore Store() => new(new FakeSquadUserPaths(Home));

    /// <summary>The user configuration lists no global target, so only the state store decides what is deployed.</summary>
    private sealed class NoGlobalTargets : IUserHostConfigStore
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
