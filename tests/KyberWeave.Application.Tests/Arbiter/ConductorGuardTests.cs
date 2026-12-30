using System.Text.Json;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.RunStart;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Arbiter;
using KyberWeave.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KyberWeave.Application.Tests.Arbiter;

/// <summary>Pins the Copilot conductor guard: what it denies, permits, and restates.</summary>
public sealed class ConductorGuardTests : IDisposable
{
    private const string Cwd = "/repo";
    private const string CopilotHome = "/home/me/.copilot";

    private readonly InMemoryArbiterHost _host;

    public ConductorGuardTests() =>
        _host = InMemoryArbiterHost.Create(services => services.AddSingleton<IFileLinkProbe>(new NoLinks()));

    public void Dispose() => _host.Dispose();

    private IConductorGuard Guard => _host.Get<IConductorGuard>();

    /// <summary>
    /// An agent file keeps the guard until the next <c>squad update</c>, so an uninstalled Arbiter must silence it at once.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnArbiterUninstalledForCopilot_SilencesTheGuard(bool listedByProject)
    {
        string config = listedByProject
            ? Path.Combine(Cwd, ".kyber-weave", "kyber-weave.yml")
            : _host.InHome(".kyber-weave", "kyber-weave.yml");
        _host.Write(config, "arbiter:\n  disabled-targets: [copilot]\n");
        string payload = Event("edit", new { path = "src/a.cs" });

        using StringWriter stdout = new();
        Guard.Run(payload, stdout, TextWriter.Null, copilotHome: CopilotHome, homeDirectory: _host.HomeDirectory);
        using StringWriter fast = new();
        bool answered = ConductorGuard.TryAnswer(
            payload, fast, TextWriter.Null, null, out _, cwd => Guard.IsArbiterOff(cwd, _host.HomeDirectory));

        using StringWriter awaited = new();
        await ((ConductorGuard)Guard).RunAsync(payload, awaited, TextWriter.Null, copilotHome: CopilotHome, homeDirectory: _host.HomeDirectory);

        Assert.True(answered);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(string.Empty, fast.ToString());
        Assert.Equal(string.Empty, awaited.ToString());
    }

    /// <summary>
    /// A project configuration that cannot be read may turn the Arbiter on, which overrides the user list, so the
    /// user list alone does not silence the guard, and the log says why.
    /// </summary>
    [Fact]
    public async Task AnUnreadableProjectConfig_KeepsTheGuardOn()
    {
        _host.Write(Path.Combine(Cwd, ".kyber-weave", "kyber-weave.yml"), "arbiter: [\n");
        _host.Write(_host.InHome(".kyber-weave", "kyber-weave.yml"), "arbiter:\n  disabled-targets: [copilot]\n");
        string payload = Event("edit", new { path = "src/a.cs" });

        using StringWriter stdout = new();
        using StringWriter log = new();
        Guard.Run(payload, stdout, log, copilotHome: CopilotHome, homeDirectory: _host.HomeDirectory);
        using StringWriter awaited = new();
        await ((ConductorGuard)Guard).RunAsync(payload, awaited, TextWriter.Null, copilotHome: CopilotHome, homeDirectory: _host.HomeDirectory);

        Assert.Contains("\"deny\"", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"deny\"", awaited.ToString(), StringComparison.Ordinal);
        Assert.Contains("the Arbiter stays on", log.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("edit")]
    [InlineData("create")]
    [InlineData("apply_patch")]
    [InlineData("rg")]
    [InlineData("web_fetch")]
    [InlineData("codegraph-codegraph_explore")]
    [InlineData("evil-arbiter_evaluate_agent_dispatch_or_return")]
    public void ProjectWorkTools_AreDenied(string tool)
    {
        Assert.Contains(tool, ReasonFor(Event(tool, new { path = "src/a.cs" })), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("task")]
    [InlineData("ask_user")]
    [InlineData("task_complete")]
    [InlineData("rename_chat")]
    [InlineData("update_todo")]
    [InlineData("tool_search_tool")]
    [InlineData("kyber-weave-docs_answer_question_from_repo_documentation")]
    [InlineData("kw-docs-docs_look_up_glossary_term_definition")]
    [InlineData("arbiter_evaluate_agent_dispatch_or_return")]
    [InlineData("arbiter_select_relevant_document_sections")]
    [InlineData("arbiter_classify_bot_review_comment")]
    [InlineData("kw-arbiter-arbiter_select_relevant_document_sections")]
    [InlineData("kw-arbiter-arbiter_classify_bot_review_comment")]
    public void DelegationAndBookkeepingTools_ArePermittedSilently(string tool)
    {
        Assert.Empty(Run(Event(tool, new { })));
    }

    [Theory]
    [InlineData("kyber-weave run start --harness copilot --type fix --slug a-b")]
    [InlineData("kyber-weave run start --harness copilot --type fix --slug a --failing-version 1.2.3 --resume copilot/fix/a --json")]
    [InlineData("kyber-weave doctor --ensure")]
    [InlineData("kyber-weave doctor --ensure /repo")]
    [InlineData("kyber-weave run start --harness copilot --type feat --slug a --brief --path plan --autonomy autonomous")]
    [InlineData("kyber-weave squad brief conductor --path intake --autonomy supervised")]
    [InlineData("kyber-weave squad brief architect --path finalize --plan docs/plans/2026-11-13-x.md --mode test-first")]
    [InlineData("kyber-weave docs tasks docs/plans/2026-11-13-x.md --list")]
    public void RunStartCommands_ArePermitted(string command)
    {
        Assert.Empty(Run(Event("bash", new { command })));
    }

    [Theory]
    [InlineData("git status")]
    [InlineData("kyber-weave run start")]
    [InlineData("kyber-weave run start --evil-flag x")]
    [InlineData("kyber-weave doctor --ensure --evil-flag")]
    [InlineData("kyber-weave doctor --ensure; rm -rf /")]
    [InlineData("kyber-weave run start --slug a && cat secrets")]
    [InlineData("kyber-weave run start --slug $(id)")]
    [InlineData("kyber-weave run start --slug `id`")]
    [InlineData("kyber-weave run start --slug a | tee x")]
    [InlineData("kyber-weave run start --slug a\nrm x")]
    [InlineData("kyber-weave run start --slug a --brief > out.txt")]
    [InlineData("kyber-weave run start --path elsewhere")]
    [InlineData("kyber-weave squad brief conductor && rm x")]
    [InlineData("kyber-weave squad brief conductor; rm x")]
    [InlineData("kyber-weave squad brief conductor | tee x")]
    [InlineData("kyber-weave squad brief conductor --plan $(id)")]
    [InlineData("kyber-weave squad brief conductor --plan `id`")]
    [InlineData("kyber-weave squad brief conductor --plan ../../etc/passwd")]
    [InlineData("kyber-weave squad brief conductor --from /tmp/evil")]
    [InlineData("kyber-weave squad brief conductor\nrm x")]
    [InlineData("kyber-weave docs tasks docs/plans/x.md --write")]
    [InlineData("kyber-weave docs tasks docs/plans/x.md --check")]
    [InlineData("kyber-weave docs tasks docs/plans/x.md")]
    [InlineData("kyber-weave docs tasks docs/plans/x.md --list 2> err")]
    [InlineData("kyber-weave docs validate .")]
    public void OtherCommands_AreDenied(string command)
    {
        Assert.NotEmpty(ReasonFor(Event("bash", new { command })));
    }

    [Theory]
    [InlineData("/home/me/.copilot/agents/conductor/references/plan-path.md")]
    [InlineData("/home/me/.copilot/agent-references/conductor/references/plan-path.md")]
    [InlineData(".github/agents/conductor/references/plan-path.md")]
    [InlineData(".github/agent-references/conductor/references/plan-path.md")]
    [InlineData("AGENTS.md")]
    [InlineData("/repo/6-Docs/plans/README.md")]
    [InlineData("docs/specs/feature/tasks.md")]
    [InlineData("docs/todo/item.md")]
    [InlineData("docs/plans/2026-11-12-widget.tasks.yml")]
    [InlineData("/home/me/.copilot/skills/delivery-execution/SKILL.md")]
    [InlineData("/home/me/.copilot/skills/delivery-execution/references/gate.md")]
    [InlineData(".github/skills/delivery-execution/SKILL.md")]
    public void ContractFiles_ArePermitted(string path)
    {
        Assert.Empty(Run(Event("view", new { path })));
    }

    [Theory]
    [InlineData("src/App.cs")]
    [InlineData("README.md")]
    [InlineData("docs/plans/../../src/notes.md")]
    [InlineData("/elsewhere/plans/x.md")]
    [InlineData("/home/me/.copilot/config.json")]
    [InlineData("src/skills/x.cs")]
    [InlineData("docs/plans/code.cs")]
    [InlineData("web/specs/login.spec.ts")]
    [InlineData("evil/agents/conductor/secret.md")]
    [InlineData("/tmp/agents/conductor/secret.md")]
    public void OtherFiles_AreDenied(string path)
    {
        Assert.NotEmpty(ReasonFor(Event("view", new { path })));
    }

    [Theory]
    [InlineData("edit")]
    [InlineData("create")]
    [InlineData("apply_patch")]
    public void WritingAPlanningFile_IsStillDenied(string tool)
    {
        Assert.Contains(tool, ReasonFor(Event(tool, new { path = "docs/plans/2026-11-12-widget.tasks.yml" })), StringComparison.Ordinal);
    }

    [Fact]
    public void AConfiguredPlanningDirectory_IsReadable()
    {
        string repo = _host.InWork("guard-config");
        _ = _host.WriteRepoConfig("ontology:\n  docs-root: handbook\nconfig-reg:\n  plan-index: handbook/roadmap/README.md\n", repo);

        Assert.Empty(RunIn(repo, "handbook/roadmap/widget.tasks.yml"));
        Assert.Contains("deny", RunIn(repo, "handbook/guide.md"), StringComparison.Ordinal);
    }

    [Fact]
    public void ArgumentsSentAsAJsonString_AreRead()
    {
        string json = JsonSerializer.Serialize(new
        {
            cwd = Cwd,
            toolName = "bash",
            toolArgs = JsonSerializer.Serialize(new { command = "git status" }),
        });

        Assert.NotEmpty(ReasonFor(json));
    }

    [Fact]
    public void ABatchWithOneBlockedTool_IsDenied()
    {
        string json = JsonSerializer.Serialize(new
        {
            cwd = Cwd,
            toolCalls = new object[]
            {
                new { name = "task", args = new { } },
                new { name = "edit", args = new { path = "a.cs" } },
            },
        });

        Assert.Contains("edit", ReasonFor(json), StringComparison.Ordinal);
    }

    [Fact]
    public void AWorkerToolCall_IsPermitted()
    {
        string json = JsonSerializer.Serialize(new { cwd = Cwd, agentId = "a1", parentAgentId = "p1", agentType = "dev-medium", toolName = "edit", toolArgs = new { } });

        Assert.Empty(Run(json));
    }

    [Theory]
    [InlineData("{\"cwd\":\"/repo\",\"agentId\":\"a1\",\"toolName\":\"edit\",\"toolArgs\":{}}")]
    [InlineData("{\"cwd\":\"/repo\",\"agent_id\":\"a1\",\"toolName\":\"edit\",\"toolArgs\":{}}")]
    [InlineData("{\"cwd\":\"/repo\",\"agentId\":\"a1\",\"parentAgentId\":\"p1\",\"toolName\":\"edit\",\"toolArgs\":{}}")]
    [InlineData("{\"cwd\":\"/repo\",\"agentId\":\"a1\",\"parentAgentId\":\"p1\",\"agentType\":\"conductor\",\"toolName\":\"edit\",\"toolArgs\":{}}")]
    [InlineData("{\"cwd\":\"/repo\",\"toolName\":\"edit\",\"toolArgs\":{\"agentId\":\"a1\",\"parentAgentId\":\"p1\",\"agentType\":\"x\"}}")]
    public void AnIncompleteOrForgedWorkerId_IsDenied(string json)
    {
        Assert.Contains("edit", ReasonFor(json), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"toolName\":\"bash\",\"toolArgs\":\"not json\"}")]
    public void UnreadableEvents_AreDenied(string json)
    {
        Assert.NotEmpty(ReasonFor(json));
    }

    [Fact]
    public void AToolCallCarryingAPromptField_IsStillDenied()
    {
        string json = JsonSerializer.Serialize(new { cwd = Cwd, transformedPrompt = "hi", toolName = "edit", toolArgs = new { } });

        Assert.Contains("edit", ReasonFor(json), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOverlongPath_IsDeniedNotThrown()
    {
        Assert.NotEmpty(ReasonFor(Event("view", new { path = $"docs/plans/{new string('a', 100_000)}\0.md" })));
    }

    [Fact]
    public async Task GuardVerb_DeniesWhenStdinCannotBeRead()
    {
        using StringWriter stdout = new();
        using StringReader closed = new(string.Empty);
        closed.Dispose();

        int exit = await KyberWeave.Arbiter.Composition.DispatchAsync(["guard"], closed, stdout, TextWriter.Null);

        Assert.Equal(0, exit);
        Assert.Contains("\"deny\"", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GuardVerb_DeniesWhenStdinAndStderrBothFail()
    {
        using StringWriter stdout = new();
        using StringReader closedIn = new(string.Empty);
        using StringWriter closedErr = new();
        closedIn.Dispose();
        await closedErr.DisposeAsync();

        int exit = await KyberWeave.Arbiter.Composition.DispatchAsync(["guard"], closedIn, stdout, closedErr);

        Assert.Equal(0, exit);
        Assert.Contains("\"deny\"", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ARelativeCopilotHome_GrantsNothing()
    {
        using StringWriter stdout = new();
        Guard.Run(Event("view", new { path = ".copilot/agents/conductor/x.md" }), stdout, TextWriter.Null, copilotHome: ".copilot");

        Assert.Contains("deny", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void GuardCommandLine_AcceptsADottedServerName()
    {
        Assert.Equal("kyber-weave-arbiter guard --allow-mcp my.server", ArbiterHookWiring.GuardCommandLine("my.server"));
        Assert.Throws<ArgumentException>(() => ArbiterHookWiring.GuardCommandLine("a b"));
    }

    [Fact]
    public void AllowedMcpServer_IsPermittedOnlyWhenNamed()
    {
        using StringWriter stdout = new();
        Guard.Run(Event("operator-channel-send", new { }), stdout, TextWriter.Null, "operator-channel", CopilotHome);

        Assert.Empty(stdout.ToString());
        Assert.NotEmpty(ReasonFor(Event("operator-channel-send", new { })));
    }

    [Theory]
    [InlineData("kyber-weave run start --harness copilot --type fix --slug ../../evil")]
    [InlineData("kyber-weave run start --harness ../x --type fix --slug a")]
    [InlineData("kyber-weave run start --harness copilot --type fix --slug a --resume ../main")]
    [InlineData("kyber-weave run start --harness copilot --type fix --slug a --resume /etc/x")]
    [InlineData("kyber-weave run start --harness copilot --type fix --slug a --resume .hidden")]
    [InlineData("kyber-weave run start --harness copilot --type fix --slug a --failing-version 1/2")]
    public void RunStartValuesThatTraverse_AreDenied(string command)
    {
        Assert.NotEmpty(ReasonFor(Event("bash", new { command })));
    }

    [Fact]
    public void AFailingStdout_StillReturnsZero()
    {
        using StringWriter closed = new();
        closed.Dispose();

        Assert.Equal(0, Guard.Run(Event("edit", new { }), closed, TextWriter.Null, copilotHome: CopilotHome));
    }

    [Fact]
    public void TheFailureLog_IsOneLine()
    {
        using StringWriter stdout = new();
        using StringWriter log = new();
        Guard.Run("{\"toolName\":\"bash\",\"toolArgs\":\"not\\njson\"}", stdout, log, copilotHome: CopilotHome);

        Assert.Single(log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void ModelFacingPrompt_GetsTheWorkflowAppended()
    {
        string json = JsonSerializer.Serialize(new { cwd = Cwd, transformedPrompt = "Complete the original task." });

        using JsonDocument answer = JsonDocument.Parse(Run(json));
        string modified = answer.RootElement.GetProperty("modifiedTransformedPrompt").GetString()!;

        Assert.StartsWith("Complete the original task.", modified, StringComparison.Ordinal);
        Assert.EndsWith(ConductorGuard.WorkflowReminder, modified, StringComparison.Ordinal);
    }

    [Fact]
    public void ARunRecord_IsPermittedAndTheRestOfHomeIsNot()
    {
        string home = _host.InHome("runrecord-home");
        string runs = Path.Combine(home, ".kyber-weave", "runs");
        _host.Files.CreateDirectory(runs);

        Assert.Empty(RunIn(Cwd, Path.Combine(runs, "claude-feat-run.json"), home));
        Assert.NotEmpty(RunIn(Cwd, Path.Combine(home, ".kyber-weave", "credentials.json"), home));
        Assert.NotEmpty(RunIn(Cwd, Path.Combine(runs, "..", "secrets.json"), home));
    }

    /// <summary>
    /// A record names the branch its worktree has checked out, so declaring the records again makes a worktree a test
    /// had scripted as reused live once more, exactly as a fresh <c>run start</c> does. Seeding only the worktrees the
    /// dictionary did not already hold left the first declaration in place and the second run invisible.
    /// </summary>
    [Fact]
    public void AReDeclaredRunRecordMakesItsWorktreeLiveAgain()
    {
        const string worktree = "/repo-worktree";
        string repository = "/repo/.git";
        string home = "/home";
        FakeRunStateStore runs = new()
        {
            Records = [new RunRecord(repository, "opencode/fix/a", worktree, DateTimeOffset.UtcNow)],
        };
        runs.MarkWorktreeReused(worktree, "opencode/other/b");
        Assert.False(runs.HasLiveRun(home, repository));

        runs.Records = [new RunRecord(repository, "opencode/fix/a", worktree, DateTimeOffset.UtcNow.AddMinutes(1))];

        Assert.True(runs.HasLiveRun(home, repository));
    }

    private sealed class NoLinks : IFileLinkProbe
    {
        public bool HasLinkBelow(string root, string fullPath) => false;
    }

    /// <summary>
    /// A record outlives its run: a worktree reused for another branch is not the run's worktree, so no run is live.
    /// The fake the unit tests seed must say so too, or a test passes while production refuses the dispatch.
    /// </summary>
    [Fact]
    public void ADispatchIsRefusedWhenTheRunsWorktreeHasAnotherBranchCheckedOut()
    {
        const string worktree = "/repo-worktree";
        FakeRunStateStore runs = new()
        {
            Records = [new RunRecord("/repo/.git", "opencode/fix/a", worktree, DateTimeOffset.UtcNow)],
        };
        runs.MarkWorktreeReused(worktree, "opencode/other/b");

        using InMemoryArbiterHost host = InMemoryArbiterHost.Create(services =>
        {
            services.AddSingleton<IFileLinkProbe>(new NoLinks());
            services.AddSingleton<IRunStateStore>(runs);
        });
        host.Files.CreateDirectory(Cwd);
        host.Files.CreateDirectory(worktree);
        host.Git.CommonDirectory = "/repo/.git";
        host.Git.Worktrees[Cwd] = [Cwd, worktree];
        string home = host.InHome("stale-run");

        using StringWriter stdout = new();
        host.Get<IConductorGuard>().Run(
            JsonSerializer.Serialize(new
            {
                cwd = Cwd,
                toolName = "task",
                toolArgs = new { agent_type = "dev-hard", prompt = "KYBER-ARBITER: true\nTASK: T1\n\nGo." },
            }),
            stdout,
            TextWriter.Null,
            copilotHome: CopilotHome,
            homeDirectory: home);

        Assert.Contains("KW-ARB-RUN-001", stdout.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Run 9's layout: the Copilot session started in the canonical checkout while `run start` put the plan and its
    /// task file in a worktree. The conductor may read the plan it is asked to work from, in that worktree.
    /// </summary>
    [Fact]
    public void APlanInTheRunWorktree_IsReadableWhileThePayloadCwdIsTheCanonicalCheckout()
    {
        string main = ArbiterTestRoots.Under("kw", "canonical");
        string worktree = ArbiterTestRoots.Under("kw", "run");
        _host.Files.CreateDirectory(main);
        _host.Files.CreateDirectory(Path.Combine(worktree, "docs", "plans"));
        string plan = Path.Combine(worktree, "docs", "plans", "2026-11-18-run.md");
        _host.Write(plan, "# Plan\n");
        _host.Write(Path.Combine(worktree, "docs", "plans", "2026-11-18-run.tasks.yml"), "schema: 2\n");
        _host.Git.CommonDirectory = Path.Combine(main, ".git");
        _host.Git.Worktrees[main] = [main, worktree];

        Assert.Empty(RunIn(main, plan));
    }

    private static string Event(string tool, object arguments) =>
        JsonSerializer.Serialize(new { cwd = Cwd, toolName = tool, toolArgs = arguments });

    private string Run(string json)
    {
        using StringWriter stdout = new();
        Assert.Equal(0, Guard.Run(json, stdout, TextWriter.Null, copilotHome: CopilotHome));
        return stdout.ToString();
    }

    private string RunIn(string cwd, string path, string? home = null)
    {
        using StringWriter stdout = new();
        Guard.Run(
            JsonSerializer.Serialize(new { cwd, toolName = "view", toolArgs = new { path } }),
            stdout,
            TextWriter.Null,
            copilotHome: CopilotHome,
            homeDirectory: home);
        return stdout.ToString();
    }

    private string ReasonFor(string json)
    {
        using JsonDocument answer = JsonDocument.Parse(Run(json));
        Assert.Equal("deny", answer.RootElement.GetProperty("permissionDecision").GetString());
        return answer.RootElement.GetProperty("permissionDecisionReason").GetString()!;
    }
}
