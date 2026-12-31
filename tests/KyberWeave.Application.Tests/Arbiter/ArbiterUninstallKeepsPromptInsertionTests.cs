using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Application.Arbiter;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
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
        Assert.True(ArbiterPromptHooks.UserHookRunsBeforeDispatch(_files, _environment, null, SquadTarget.Copilot, CopilotGlobalHook));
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

    /// <summary>
    /// With no user configuration to edit, the off list is still written: a later install writes an enabled one, and
    /// the kept hook must not start evaluating again.
    /// </summary>
    [Fact]
    public void UninstallGlobal_WithNoUserConfiguration_CreatesOneThatKeepsTheArbiterOff()
    {
        _files.WriteAllText(CopilotGlobalHook, CopilotHooks(includeWorkerGuard: true));
        ArbiterUninstaller uninstaller = Uninstaller(GlobalStore());

        uninstaller.Uninstall(Home, SquadDeploymentScope.Global, "copilot");

        Assert.Equal(["copilot"], ArbiterDisabledTargets.Read(_files, UserConfig));
        Assert.False(KyberWeaveConfigAssembler.FromYaml(_files.ReadAllText(UserConfig)).Arbiter.Enabled);
        Assert.False(uninstaller.HasDeployment(Home, SquadTarget.Copilot, SquadDeploymentScope.Global));
    }

    /// <summary>
    /// A project hook inserts nothing without a project configuration, and writing one would make <c>docs init</c>
    /// treat the repository as set up, so the hook is deleted and nothing is written.
    /// </summary>
    [Theory]
    [InlineData("copilot", ".github/hooks/kyber-arbiter.json")]
    [InlineData("kilo", ".kilo/plugin/kyber-arbiter.ts")]
    public void UninstallProject_WithNoConfiguration_DeletesTheHook_AndWritesNone(string target, string relativePath)
    {
        string path = ProjectRoot + "/" + relativePath;
        _files.CreateDirectory(Path.GetDirectoryName(path)!);
        _files.WriteAllText(path, "// hook");
        FakeSquadStateStore store = ProjectStore([new SquadOwnedFile(relativePath, Digest, target, Adopted: false)]);
        ArbiterUninstaller uninstaller = Uninstaller(store);
        SquadTargetCatalog.TryResolve(target, out SquadTarget parsed);

        uninstaller.Uninstall(ProjectRoot, SquadDeploymentScope.Project, target);

        Assert.False(_files.FileExists(path));
        Assert.False(_files.FileExists(ProjectConfig));
        Assert.False(uninstaller.HasDeployment(ProjectRoot, parsed, SquadDeploymentScope.Project));
    }

    /// <summary>A project hook block goes the same way as a hook file when there is no configuration.</summary>
    [Theory]
    [InlineData("codex")]
    [InlineData("cursor")]
    public void UninstallProject_WithNoConfiguration_ScrubsTheBlock_AndFinishesAfterAFailedReceiptWrite(string target)
    {
        SquadTargetCatalog.TryResolve(target, out SquadTarget parsed);
        SquadHookBlockFormat format = parsed == SquadTarget.Codex ? SquadHookBlockFormat.Codex : SquadHookBlockFormat.Cursor;
        string relativePath = SquadHookJsonBlock.RelativePath(format);
        string path = ProjectRoot + "/" + relativePath;
        _files.CreateDirectory(Path.GetDirectoryName(path)!);
        _files.WriteAllText(path, BlockHooks(format));
        FakeSquadStateStore store = ProjectStore([], [new SquadOwnedBlock(relativePath, target, CreatedFile: true, [])]);
        ArbiterUninstaller uninstaller = Uninstaller(store);
        bool armed = true;
        _files.FailWhen(operation => armed && operation.Path?.EndsWith("receipt.json", StringComparison.Ordinal) == true
            && operation.Name.StartsWith("Delete", StringComparison.Ordinal));
        Assert.Throws<IOException>(() => uninstaller.Uninstall(ProjectRoot, SquadDeploymentScope.Project, target));
        armed = false;

        Assert.True(uninstaller.HasDeployment(ProjectRoot, parsed, SquadDeploymentScope.Project));
        uninstaller.Uninstall(ProjectRoot, SquadDeploymentScope.Project, target);

        Assert.False(_files.FileExists(path) && _files.ReadAllText(path).Contains("kyber-weave-arbiter", StringComparison.Ordinal));
        Assert.False(_files.FileExists(StateDirectory + "/receipt.json"));
        Assert.False(_files.FileExists(ProjectConfig));
    }

    /// <summary>A configured project keeps the plugin, and the model targets entry is still dropped on a rerun.</summary>
    [Fact]
    public void UninstallProject_Configured_RunAgainAfterAFailedReceiptWrite_Finishes()
    {
        const string Plugin = ".kilo/plugin/kyber-arbiter.ts";
        const string ModelTargets = "artifacts/arbiter/model-targets.kilo.json";
        foreach (string relative in new[] { Plugin, ModelTargets })
        {
            _files.CreateDirectory(Path.GetDirectoryName(ProjectRoot + "/" + relative)!);
            _files.WriteAllText(ProjectRoot + "/" + relative, "{}");
        }

        _files.WriteAllText(ProjectConfig, "arbiter:\n  enabled: true\n");
        FakeSquadStateStore store = ProjectStore(
            [new SquadOwnedFile(Plugin, Digest, "kilo", Adopted: false), new SquadOwnedFile(ModelTargets, Digest, "kilo", Adopted: false)]);
        SquadReceipt before = store.ReadReceipt(ProjectRoot, SquadDeploymentScope.Project)!;
        ArbiterUninstaller uninstaller = Uninstaller(store);
        bool armed = true;
        _files.FailWhen(operation => armed && operation.Path?.EndsWith("receipt.json", StringComparison.Ordinal) == true
            && operation.Name.StartsWith("Write", StringComparison.Ordinal));
        Assert.Throws<IOException>(() => uninstaller.Uninstall(ProjectRoot, SquadDeploymentScope.Project, "kilo"));
        armed = false;
        // The fake takes a serialized receipt before it is written; put back what is still on disk.
        store.Add(before);

        Assert.True(uninstaller.HasDeployment(ProjectRoot, SquadTarget.Kilo, SquadDeploymentScope.Project));
        uninstaller.Uninstall(ProjectRoot, SquadDeploymentScope.Project, "kilo");

        Assert.True(_files.FileExists(ProjectRoot + "/" + Plugin));
        Assert.Equal(Plugin, Assert.Single(store.ReadReceipt(ProjectRoot, SquadDeploymentScope.Project)!.Files).RelativePath);
        Assert.False(uninstaller.HasDeployment(ProjectRoot, SquadTarget.Kilo, SquadDeploymentScope.Project));
    }

    /// <summary>A global install with no receipt is found where its uninstall deletes it.</summary>
    [Theory]
    [InlineData("kilo", "plugin/kyber-arbiter.ts")]
    [InlineData("opencode", "plugins/kyber-arbiter.ts")]
    [InlineData("pi", "extensions/kyber-arbiter.ts")]
    [InlineData("commandcode", "mods/kyber-arbiter.ts")]
    public void HasDeployment_AGlobalPluginWithNoReceipt_IsFoundAndRemoved(string target, string relativePath)
    {
        SquadTargetCatalog.TryResolve(target, out SquadTarget parsed);
        // Away from the home's own dot folder, as Kilo and OpenCode are (~/.config/...).
        FakeSquadGlobalRootResolver roots = new(new Dictionary<SquadTarget, string> { [parsed] = Home + "/.config/" + target });
        string path = Path.Combine(roots.ResolveGlobalRoot(parsed), relativePath);
        _files.CreateDirectory(Path.GetDirectoryName(path)!);
        _files.WriteAllText(path, "// shim");
        ArbiterUninstaller uninstaller = new(
            new FakeSquadStateStore(new FakeSquadUserPaths(Home), _files), roots, _files, new NoUserTargets(), _environment,
            new FakePathResolver(_files));

        Assert.True(uninstaller.HasDeployment(Home, parsed, SquadDeploymentScope.Global));
        uninstaller.Uninstall(Home, SquadDeploymentScope.Global, target);

        Assert.False(_files.FileExists(path));
        Assert.False(uninstaller.HasDeployment(Home, parsed, SquadDeploymentScope.Global));
    }

    /// <summary>Whichever write fails, running the uninstall again finishes it, with the receipt matching the file.</summary>
    [Theory]
    [InlineData("receipt.json")]
    [InlineData("kyber-arbiter.json")]
    public void UninstallGlobal_RunAgainAfterAFailedWrite_Finishes(string failing)
    {
        _files.WriteAllText(CopilotGlobalHook, CopilotHooks(includeWorkerGuard: true));
        FakeSquadStateStore store = GlobalStore();
        ArbiterUninstaller uninstaller = Uninstaller(store);
        bool armed = true;
        _files.FailWhen(operation => armed
            && operation.Name.StartsWith("Write", StringComparison.Ordinal)
            && operation.Path?.EndsWith(failing, StringComparison.Ordinal) == true);
        Assert.Throws<IOException>(() => uninstaller.Uninstall(Home, SquadDeploymentScope.Global, "copilot"));
        armed = false;

        Assert.True(uninstaller.HasDeployment(Home, SquadTarget.Copilot, SquadDeploymentScope.Global));
        uninstaller.Uninstall(Home, SquadDeploymentScope.Global, "copilot");

        string hook = _files.ReadAllText(CopilotGlobalHook);
        Assert.DoesNotContain("worker-guard", hook, StringComparison.Ordinal);
        using JsonDocument receipt = JsonDocument.Parse(_files.ReadAllText(StateDirectory + "/receipt.json"));
        Assert.Equal(
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(hook))),
            ReceiptDigest(receipt));
        Assert.False(uninstaller.HasDeployment(Home, SquadTarget.Copilot, SquadDeploymentScope.Global));
    }

    /// <summary>
    /// A project's kept hook block loses its guard only after the receipt records that, so a run that fails at either
    /// write is finished by the next one and leaves no record of an entry the file no longer holds.
    /// </summary>
    [Theory]
    [InlineData("receipt.json")]
    [InlineData("hooks.json")]
    public void UninstallProject_AHookBlockRunAgainAfterAFailedWrite_Finishes(string failing)
    {
        const string Relative = ".factory/hooks.json";
        const string Dispatch = """{"matcher":"Task","hooks":[{"type":"command","command":"kyber-weave-arbiter hook --harness factory"}]}""";
        const string Guard = """{"matcher":"*","hooks":[{"type":"command","command":"kyber-weave-arbiter worker-guard --harness factory"}]}""";
        (string Content, IReadOnlyList<SquadHookOwnedEntry> Owned) spliced = SquadHookJsonBlock.SpliceContent(
            SquadHookBlockFormat.Factory, existing: null, [JsonNode.Parse(Dispatch)!, JsonNode.Parse(Guard)!], []);
        _files.CreateDirectory(ProjectRoot + "/.factory");
        _files.WriteAllText(ProjectRoot + "/" + Relative, spliced.Content);
        _files.WriteAllText(ProjectConfig, "arbiter:\n  enabled: true\n");
        FakeSquadStateStore store = ProjectStore([], [new SquadOwnedBlock(
            Relative, "factory", CreatedFile: true,
            [.. spliced.Owned.Select(entry => new SquadOwnedBlockEntry(entry.Location, entry.Digest))])]);
        SquadReceipt before = store.ReadReceipt(ProjectRoot, SquadDeploymentScope.Project)!;
        ArbiterUninstaller uninstaller = Uninstaller(store);
        bool armed = true;
        _files.FailWhen(operation => armed
            && operation.Name.StartsWith("Write", StringComparison.Ordinal)
            && operation.Path?.EndsWith(failing, StringComparison.Ordinal) == true);
        Assert.Throws<IOException>(() => uninstaller.Uninstall(ProjectRoot, SquadDeploymentScope.Project, "factory"));
        armed = false;
        // The fake takes a serialized receipt before it is written; put back what is still on disk.
        if (failing == "receipt.json")
        {
            store.Add(before);
        }

        uninstaller.Uninstall(ProjectRoot, SquadDeploymentScope.Project, "factory");

        Assert.DoesNotContain("worker-guard", _files.ReadAllText(ProjectRoot + "/" + Relative), StringComparison.Ordinal);
        SquadOwnedBlock kept = Assert.Single(store.ReadReceipt(ProjectRoot, SquadDeploymentScope.Project)!.Blocks);
        Assert.Single(kept.Entries);
    }

    /// <summary>Only the guard command Squad renders is removed; a hook that mentions it or chains it is the user's.</summary>
    [Fact]
    public void WithoutCopilotWorkerGuard_LeavesEntriesThatOnlyMentionTheGuard()
    {
        const string Theirs = """
            {"version":1,"hooks":{"preToolUse":[
              {"type":"command","bash":"lint worker-guard-baseline.txt"},
              {"type":"command","bash":"kyber-weave-arbiter hook --harness copilot-cli && kyber-weave-arbiter worker-guard --harness copilot-cli"},
              {"type":"command","bash":"kyber-weave-arbiter hook --harness copilot-cli","powershell":"kyber-weave-arbiter worker-guard --harness copilot-cli"}
            ]}}
            """;

        Assert.Equal(Theirs, ArbiterPromptHooks.WithoutCopilotWorkerGuard(Theirs));
    }

    // The fake store serializes a receipt with the record's own property names.
    private static string? ReceiptDigest(JsonDocument receipt) =>
        receipt.RootElement.GetProperty("Files")[0].GetProperty("Sha256").GetString();

    private static string BlockHooks(SquadHookBlockFormat format)
    {
        string entry = format == SquadHookBlockFormat.Codex
            ? """{"matcher":"spawn_agent","hooks":[{"type":"command","command":"kyber-weave-arbiter hook --harness codex"}]}"""
            : """{"command":"kyber-weave-arbiter hook --harness cursor"}""";
        return SquadHookJsonBlock.SpliceContent(format, existing: null, [JsonNode.Parse(entry)!], []).Content;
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
