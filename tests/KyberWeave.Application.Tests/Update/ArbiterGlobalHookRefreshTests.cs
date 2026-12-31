using KyberWeave.Application.Update;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Data.Configuration;
using KyberWeave.Testing.Squad;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Application.Tests.Update;

/// <summary>
/// The post-update refresh of the user-level Arbiter hook files: it rewrites each global target's shim and updates the
/// receipt's digest for it. Regression test for Kilo review comments 13 and 14 on PR #527, over an in-memory home.
/// </summary>
public sealed class ArbiterGlobalHookRefreshTests
{
    private readonly InMemorySquadState _state = new();

    [Fact]
    public async Task Items13And14_ArbiterHookRefresher_FileShimTargetsAndReceiptUpdate()
    {
        string home = _state.UserPaths.HomeDirectory;
        FileUserHostConfigStore userConfig = new(_state.Files);
        userConfig.WriteGlobalTargets(home, ["kilo", "opencode", "pi", "copilot", "cursor"]);

        SquadGlobalRoots roots = new(_ => null, home);
        string kiloHook = Path.Combine(roots.ResolveGlobalRoot(SquadTarget.Kilo), "plugin", "kyber-arbiter.ts");
        string opencodeHook = Path.Combine(roots.ResolveGlobalRoot(SquadTarget.OpenCode), "plugins", "kyber-arbiter.ts");
        string piHook = Path.Combine(roots.ResolveGlobalRoot(SquadTarget.Pi), "extensions", "kyber-arbiter.ts");
        string copilotHook = Path.Combine(roots.ResolveGlobalRoot(SquadTarget.Copilot), "hooks", "kyber-arbiter.json");
        string cursorHook = Path.Combine(roots.ResolveGlobalRoot(SquadTarget.Cursor), "hooks.json");

        Write(kiloHook, "// old-kilo-shim");
        Write(opencodeHook, "// old-opencode-shim");
        Write(piHook, "// old-pi-shim");
        Write(copilotHook, "{\"version\": 1, \"hooks\": {}}");
        Write(cursorHook, "{\"hooks\": {\"preToolUse\": [{\"command\": \"kyber-weave-arbiter hook --harness cursor --timeout 1\", \"matcher\": \"Task\"}], \"postToolUse\": []}}");

        string oldSha = new('a', 64);
        string oldDigest = new('b', 64);
        SquadReceipt receipt = new(
            SquadStateSchemas.ReceiptSchemaV3,
            SquadDeploymentScope.Global,
            home,
            _state.Time.GetUtcNow(),
            [],
            [
                new SquadOwnedFile("plugin/kyber-arbiter.ts", oldSha, "kilo", false),
                new SquadOwnedFile("plugins/kyber-arbiter.ts", oldSha, "opencode", false),
                new SquadOwnedFile("extensions/kyber-arbiter.ts", oldSha, "pi", false),
                new SquadOwnedFile("hooks/kyber-arbiter.json", oldSha, "copilot", false),
            ])
        {
            Blocks =
            [
                new SquadOwnedBlock("hooks.json", "cursor", false,
                [
                    new SquadOwnedBlockEntry("/hooks/preToolUse/0", oldDigest)
                ])
            ]
        };
        Write(_state.Store.ResolveReceiptPath(home, SquadDeploymentScope.Global), _state.Store.SerializeReceipt(receipt));

        List<string> log = [];
        ArbiterHookRefresher refresher = new(
            new FakeProcessEnvironment(homeDirectory: home, readVariable: name => name == "HOME" ? home : null),
            userConfig,
            new FakeKyberWeaveConfigRepository(),
            new FakeSquadLifecycleService(_state.Store),
            _state.Store,
            _state.Files,
            new FakeMcpWiringService(),
            log.Add);

        ArbiterHookRefreshResult refreshResult = await refresher.RefreshAsync([]);
        Assert.Equal(5, refreshResult.Refreshed);

        Assert.Contains("kilo", _state.Files.ReadAllText(kiloHook), StringComparison.Ordinal);
        Assert.Contains("opencode", _state.Files.ReadAllText(opencodeHook), StringComparison.Ordinal);
        Assert.Contains("pi", _state.Files.ReadAllText(piHook), StringComparison.Ordinal);
        Assert.Contains("copilot", _state.Files.ReadAllText(copilotHook), StringComparison.Ordinal);
        Assert.Contains("cursor", _state.Files.ReadAllText(cursorHook), StringComparison.Ordinal);

        SquadReceipt? updatedReceipt = _state.Store.ReadReceipt(home, SquadDeploymentScope.Global);
        Assert.NotNull(updatedReceipt);

        SquadOwnedBlock cursorBlock = Assert.Single(updatedReceipt.Blocks, b => b.Target == "cursor");
        Assert.NotEqual(oldDigest, cursorBlock.Entries[0].Sha256);

        SquadOwnedFile kiloFile = Assert.Single(updatedReceipt.Files, f => f.Target == "kilo");
        Assert.NotEqual(oldSha, kiloFile.Sha256);
    }

    /// <summary>
    /// A hook file rendered with the Arbiter off only inserts prompts. The refresh keeps it that way, and adds the
    /// worker guard once the user configuration enables the Arbiter.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopilotPromptOnlyHookGainsTheWorkerGuardOnlyWhenTheArbiterIsEnabled(bool enabled)
    {
        (string hookPath, ArbiterHookRefresher refresher) = CopilotRefresh(enabled);
        Write(hookPath, "{\"version\": 1, \"hooks\": {}}");

        ArbiterHookRefreshResult result = await refresher.RefreshAsync([]);

        Assert.Equal(1, result.Refreshed);
        string refreshed = _state.Files.ReadAllText(hookPath);
        Assert.Contains("hook --harness copilot-cli --scope global", refreshed, StringComparison.Ordinal);
        Assert.Equal(enabled, refreshed.Contains("worker-guard", StringComparison.Ordinal));
    }

    /// <summary>
    /// The hook reads only the user configuration's <c>arbiter:</c> section, so the refresh does too: a setting that
    /// only another section's own loader rejects does not cost the worker guard. A file the YAML reader cannot bind as
    /// a whole fails for the hook and the refresh alike.
    /// </summary>
    [Theory]
    [InlineData("worker-roster: technology\n")]
    [InlineData("review:\n  gates: [~]\n")]
    public async Task AnInvalidSectionOutsideTheArbiterStillAddsTheWorkerGuard(string other)
    {
        (string hookPath, ArbiterHookRefresher refresher) = CopilotRefresh("arbiter:\n  enabled: true\n" + other);
        Write(hookPath, "{\"version\": 1, \"hooks\": {}}");

        _ = await refresher.RefreshAsync([]);

        Assert.Contains("worker-guard", _state.Files.ReadAllText(hookPath), StringComparison.Ordinal);
    }

    /// <summary>A refresh never takes the worker guard out of a file that already carries it.</summary>
    [Fact]
    public async Task ACopilotHookThatCarriesTheWorkerGuardKeepsIt()
    {
        (string hookPath, ArbiterHookRefresher refresher) = CopilotRefresh(enabled: false);
        // Spaced by hand: the same command, so still the guard.
        Write(hookPath, """{"version":1,"hooks":{"preToolUse":[{"bash":"kyber-weave-arbiter  worker-guard --harness copilot-cli"}]}}""");

        _ = await refresher.RefreshAsync([]);

        string refreshed = _state.Files.ReadAllText(hookPath);
        Assert.Contains("hook --harness copilot-cli --scope global", refreshed, StringComparison.Ordinal);
        Assert.Contains("worker-guard", refreshed, StringComparison.Ordinal);
    }

    /// <summary>
    /// An unreadable user configuration refreshes the hook under the product defaults, and says so: the operator would
    /// otherwise see no reason for a missing worker guard.
    /// </summary>
    [Fact]
    public async Task AnUnreadableUserConfigIsReported_AndTheRefreshUsesTheDefaults()
    {
        List<string> log = [];
        (string hookPath, ArbiterHookRefresher refresher) = CopilotRefresh(
            "arbiter:\n  enabled: true\n  rules: [~]\n  global:\n    targets: [copilot]\n", log.Add);
        Write(hookPath, "{\"version\": 1, \"hooks\": {}}");

        ArbiterHookRefreshResult result = await refresher.RefreshAsync([]);

        Assert.Equal(1, result.Refreshed);
        const string Prefix = "warning: could not read the user configuration; refreshing global hooks with the defaults: ";
        string warning = Assert.Single(log, line => line.StartsWith(Prefix, StringComparison.Ordinal));
        Assert.NotEqual(Prefix, warning);
        string refreshed = _state.Files.ReadAllText(hookPath);
        Assert.DoesNotContain("worker-guard", refreshed, StringComparison.Ordinal);
        int defaultTimeout = ArbiterHookTimeout.SecondsFor(ArbiterConfigDefaults.Product.Provider.TimeoutMs);
        Assert.Contains($"\"timeoutSec\":{defaultTimeout}}}", refreshed, StringComparison.Ordinal);
    }

    /// <summary>
    /// A global install with the Arbiter off lists no target, so its hook is found through the receipt that owns it.
    /// Its timeout follows the user configuration; only a listed harness gains the worker guard.
    /// </summary>
    [Fact]
    public async Task AnUnlistedPromptHookTheReceiptOwnsIsRefreshedWithoutTheGuard()
    {
        (string hookPath, ArbiterHookRefresher refresher) = CopilotRefresh(
            "arbiter:\n  enabled: true\n  provider:\n    timeout-ms: 90000\n", listed: false);
        Write(hookPath, "{\"version\": 1, \"hooks\": {}}");
        string receiptPath = _state.Store.ResolveReceiptPath(_state.UserPaths.HomeDirectory, SquadDeploymentScope.Global);
        Write(receiptPath, _state.Store.SerializeReceipt(new SquadReceipt(
            "kyber-squad.receipt/v1",
            SquadDeploymentScope.Global,
            ".",
            DateTimeOffset.UnixEpoch,
            [],
            [new SquadOwnedFile("hooks/kyber-arbiter.json", new string('a', 64), "copilot", Adopted: false)])));

        ArbiterHookRefreshResult result = await refresher.RefreshAsync([]);

        Assert.Equal(1, result.Refreshed);
        string refreshed = _state.Files.ReadAllText(hookPath);
        Assert.Contains($"\"timeoutSec\":{ArbiterHookTimeout.SecondsFor(90000)}", refreshed, StringComparison.Ordinal);
        Assert.DoesNotContain("worker-guard", refreshed, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('a', 64), _state.Files.ReadAllText(receiptPath), StringComparison.Ordinal);
    }

    /// <summary>
    /// A plugin installed with the Arbiter off lists no target, and it is code that changes between releases, so the
    /// receipt is what gets it refreshed.
    /// </summary>
    [Theory]
    [InlineData(SquadTarget.Kilo, "kilo", "plugin/kyber-arbiter.ts")]
    [InlineData(SquadTarget.OpenCode, "opencode", "plugins/kyber-arbiter.ts")]
    [InlineData(SquadTarget.Pi, "pi", "extensions/kyber-arbiter.ts")]
    [InlineData(SquadTarget.CommandCode, "commandcode", "mods/kyber-arbiter.ts")]
    public async Task AnUnlistedPromptPluginTheReceiptOwnsIsRefreshed(SquadTarget target, string token, string relative)
    {
        (_, ArbiterHookRefresher refresher) = CopilotRefresh("arbiter:\n  enabled: false\n", listed: false);
        string home = _state.UserPaths.HomeDirectory;
        string pluginPath = Path.Combine(new SquadGlobalRoots(_ => null, home).ResolveGlobalRoot(target), relative);
        Write(pluginPath, "// an older release's plugin");
        Write(
            _state.Store.ResolveReceiptPath(home, SquadDeploymentScope.Global),
            _state.Store.SerializeReceipt(new SquadReceipt(
                "kyber-squad.receipt/v1",
                SquadDeploymentScope.Global,
                ".",
                DateTimeOffset.UnixEpoch,
                [],
                [new SquadOwnedFile(relative, new string('a', 64), token, Adopted: false)])));

        ArbiterHookRefreshResult result = await refresher.RefreshAsync([]);

        Assert.Equal(1, result.Refreshed);
        Assert.Contains("kyber-weave-arbiter", _state.Files.ReadAllText(pluginPath), StringComparison.Ordinal);
    }

    private (string HookPath, ArbiterHookRefresher Refresher) CopilotRefresh(bool enabled) =>
        CopilotRefresh(enabled ? "arbiter:\n  enabled: true\n" : "arbiter:\n  enabled: false\n");

    private (string HookPath, ArbiterHookRefresher Refresher) CopilotRefresh(
        string userYaml, Action<string>? log = null, bool listed = true)
    {
        string home = _state.UserPaths.HomeDirectory;
        FileUserHostConfigStore userConfig = new(_state.Files);
        userConfig.WriteGlobalTargets(home, listed ? ["copilot"] : []);
        FakeKyberWeaveConfigRepository configs = new();
        configs.WriteUserConfig(home, userYaml);
        if (userYaml.Contains("targets:", StringComparison.Ordinal))
        {
            _state.Files.WriteAllText(UserHostConfigPath.Of(home), userYaml);
        }
        string hookPath = Path.Combine(
            new SquadGlobalRoots(_ => null, home).ResolveGlobalRoot(SquadTarget.Copilot), "hooks", "kyber-arbiter.json");
        return (hookPath, new ArbiterHookRefresher(
            new FakeProcessEnvironment(homeDirectory: home, readVariable: name => name == "HOME" ? home : null),
            userConfig,
            configs,
            new FakeSquadLifecycleService(_state.Store),
            _state.Store,
            _state.Files,
            new FakeMcpWiringService(),
            log));
    }

    private void Write(string path, string content)
    {
        _state.Files.CreateDirectory(Path.GetDirectoryName(path)!);
        _state.Files.WriteAllText(path, content);
    }
}
