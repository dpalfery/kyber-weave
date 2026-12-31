using System.Text.Json;
using KyberWeave.Application.Arbiter;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Docs;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// A target listed in <c>arbiter.disabled-targets</c> keeps its hooks, so those hooks must judge nothing: the dispatch
/// hook only inserts the task prompt and the worker guard refuses nothing.
/// </summary>
public sealed class ArbiterDisabledTargetsRuntimeTests
{
    private const string Dispatcher = "conductor";
    private const string DisabledProject = "arbiter:\n  enabled: true\n  disabled-targets: [claude]\n";
    private const string Off = "Arbiter is off for claude (arbiter.disabled-targets)";

    [Fact]
    public async Task ProjectHook_ForADisabledTarget_EvaluatesNothing()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.Project.WriteRepoConfig(DisabledProject);

        HookRun run = await scenario.RunProject(Dispatch(scenario), Dispatcher);

        Assert.Equal(0, run.Exit);
        Assert.Contains(Off, run.Stderr, StringComparison.Ordinal);
        Assert.Equal(0, ArbiterGlobalHookScenario.DecisionLines(scenario.Project));
    }

    [Fact]
    public async Task UserHook_WhenTheProjectDisablesTheTarget_DefersAndEvaluatesNothing()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.Project.WriteRepoConfig(DisabledProject);

        HookRun run = await scenario.RunGlobal(Dispatch(scenario));

        Assert.Equal(0, run.Exit);
        Assert.Contains(ArbiterGlobalHookScenario.DeferredLog, run.Stderr, StringComparison.Ordinal);
        Assert.Equal(0, ArbiterGlobalHookScenario.DecisionLines(scenario.Project));
    }

    [Fact]
    public async Task UserHook_WhenTheUserConfigDisablesTheTarget_EvaluatesNothing()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.Project.WriteRepoConfig("arbiter:\n  provider:\n    kind: none\n");
        scenario.WriteHomeFile(".kyber-weave/kyber-weave.yml", DisabledProject);

        HookRun run = await scenario.RunGlobal(Dispatch(scenario));

        Assert.Equal(0, run.Exit);
        Assert.Contains(Off, run.Stderr, StringComparison.Ordinal);
        Assert.Equal(0, ArbiterGlobalHookScenario.DecisionLines(scenario.Project));
    }

    [Theory]
    [InlineData("arbiter:\n  enabled: true\n", "", true)]
    [InlineData(DisabledProject, "", false)]
    [InlineData("", DisabledProject, false)]
    [InlineData("arbiter:\n  enabled: true\n", DisabledProject, true)]
    [InlineData("arbiter: [\n", DisabledProject, true)]
    public void WorkerGuard_RefusesOnlyWhereTheArbiterStaysOn(string project, string user, bool refused)
    {
        using InMemoryArbiterHost host = InMemoryArbiterHost.Create();
        host.WriteRepoConfig(project);
        if (user.Length > 0)
        {
            host.Write(host.InHome(".kyber-weave", "kyber-weave.yml"), user);
        }

        string payload = JsonSerializer.Serialize(new
        {
            cwd = host.RepoRoot,
            hook_event_name = "PreToolUse",
            agent_id = "a-1",
            agent_type = "dev-medium",
            tool_name = "Bash",
            tool_input = new { command = "dotnet test" },
        });
        DateTimeOffset now = new(2026, 11, 12, 9, 0, 0, TimeSpan.Zero);
        ArbiterDispatchBudgetConfig budget = new(Minutes: 60, ToolCalls: 1);
        using StringWriter stdout = new();

        for (int call = 0; call < 2; call++)
        {
            host.Get<IWorkerGuard>().Run("claude", payload, stdout, TextWriter.Null, host.HomeDirectory, () => now, _ => budget);
        }

        Assert.Equal(refused, stdout.ToString().Length > 0);
    }

    /// <summary>An event that names no directory names no project, so the user list alone decides.</summary>
    [Theory]
    [InlineData(DisabledProject, true)]
    [InlineData("arbiter:\n  enabled: true\n", false)]
    public void IsOffForEvent_WithNoWorkingDirectory_AsksTheUserList(string user, bool off)
    {
        using InMemoryArbiterHost host = InMemoryArbiterHost.Create();
        host.Write(host.InHome(".kyber-weave", "kyber-weave.yml"), user);

        Assert.Equal(off, ArbiterDisabledTargets.IsOffForEvent(
            host.Files, host.Get<IHostConfigLoader>(), workingDirectory: null, host.HomeDirectory, "claude", TextWriter.Null));
    }

    /// <summary>A project that cannot be read is logged even when the user list cannot be read either.</summary>
    [Fact]
    public void IsOffForEvent_WithBothConfigurationsUnreadable_SaysWhy()
    {
        using InMemoryArbiterHost host = InMemoryArbiterHost.Create();
        host.Write(host.InWork(".kyber-weave", "kyber-weave.yml"), "arbiter: [\n");
        host.Write(host.InHome(".kyber-weave", "kyber-weave.yml"), "arbiter: [\n");
        using StringWriter log = new();

        Assert.False(ArbiterDisabledTargets.IsOffForEvent(
            host.Files, host.Get<IHostConfigLoader>(), host.WorkingDirectory, host.HomeDirectory, "claude", log));
        Assert.Contains("the project configuration cannot be read", log.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void WorkerGuard_ACallMadeWhileTheArbiterIsOff_SpendsNoBudget()
    {
        using InMemoryArbiterHost host = InMemoryArbiterHost.Create();
        host.WriteRepoConfig(string.Empty);
        string userConfig = host.InHome(".kyber-weave", "kyber-weave.yml");
        host.Write(userConfig, DisabledProject);
        string payload = JsonSerializer.Serialize(new
        {
            cwd = host.RepoRoot,
            hook_event_name = "PreToolUse",
            agent_id = "a-1",
            agent_type = "dev-medium",
            tool_name = "Bash",
            tool_input = new { command = "dotnet test" },
        });
        DateTimeOffset now = new(2026, 11, 12, 9, 0, 0, TimeSpan.Zero);
        ArbiterDispatchBudgetConfig budget = new(Minutes: 60, ToolCalls: 1);
        using StringWriter stdout = new();
        void Call() => host.Get<IWorkerGuard>().Run("claude", payload, stdout, TextWriter.Null, host.HomeDirectory, () => now, _ => budget);

        Call();
        Call();
        host.Write(userConfig, string.Empty);
        Call();

        Assert.Equal(string.Empty, stdout.ToString());
    }

    /// <summary>
    /// The point of keeping a hook: a marked dispatch still gets its task prompt after uninstall, at either scope,
    /// whichever configuration lists the target, on each token Squad's Copilot hooks pass.
    /// </summary>
    [Theory]
    [InlineData("claude", HookScope.Project, "claude", "")]
    [InlineData("claude", HookScope.Global, "claude", "")]
    [InlineData("claude", HookScope.Global, "", "claude")]
    [InlineData("copilot-cli", HookScope.Project, "copilot", "")]
    [InlineData("copilot-cli", HookScope.Global, "copilot", "")]
    [InlineData("copilot-cli", HookScope.Global, "", "copilot")]
    [InlineData("copilot-vscode", HookScope.Project, "copilot", "")]
    [InlineData("copilot-vscode", HookScope.Global, "copilot", "")]
    [InlineData("copilot-vscode", HookScope.Global, "", "copilot")]
    public async Task KeptHook_ForADisabledTarget_StillInsertsTheTaskPrompt(
        string harness, HookScope scope, string projectList, string userList)
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.Project.WriteRepoConfig(projectList.Length > 0
            ? $"arbiter:\n  enabled: true\n  disabled-targets: [{projectList}]\n"
            : "arbiter:\n  provider:\n    kind: none\n");
        if (userList.Length > 0)
        {
            scenario.WriteHomeFile(
                ".kyber-weave/kyber-weave.yml", $"arbiter:\n  enabled: true\n  disabled-targets: [{userList}]\n");
        }

        FixedPrompts prompts = new();
        HookCommand command = scenario.Project.HookCommand(
            scenario.Project.Registry(scenario.Project.Engine()), prompts: prompts);
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        int exit = await command.RunAsync(
            harness,
            null,
            MarkedDispatch(harness, scenario.ProjectRoot),
            stdout,
            stderr,
            scope,
            scope == HookScope.Global ? scenario.Home : null);

        Assert.Equal(0, exit);
        Assert.Contains("Implement the parser from the plan.", stdout.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, ArbiterGlobalHookScenario.DecisionLines(scenario.Project));
    }

    private static string MarkedDispatch(string harness, string root)
    {
        const string Prompt = "KYBER-ARBITER: true\nPLAN_FILE: docs/plans/plan.md\nTASK: T3\n\nDo it.";
        return harness switch
        {
            "copilot-cli" => JsonSerializer.Serialize(new
            {
                sessionId = "s-1",
                timestamp = 1789345600,
                cwd = root,
                toolName = "task",
                toolArgs = new { description = "T3", prompt = Prompt, agent_type = "dev-medium" },
            }),
            "copilot-vscode" => JsonSerializer.Serialize(new
            {
                session_id = "s-1",
                cwd = root,
                hook_event_name = "PreToolUse",
                tool_name = "runSubagent",
                tool_use_id = "toolu_vs",
                tool_input = new { description = "T3", prompt = Prompt, agentName = "dev-medium" },
            }),
            _ => ArbiterGlobalHookScenario.Dispatch(root, "toolu_marked", agentType: null, "dev-medium", Prompt),
        };
    }

    private sealed class FixedPrompts : ITaskPromptServiceFactory, ITaskPromptService
    {
        public ITaskPromptService ForRepository(string repositoryRoot, KyberWeaveConfig config) => this;

        public Task<ITaskPromptService> ForRepositoryAsync(
            string repositoryRoot, KyberWeaveConfig config, CancellationToken cancellationToken = default) =>
            Task.FromResult<ITaskPromptService>(this);

        public TaskPromptResult Build(TaskPromptRequest request, KyberWeaveConfig config) => new(
            true, "Implement the parser from the plan.", "dev-medium", "medium", "plan", request.Technology, [], null);

        public Task<TaskPromptResult> BuildAsync(
            TaskPromptRequest request, KyberWeaveConfig config, CancellationToken cancellationToken = default) =>
            Task.FromResult(Build(request, config));
    }

    private static string Dispatch(ArbiterGlobalHookScenario scenario) =>
        ArbiterGlobalHookScenario.Dispatch(
            scenario.ProjectRoot, "toolu_disabled", agentType: null, "csharp-dev", ArbiterGlobalHookScenario.UnmarkedPrompt);
}
