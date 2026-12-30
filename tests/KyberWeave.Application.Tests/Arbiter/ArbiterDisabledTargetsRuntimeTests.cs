using System.Text.Json;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;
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

    private static string Dispatch(ArbiterGlobalHookScenario scenario) =>
        ArbiterGlobalHookScenario.Dispatch(
            scenario.ProjectRoot, "toolu_disabled", agentType: null, "csharp-dev", ArbiterGlobalHookScenario.UnmarkedPrompt);
}
