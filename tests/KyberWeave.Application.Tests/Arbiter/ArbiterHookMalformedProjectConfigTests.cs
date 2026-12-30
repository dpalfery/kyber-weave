using System.Security;
using System.Text.Json;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Core.Configuration;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// A project config file that is there but does not load stops a task dispatch and names the file and the error, so no
/// worker starts with only its header lines. Every other event, and a project with no config file, is still allowed. The
/// whole hook command is also run in the integration project.
/// </summary>
public sealed class ArbiterHookMalformedProjectConfigTests : IDisposable
{
    private const string BrokenYaml = "invalid: yaml: : content";
    private const string TaskDispatch = "KYBER-ARBITER: true\nPLAN_FILE: docs/plans/plan.md\nTASK: T3\n\nImplement the parser.";

    private readonly ArbiterGlobalHookScenario _scenario = ArbiterGlobalHookScenario.Create();

    public void Dispose() => _scenario.Dispose();

    [Fact]
    public void GlobalScope_LoadingABrokenProjectConfig_NamesTheFileAndTheError()
    {
        InMemoryArbiterHost host = _scenario.Project;
        host.Write(UserHostConfigPath.Of(host.HomeDirectory), "arbiter:\n  enabled: true\n");
        string config = host.WriteRepoConfig(BrokenYaml);

        ProjectConfigLoadException ex = Assert.Throws<ProjectConfigLoadException>(() =>
            host.LoadHostConfig(_scenario.ProjectRoot, HookScope.Global, host.HomeDirectory));

        Assert.Equal(config, ex.ConfigPath);
        Assert.StartsWith("line 1, column ", ex.Error, StringComparison.Ordinal);
        Assert.Contains("KW-ARB-HOOK-001", ex.Message, StringComparison.Ordinal);
        Assert.Contains("failed to load project config", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HookScope.Project)]
    [InlineData(HookScope.Global)]
    public async Task ABrokenProjectConfig_StopsTheTaskDispatchAndShowsTheUserTheFile(HookScope scope)
    {
        string config = _scenario.Project.WriteRepoConfig(BrokenYaml);
        string payload = ArbiterGlobalHookScenario.Dispatch(
            _scenario.ProjectRoot, "toolu-broken-1", "conductor", "dev-medium", TaskDispatch);

        HookRun run = scope == HookScope.Global
            ? await _scenario.RunGlobal(payload)
            : await _scenario.RunProject(payload, "conductor");

        Assert.Equal(0, run.Exit);
        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        JsonElement decision = document.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("deny", decision.GetProperty("permissionDecision").GetString());
        string reason = decision.GetProperty("permissionDecisionReason").GetString()!;
        Assert.Contains(config, reason, StringComparison.Ordinal);
        Assert.Contains("could not be loaded", reason, StringComparison.Ordinal);
        Assert.Equal(reason, document.RootElement.GetProperty("systemMessage").GetString());
    }

    // A security refusal is not an IOException, and it must not slip past the loader into a bare allow.
    [Fact]
    public async Task AConfigTheProcessMayNotRead_StopsTheTaskDispatchToo()
    {
        string config = _scenario.Project.WriteRepoConfig("arbiter:\n  enabled: true\n");
        _scenario.Project.Files.FailWhen(
            operation => operation.Name == "ReadAllText" && operation.Path == config,
            new SecurityException("locked down"));
        string payload = ArbiterGlobalHookScenario.Dispatch(
            _scenario.ProjectRoot, "toolu-broken-2", "conductor", "dev-medium", TaskDispatch);

        HookRun run = await _scenario.RunProject(payload, "conductor");

        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        JsonElement decision = document.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("deny", decision.GetProperty("permissionDecision").GetString());
        Assert.Contains("locked down", decision.GetProperty("permissionDecisionReason").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABrokenProjectConfig_StopsACursorDispatchInCursorsOwnShape()
    {
        string config = _scenario.Project.WriteRepoConfig(BrokenYaml);
        string payload = ArbiterGlobalHookScenario.CursorTaskDispatch(_scenario.ProjectRoot);

        HookRun run = await _scenario.RunGlobal(payload, "cursor");

        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        Assert.Equal("deny", document.RootElement.GetProperty("permission").GetString());
        Assert.Contains(config, document.RootElement.GetProperty("user_message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABrokenProjectConfig_AllowsAnEventThatStartsNoWorker()
    {
        _scenario.Project.WriteRepoConfig(BrokenYaml);
        string payload = ArbiterGlobalHookScenario.PostDispatch(
            _scenario.ProjectRoot, "toolu-broken-2", "conductor", "dev-medium", TaskDispatch);

        HookRun run = await _scenario.RunProject(payload, "conductor");

        Assert.Equal(0, run.Exit);
        Assert.Empty(run.Stdout);
        Assert.Contains("KW-ARB-HOOK-001", run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABrokenProjectConfig_AllowsADispatchTheHookGivesNoTaskPrompt()
    {
        _scenario.Project.WriteRepoConfig(BrokenYaml);
        string payload = ArbiterGlobalHookScenario.Dispatch(
            _scenario.ProjectRoot, "toolu-broken-3", "conductor", "dev-medium", ArbiterGlobalHookScenario.UnmarkedPrompt);

        HookRun run = await _scenario.RunProject(payload, "conductor");

        Assert.Empty(run.Stdout);
        Assert.Contains("KW-ARB-HOOK-001", run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoProjectConfigFile_StillAllowsTheDispatch()
    {
        using InMemoryArbiterHost host = InMemoryArbiterHost.Create();
        string payload = ArbiterGlobalHookScenario.Dispatch(
            host.RepoRoot, "toolu-missing-1", "conductor", "dev-medium", TaskDispatch);

        HookRun run = await ArbiterGlobalHookScenario.Run(host, "claude", "conductor", payload, HookScope.Project, null);

        Assert.Equal(0, run.Exit);
        Assert.Empty(run.Stdout);
        Assert.Contains("KW-ARB-HOOK-001", run.Stderr, StringComparison.Ordinal);
    }
}
