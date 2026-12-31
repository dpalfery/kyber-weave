using System.Security;
using System.Text;
using System.Text.Json.Nodes;
using KyberWeave.Application.Arbiter;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Domain.Host;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Arbiter;

/// <summary>
/// The harness gating report over the shared path, file-system, environment and state fakes: which harness owns a
/// global hook is decided from the receipt and the files in memory, never from the process's own working directory.
/// </summary>
public sealed class ArbiterHarnessGatingSeamsTests
{
    private const string Home = "/kw/home";
    private const string Root = "/kw/repo";
    private const string ShimPath = "/kw/home/.kilo/plugin/kyber-arbiter.ts";
    private const string Digest = "0000000000000000000000000000000000000000000000000000000000000000";

    private readonly InMemoryFileSystem _files = new();
    private readonly FakeKyberWeaveConfigRepository _configs = new();
    private readonly FakePathResolver _paths;
    private readonly FakeProcessEnvironment _environment = new(currentDirectory: "/kw/work", homeDirectory: Home);

    public ArbiterHarnessGatingSeamsTests()
    {
        _files.CreateDirectory(Home);
        _files.CreateDirectory(Root);
        _files.CreateDirectory("/kw/home/.kilo");
        _files.CreateDirectory("/kw/home/.kilo/plugin");
        _paths = new FakePathResolver(_files);
    }

    /// <summary>
    /// A shim hook the receipt records still owns its harness when the receipt spells the path with a redundant
    /// <c>./</c> segment: the seam normalizes both spellings before they are compared, as the full-path call it
    /// replaced did.
    /// </summary>
    [Fact]
    public void Build_CountsAShimHookOwned_WhenTheReceiptPathCarriesARedundantSegment()
    {
        _files.WriteAllText(ShimPath, "// kyber-arbiter");
        _configs.WriteUserConfig(Home, "arbiter:\n  enabled: true\n");
        FakeSquadStateStore store = StoreOwning("./plugin/kyber-arbiter.ts");

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        Assert.Contains("kilo", report.UnlistedGlobalTokens);
        Assert.Contains(report.Rows, row => row.Token == "kilo");
    }

    /// <summary>
    /// On a volume that folds names, a receipt spelling that differs only in case names the same shim file, so the
    /// harness still owns its global hook. A plain spelling comparison would report the hook as not installed.
    /// </summary>
    [Fact]
    public void Build_CountsAShimHookOwned_WhenTheReceiptSpellingDiffersOnlyInCase()
    {
        InMemoryFileSystem files = new(caseSensitive: false);
        files.CreateDirectory(Home);
        files.CreateDirectory(Root);
        files.CreateDirectory("/kw/home/.kilo");
        files.CreateDirectory("/kw/home/.kilo/plugin");
        files.WriteAllText(ShimPath, "// kyber-arbiter");
        _configs.WriteUserConfig(Home, "arbiter:\n  enabled: true\n");
        FakeSquadStateStore store = StoreOwning("PLUGIN/kyber-arbiter.ts");
        ArbiterHarnessGating gating = new(
            store,
            new FakeSquadGlobalRootResolver(Home),
            new NoClaudeHooks(),
            files,
            new NoDeployment(),
            new FakePathResolver(files),
            _environment,
            _configs);

        HarnessGatingReport report = gating.Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        Assert.Contains("kilo", report.UnlistedGlobalTokens);
    }

    /// <summary>A receipt file for another harness names no shim of this one, so the harness is not installed here.</summary>
    [Fact]
    public void Build_CountsNoShimHookOwned_WhenTheReceiptNamesAnotherFile()
    {
        _files.WriteAllText(ShimPath, "// kyber-arbiter");
        FakeSquadStateStore store = StoreOwning("plugin/other.ts");

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        Assert.DoesNotContain("kilo", report.UnlistedGlobalTokens);
        Assert.DoesNotContain(report.Rows, row => row.Token == "kilo");
    }

    /// <summary>
    /// A Copilot hook file rendered with the Arbiter off only inserts prompts, so it is not an Arbiter hook the
    /// global targets forgot. Reporting it would tell the operator to turn the Arbiter on.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_CountsACopilotHookOwned_OnlyWhenItWasRenderedWithTheArbiterOn(bool owned)
    {
        _files.CreateDirectory("/kw/home/.copilot");
        _files.CreateDirectory("/kw/home/.copilot/hooks");
        _files.WriteAllText("/kw/home/.copilot/hooks/kyber-arbiter.json", RenderedHook(includeWorkerGuard: owned));
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        Assert.Equal(owned, report.UnlistedGlobalTokens.Contains("copilot"));
    }

    /// <summary>
    /// A Copilot hook file rendered with the Arbiter off gates nothing, so the report must not call it a live gate.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_CallsACopilotHookAGate_OnlyWhenItWasRenderedWithTheArbiterOn(bool gates)
    {
        _files.CreateDirectory("/kw/home/.copilot");
        _files.CreateDirectory("/kw/home/.copilot/hooks");
        _files.WriteAllText("/kw/home/.copilot/hooks/kyber-arbiter.json", RenderedHook(includeWorkerGuard: gates));
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, ["copilot"]);

        HarnessGatingRow row = Assert.Single(report.Rows, row => row.Token == "copilot");
        Assert.Equal(gates, row.State.Contains("gated by the global hook", StringComparison.Ordinal));
    }

    /// <summary>
    /// The hook in a prompt-only file reads the user configuration on every dispatch, so turning the Arbiter on there
    /// makes the file a gate before anything renders it again. The report then names the harness as unlisted, because
    /// update adds the worker guard only to a listed one.
    /// </summary>
    [Fact]
    public void Build_CallsAPromptOnlyCopilotHookAnUnlistedGate_WhenTheUserConfigEnablesTheArbiter()
    {
        _files.CreateDirectory("/kw/home/.copilot");
        _files.CreateDirectory("/kw/home/.copilot/hooks");
        _files.WriteAllText("/kw/home/.copilot/hooks/kyber-arbiter.json", RenderedPromptHook());
        _configs.WriteUserConfig(Home, "arbiter:\n  enabled: true\n");
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        HarnessGatingRow row = Assert.Single(report.Rows, row => row.Token == "copilot");
        Assert.Contains("gated by the global hook", row.State, StringComparison.Ordinal);
        Assert.Contains("copilot", report.UnlistedGlobalTokens);
    }

    /// <summary>
    /// A user configuration that does not load cannot turn the Arbiter on, so the report treats a prompt-only file as no
    /// gate, and an empty rule entry or decide clause in it must not stop
    /// the report.
    /// </summary>
    [Theory]
    [InlineData("arbiter: [unclosed")]
    [InlineData("arbiter:\n  enabled: true\n  rules: [~]\n")]
    [InlineData("arbiter:\n  enabled: true\n  rules:\n    - id: host-rule\n      trigger: delegate\n      question: Is it?\n      answers: [yes-it-is, no-it-is-not]\n      decide: [~]\n")]
    public void Build_CallsAPromptOnlyCopilotHookNoGate_WhenTheUserConfigDoesNotLoad(string yaml)
    {
        _files.CreateDirectory("/kw/home/.copilot");
        _files.CreateDirectory("/kw/home/.copilot/hooks");
        _files.WriteAllText(
            "/kw/home/.copilot/hooks/kyber-arbiter.json", "kyber-weave-arbiter hook --harness copilot-cli --scope global");
        _configs.WriteUserConfig(Home, yaml);
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, ["copilot"]);

        HarnessGatingRow row = Assert.Single(report.Rows, row => row.Token == "copilot");
        Assert.DoesNotContain("gated by the global hook", row.State, StringComparison.Ordinal);
    }

    /// <summary>
    /// The user-level hook inserts the prompt for a project deployment that carries no dispatch hook of its own, so
    /// the report must not say a worker would start with only its task id.
    /// </summary>
    [Fact]
    public void Build_ReportsNoMissingPrompt_WhenTheUserLevelCopilotHookInsertsIt()
    {
        _files.CreateDirectory("/kw/home/.copilot");
        _files.CreateDirectory("/kw/home/.copilot/hooks");
        _files.WriteAllText("/kw/home/.copilot/hooks/kyber-arbiter.json", RenderedPromptHook());
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = DeployedGating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        HarnessGatingRow row = Assert.Single(report.Rows, row => row.Token == "copilot");
        Assert.False(row.Ungated);
        Assert.Contains("the user-level hook inserts", row.State, StringComparison.Ordinal);
    }

    /// <summary>A plugin file whose spawn line is commented out inserts nothing, so the warning stays.</summary>
    [Fact]
    public void Build_ReportsAMissingPrompt_WhenTheUserLevelPluginOnlyMentionsTheHook()
    {
        _files.WriteAllText(
            ShimPath, "\"tool.execute.before\": 0;\n// Bun.spawn([\"kyber-weave-arbiter\", \"hook\", \"--harness\", \"kilo\", \"--scope\", \"global\"])");
        FakeSquadStateStore store = StoreOwning("plugin/kyber-arbiter.ts");

        ArbiterHarnessGating gating = new(store, new FakeSquadGlobalRootResolver(Home), new NoClaudeHooks(), _files,
            new ProjectDeployment(SquadTarget.Kilo), _paths, _environment, _configs);

        HarnessGatingReport report = gating.Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        HarnessGatingRow row = Assert.Single(report.Rows, row => row.Token == "kilo");
        Assert.DoesNotContain("the user-level hook inserts", row.State, StringComparison.Ordinal);
        Assert.True(row.Ungated);
    }

    /// <summary>
    /// Only the <c>preToolUse</c> entry expands a prompt before the worker starts, so a file that keeps the command on
    /// another event inserts nothing.
    /// </summary>
    [Fact]
    public void Build_ReportsAMissingPrompt_WhenTheUserLevelHookRunsOnlyAfterTheDispatch()
    {
        _files.CreateDirectory("/kw/home/.copilot");
        _files.CreateDirectory("/kw/home/.copilot/hooks");
        _files.WriteAllText(
            "/kw/home/.copilot/hooks/kyber-arbiter.json",
            RenderedPromptHook().Replace("\"preToolUse\"", "\"agentStop\"", StringComparison.Ordinal));
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = DeployedGating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        Assert.True(Assert.Single(report.Rows, row => row.Token == "copilot").Ungated);
    }

    /// <summary>
    /// Copilot matches a matcher against the whole tool name and runs what the command field names, so a matcher that
    /// only occurs inside <c>task</c> or is not text, or a command other than the rendered hook line, inserts nothing.
    /// </summary>
    [Theory]
    [InlineData("\"matcher\":\"task\"", "\"matcher\":\"ask\"")]
    [InlineData("\"bash\":\"kyber-weave-arbiter", "\"bash\":\"echo kyber-weave-arbiter")]
    [InlineData("\"matcher\":\"task\"", "\"matcher\":42")]
    [InlineData("--scope global\"", "--scope globalX\"")]
    public void Build_ReportsAMissingPrompt_WhenTheUserLevelEntryNeverRunsTheHook(string written, string edited)
    {
        string content = RenderedPromptHook().Replace(written, edited, StringComparison.Ordinal);
        Assert.NotEqual(RenderedPromptHook(), content);
        _files.CreateDirectory("/kw/home/.copilot");
        _files.CreateDirectory("/kw/home/.copilot/hooks");
        _files.WriteAllText("/kw/home/.copilot/hooks/kyber-arbiter.json", content);
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = DeployedGating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        Assert.True(Assert.Single(report.Rows, row => row.Token == "copilot").Ungated);
    }

    /// <summary>Copilot runs <c>powershell</c> on Windows and <c>bash</c> elsewhere, so only that field counts.</summary>
    [Theory]
    [InlineData(OperatingSystemKind.Windows, "powershell", true)]
    [InlineData(OperatingSystemKind.Windows, "bash", false)]
    [InlineData(OperatingSystemKind.Linux, "bash", true)]
    [InlineData(OperatingSystemKind.Linux, "powershell", false)]
    public void Build_ReadsTheShellFieldThisHostRuns(OperatingSystemKind host, string replaced, bool ungated)
    {
        string content = RenderedPromptHook().Replace(
            $"\"{replaced}\":\"kyber-weave-arbiter", $"\"{replaced}\":\"other-tool", StringComparison.Ordinal);
        Assert.NotEqual(RenderedPromptHook(), content);
        _files.CreateDirectory("/kw/home/.copilot");
        _files.CreateDirectory("/kw/home/.copilot/hooks");
        _files.WriteAllText("/kw/home/.copilot/hooks/kyber-arbiter.json", content);
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = DeployedGating(store, new FakeProcessEnvironment(operatingSystem: host))
            .Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        Assert.Equal(ungated, Assert.Single(report.Rows, row => row.Token == "copilot").Ungated);
    }

    /// <summary>The broken user configuration is named for an installed prompt hook the targets do not list.</summary>
    [Fact]
    public void Build_NamesTheBrokenUserConfig_ForAnUnlistedPromptHook()
    {
        _files.CreateDirectory("/kw/home/.copilot");
        _files.CreateDirectory("/kw/home/.copilot/hooks");
        _files.WriteAllText("/kw/home/.copilot/hooks/kyber-arbiter.json", RenderedPromptHook());
        _configs.WriteUserConfig(Home, "arbiter: [unclosed");
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = DeployedGating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        HarnessGatingRow row = Assert.Single(report.Rows, row => row.Token == "copilot");
        Assert.Contains(FakeKyberWeaveConfigRepository.UserConfigPath(Home), row.State, StringComparison.Ordinal);
    }

    /// <summary>A user configuration that does not load is named, or the operator cannot see why no rule runs.</summary>
    [Fact]
    public void Build_NamesTheUserConfigThatDoesNotLoad()
    {
        _configs.WriteUserConfig(Home, "arbiter: [unclosed");
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, ["copilot"]);

        HarnessGatingRow row = Assert.Single(report.Rows, row => row.Token == "copilot");
        Assert.Contains(FakeKyberWeaveConfigRepository.UserConfigPath(Home), row.State, StringComparison.Ordinal);
    }

    /// <summary>A user configuration that does not load gates nothing, whatever the hook file carries.</summary>
    [Theory]
    [InlineData("copilot", "/kw/home/.copilot/hooks", "kyber-arbiter.json", "kyber-weave-arbiter worker-guard --harness copilot-cli")]
    [InlineData("cursor", "/kw/home/.cursor", "hooks.json", "kyber-weave-arbiter hook --harness cursor --scope global")]
    public void Build_CallsNoHookAGate_WhenTheUserConfigDoesNotLoad(
        string token, string directory, string fileName, string content)
    {
        _files.CreateDirectory($"/kw/home/.{token}");
        _files.CreateDirectory(directory);
        _files.WriteAllText($"{directory}/{fileName}", content);
        _configs.WriteUserConfig(Home, "arbiter: [unclosed");
        FakeSquadStateStore store = StoreOwning($"hooks/{fileName}", token);

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, [token]);

        HarnessGatingRow row = Assert.Single(report.Rows, row => row.Token == token);
        Assert.DoesNotContain("gated by the global hook", row.State, StringComparison.Ordinal);
    }

    /// <summary>
    /// A deleted hook file gates nothing. Calling it an unlisted Arbiter hook would tell the operator to turn the
    /// Arbiter on instead of writing the prompt hook again.
    /// </summary>
    [Fact]
    public void Build_AsksForNoGlobalTarget_WhenTheRecordedCopilotHookIsGone()
    {
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        Assert.DoesNotContain("copilot", report.UnlistedGlobalTokens);
    }

    /// <summary>
    /// A Copilot hook file that cannot be read was never verified, so the report must neither call it a live gate nor
    /// ask for it to be listed in the global targets.
    /// </summary>
    [Fact]
    public void Build_CallsAnUnreadableCopilotHookNoGate()
    {
        _files.CreateDirectory("/kw/home/.copilot");
        _files.CreateDirectory("/kw/home/.copilot/hooks");
        _files.WriteAllText("/kw/home/.copilot/hooks/kyber-arbiter.json", "kyber-weave-arbiter worker-guard");
        _files.FailWhen(operation => IsReadOf(operation, "kyber-arbiter.json"), new IOException("locked"));
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, ["copilot"]);
        HarnessGatingReport unlisted = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        HarnessGatingRow row = Assert.Single(report.Rows, row => row.Token == "copilot");
        Assert.DoesNotContain("gated by the global hook", row.State, StringComparison.Ordinal);
        Assert.DoesNotContain("copilot", unlisted.UnlistedGlobalTokens);
    }

    /// <summary>
    /// A locked-down root raises <see cref="SecurityException"/>. That is a file that could not be read, so the report
    /// still has a row for the harness and calls its hook no gate.
    /// </summary>
    [Theory]
    [InlineData("copilot", "/kw/home/.copilot/hooks", "kyber-arbiter.json")]
    [InlineData("cursor", "/kw/home/.cursor", "hooks.json")]
    public void Build_ReportsTheRow_WhenReadingTheHookIsASecurityFailure(string token, string directory, string fileName)
    {
        _files.CreateDirectory($"/kw/home/.{token}");
        _files.CreateDirectory(directory);
        _files.WriteAllText($"{directory}/{fileName}", $"kyber-weave-arbiter hook --harness {token} --scope global");
        _files.FailWhen(operation => IsReadOf(operation, fileName), new SecurityException("locked down"));
        FakeSquadStateStore store = StoreOwning($"hooks/{fileName}", token);

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, [token]);

        HarnessGatingRow row = Assert.Single(report.Rows, row => row.Token == token);
        Assert.DoesNotContain("gated by the global hook", row.State, StringComparison.Ordinal);
    }

    /// <summary>Every seam the report reads through is required, so a missing one fails at construction, not on a read.</summary>
    [Fact]
    public void TheConstructorRefusesAMissingSeam()
    {
        FakeSquadStateStore store = StoreOwning("plugin/kyber-arbiter.ts");
        Assert.Throws<ArgumentNullException>(() =>
            new ArbiterHarnessGating(store, new FakeSquadGlobalRootResolver(Home), new NoClaudeHooks(), _files, new NoDeployment(), null!, _environment, _configs));
        Assert.Throws<ArgumentNullException>(() =>
            new ArbiterHarnessGating(store, new FakeSquadGlobalRootResolver(Home), new NoClaudeHooks(), _files, new NoDeployment(), _paths, null!, _configs));
        Assert.Throws<ArgumentNullException>(() =>
            new ArbiterHarnessGating(store, new FakeSquadGlobalRootResolver(Home), new NoClaudeHooks(), _files, new NoDeployment(), _paths, _environment, null!));
    }

    /// <summary>
    /// The project turns the Arbiter on and only the prompt hook is installed for Copilot, so nothing evaluates its
    /// rules there. The harness still gets a row, without being asked into the global targets.
    /// </summary>
    [Fact]
    public void Build_WarnsOfAPromptOnlyCopilotHook_WhenTheProjectEnablesTheArbiter()
    {
        _files.CreateDirectory("/kw/home/.copilot");
        _files.CreateDirectory("/kw/home/.copilot/hooks");
        _files.WriteAllText("/kw/home/.copilot/hooks/kyber-arbiter.json", RenderedPromptHook());
        FakeSquadStateStore store = StoreOwning("hooks/kyber-arbiter.json", "copilot");
        KyberWeaveConfig enabled = new() { Arbiter = new ArbiterConfig { Enabled = true } };

        HarnessGatingReport report = Gating(store).Build(Root, Home, enabled, []);

        HarnessGatingRow row = Assert.Single(report.Rows, row => row.Token == "copilot");
        Assert.True(row.Ungated);
        Assert.DoesNotContain("copilot", report.UnlistedGlobalTokens);
    }

    /// <summary>
    /// Every harness now gets its user-level hook with the Arbiter off, and that hook only inserts prompts. It is no
    /// Arbiter hook the global targets forgot, and no gate, until the user configuration turns the Arbiter on.
    /// </summary>
    [Theory]
    [InlineData("claude", false)]
    [InlineData("claude", true)]
    [InlineData("cursor", false)]
    [InlineData("cursor", true)]
    [InlineData("codex", false)]
    [InlineData("codex", true)]
    [InlineData("factory", false)]
    [InlineData("factory", true)]
    [InlineData("devin", false)]
    [InlineData("devin", true)]
    [InlineData("antigravity", false)]
    [InlineData("antigravity", true)]
    [InlineData("kilo", false)]
    [InlineData("kilo", true)]
    [InlineData("opencode", false)]
    [InlineData("opencode", true)]
    [InlineData("pi", false)]
    [InlineData("pi", true)]
    [InlineData("commandcode", false)]
    [InlineData("commandcode", true)]
    public void Build_CallsAUserLevelHookAGate_OnlyWhenTheUserConfigTurnsTheArbiterOn(string token, bool userOn)
    {
        Assert.True(SquadTargetCatalog.TryResolve(token, out SquadTarget target));
        FakeSquadGlobalRootResolver roots = new(Home);
        string hookPath = ArbiterGlobalHookPaths.Resolve(target, Home, roots)!;
        _files.CreateDirectory(Path.GetDirectoryName(hookPath)!);
        string command = $"kyber-weave-arbiter hook --harness {token} --scope global";
        _files.WriteAllText(hookPath, UserHook(target, command));
        if (userOn)
        {
            _configs.WriteUserConfig(Home, "arbiter:\n  enabled: true\n");
        }

        FakeSquadStateStore store = StoreOwningBlockOrShim(target, token, hookPath, roots);

        HarnessGatingReport report = Gating(store).Build(Root, Home, KyberWeaveConfigDefaults.Product, []);

        Assert.Equal(userOn, report.UnlistedGlobalTokens.Contains(token));
        Assert.Equal(userOn, report.Rows.Any(row =>
            row.Token == token && row.State.Contains("gated by the global hook", StringComparison.Ordinal)));
    }

    private static string BeforeToolRegistration(SquadTarget target) => target switch
    {
        SquadTarget.Pi => "pi.on(\"tool_call\", run);",
        SquadTarget.CommandCode => "cmd.hooks({ beforeToolCall: run });",
        _ => "\"tool.execute.before\": 0;",
    };

    // The smallest user-level file each harness would run before a dispatch.
    private static string UserHook(SquadTarget target, string command)
    {
        JsonObject Grouped(string matcher) => new()
        {
            ["PreToolUse"] = new JsonArray(new JsonObject
            {
                ["matcher"] = matcher,
                ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = command }),
            }),
        };

        return target switch
        {
            SquadTarget.Claude => new JsonObject { ["hooks"] = Grouped("^(Agent|Task)$") }.ToJsonString(),
            SquadTarget.Codex => new JsonObject { ["hooks"] = Grouped("spawn_agent") }.ToJsonString(),
            SquadTarget.Devin => Grouped("^run_subagent$").ToJsonString(),
            SquadTarget.Factory => Grouped("Task").ToJsonString(),
            SquadTarget.Antigravity => new JsonObject { ["kyber-arbiter"] = Grouped("^invoke_subagent$") }.ToJsonString(),
            SquadTarget.Cursor => new JsonObject
            {
                ["hooks"] = new JsonObject
                {
                    ["preToolUse"] = new JsonArray(new JsonObject { ["matcher"] = "Task", ["command"] = command }),
                },
            }.ToJsonString(),
            SquadTarget.Copilot => RenderedPromptHook(),
            _ => $"{BeforeToolRegistration(target)}\nBun.spawn([\"kyber-weave-arbiter\", \"hook\", \"--harness\", \"{SquadTargetCatalog.GetToken(target)}\", \"--scope\", \"global\"]);",
        };
    }

    // A shim hook is recorded as a file under the harness's global root, every other hook as a block in a shared file.
    private static FakeSquadStateStore StoreOwningBlockOrShim(
        SquadTarget target, string token, string hookPath, FakeSquadGlobalRootResolver roots)
    {
        string relative = Path.GetRelativePath(roots.ResolveGlobalRoot(target), hookPath).Replace('\\', '/');
        if (hookPath.EndsWith(".ts", StringComparison.Ordinal))
        {
            return StoreOwning(relative, token);
        }

        FakeSquadStateStore store = new(new FakeSquadUserPaths(Home));
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3", SquadDeploymentScope.Global, Home, DateTimeOffset.UnixEpoch, [], [])
        {
            Blocks = [new SquadOwnedBlock(relative, token, CreatedFile: true, [])],
        });
        return store;
    }

    private static string RenderedPromptHook() => RenderedHook(includeWorkerGuard: false);

    private static string RenderedHook(bool includeWorkerGuard) => Encoding.UTF8.GetString(
        CopilotRenderer.RenderCliHooksFile(
            30, SquadDeploymentScope.Global, "hooks/kyber-arbiter.json", includeWorkerGuard).Content.Span);

    private ArbiterHarnessGating DeployedGating(FakeSquadStateStore store, FakeProcessEnvironment? environment = null) =>
        new(store, new FakeSquadGlobalRootResolver(Home), new NoClaudeHooks(), _files, new CopilotDeployment(), _paths,
            environment ?? _environment, _configs);

    private static bool IsReadOf(FileSystemOperation operation, string fileName) =>
        operation.Name == "ReadAllText" && operation.Path?.EndsWith(fileName, StringComparison.Ordinal) == true;

    private ArbiterHarnessGating Gating(FakeSquadStateStore store) =>
        new(store, new FakeSquadGlobalRootResolver(Home), new NoClaudeHooks(), _files, new NoDeployment(), _paths, _environment, _configs);

    /// <summary>A global receipt that records one file at the spelling the test names.</summary>
    private static FakeSquadStateStore StoreOwning(string relativePath, string target = "kilo")
    {
        FakeSquadStateStore store = new(new FakeSquadUserPaths(Home));
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Global,
            Home,
            DateTimeOffset.UnixEpoch,
            [],
            [new SquadOwnedFile(relativePath, Digest, target, Adopted: false)]));
        return store;
    }

    /// <summary>The project declares no Claude hook source, so only the other harnesses' rows are decided here.</summary>
    private sealed class NoClaudeHooks : IClaudeHookCoverage
    {
        public IReadOnlyList<string> EffectiveSources(string projectRoot, string homeDirectory, string? agentType) => [];

        public IReadOnlyList<string> CandidateSources(
            string projectRoot,
            string homeDirectory,
            string? agentType,
            string eventName,
            string toolName) => [];

        public IReadOnlyList<string> ProjectCandidateSources(
            string projectRoot,
            string homeDirectory,
            string eventName,
            string toolName) => [];
    }

    /// <summary>A Copilot project deployment exists, and it carries no dispatch hook.</summary>
    private sealed class CopilotDeployment() : ProjectDeployment(SquadTarget.Copilot);

    private class ProjectDeployment(SquadTarget deployed) : IArbiterUninstaller
    {
        public void Uninstall(string root, SquadDeploymentScope scope, string target) =>
            throw new InvalidOperationException("A gating report never uninstalls.");

        public bool HasDeployment(string root, SquadTarget target, SquadDeploymentScope scope) =>
            target == deployed && scope == SquadDeploymentScope.Project;

        public bool AnotherTargetIsDeployed(string root, SquadTarget target) => false;
    }

    /// <summary>No project deployment exists, so no row comes from one.</summary>
    private sealed class NoDeployment : IArbiterUninstaller
    {
        public void Uninstall(string root, SquadDeploymentScope scope, string target) =>
            throw new InvalidOperationException("A gating report never uninstalls.");

        public bool HasDeployment(string root, SquadTarget target, SquadDeploymentScope scope) => false;

        public bool AnotherTargetIsDeployed(string root, SquadTarget target) => false;
    }
}
