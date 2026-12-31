using System.Text;
using System.Text.Json;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using KyberWeave.Tests.Fixtures;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Pins the global-scope Arbiter contract: the request is enabled at Global scope, hook command
/// lines carry the global scope flag, and global-scope target degradation reasons switch from the
/// old blanket <c>global-scope</c> record to the tiered reason codes that distinguish enforced,
/// degraded, partial and fallback-only targets.
/// </summary>
public sealed class ArbiterGlobalWiringTests : IDisposable
{
    private readonly InMemoryFileSystem _files = new();
    private readonly ArbiterSquadFixture _fixture;

    public ArbiterGlobalWiringTests()
    {
        _fixture = ArbiterSquadFixture.CreateInMemory(_files);
    }

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void EnabledArbiter_GlobalScope_WithEnabledRequest_IsNotNull()
    {
        SquadRenderRequest request = new SquadRenderRequest(
            SourceDirectory: _fixture.Path,
            Targets: [SquadTarget.Claude],
            Scope: SquadDeploymentScope.Global,
            Arbiter: new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: 30)).Prepared(_fixture);

        SquadHarnessRenderContext context = new(
            new SquadHarnessSpec(
                SquadTarget.Claude,
                "Claude",
                ".claude",
                "agents",
                SquadModelPolicy.NotRendered),
            request,
            null!,
            null);

        Assert.NotNull(context.EnabledArbiter);
        Assert.Equal(30, context.EnabledArbiter!.HookTimeoutSeconds);
    }

    [Fact]
    public async Task RenderAsync_EnabledArbiterUnderGlobalScope_RendersGlobalScopeFlagInHookCommandLines()
    {
        SquadRendererRegistry registry = _fixture.Registry([new CopilotRenderer()]);
        FixedGlobalRoots globalRoots = new(_fixture.Path);
        SquadRenderRequest projectRequest = new SquadRenderRequest(
            SourceDirectory: _fixture.Path,
            Targets: [SquadTarget.Copilot],
            Scope: SquadDeploymentScope.Project,
            Arbiter: new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: 5)).Prepared(_fixture, globalRoots);
        SquadRenderRequest globalRequest = new SquadRenderRequest(
            SourceDirectory: _fixture.Path,
            Targets: [SquadTarget.Copilot],
            Scope: SquadDeploymentScope.Global,
            Arbiter: new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: 5)).Prepared(_fixture, globalRoots);

        SquadRenderResult project = await registry.RenderAsync(projectRequest, globalRoots);
        SquadRenderResult global = await registry.RenderAsync(globalRequest, globalRoots);

        string projectText = string.Join("\n", project.Files.Select(file => Encoding.UTF8.GetString(file.Content.Span)));
        string globalText = string.Join("\n", global.Files.Select(file => Encoding.UTF8.GetString(file.Content.Span)));

        Assert.DoesNotContain("--scope global", projectText, StringComparison.Ordinal);
        Assert.Contains("--scope global", globalText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SquadTarget.Claude, "enforced-global")]
    [InlineData(SquadTarget.Codex, "enforced-global")]
    [InlineData(SquadTarget.Copilot, "enforced-global")]
    [InlineData(SquadTarget.OpenCode, "dispatch-unconfirmed")]
    [InlineData(SquadTarget.Pi, "partial")]
    [InlineData(SquadTarget.Warp, "fallback-only")]
    [InlineData(SquadTarget.CommandCode, "enforced-global")]
    public void TargetDegradations_GlobalScope_UsesTieredReasonCodes(SquadTarget target, string expectedReason)
    {
        SquadDegradationRecord record = Assert.Single(
            ArbiterHookWiring.TargetDegradations([target], SquadDeploymentScope.Global));

        Assert.Equal("arbiter-not-enforced", record.Code);
        Assert.Equal(expectedReason, record.Details);
    }

    /// <summary>
    /// With the Arbiter off, a global Copilot install gains one file, the hook that inserts a worker's task prompt.
    /// Every other rendered file is byte for byte what a render with no wiring produces.
    /// </summary>
    [Fact]
    public async Task RenderAsync_DisabledArbiterUnderGlobalScope_AddsOnlyTheCopilotDispatchHookFile()
    {
        const string hookPath = "hooks/kyber-arbiter.json";

        SquadRenderResult omitted = await RenderCopilotGloballyAsync(arbiter: null);
        SquadRenderResult disabled = await RenderCopilotGloballyAsync(
            new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: 5));

        Assert.DoesNotContain(omitted.Files, file => file.RelativePath == hookPath);
        Assert.Equal(
            omitted.Files.Select(file => file.RelativePath).Append(hookPath).Order(StringComparer.Ordinal),
            disabled.Files.Select(file => file.RelativePath).Order(StringComparer.Ordinal));
        foreach (SquadDeploymentFile expected in omitted.Files)
        {
            SquadDeploymentFile actual = Assert.Single(disabled.Files, file => file.RelativePath == expected.RelativePath);
            Assert.True(
                expected.Content.Span.SequenceEqual(actual.Content.Span),
                $"Global-scope render differs for {actual.RelativePath} when Arbiter is disabled.");
        }
    }

    /// <summary>
    /// The hook file a disabled Arbiter renders holds the dispatch hook on each event and no worker guard, because
    /// the guard is an Arbiter action.
    /// </summary>
    [Fact]
    public async Task RenderAsync_DisabledArbiterUnderGlobalScope_CopilotHookFileInsertsPromptsWithoutTheWorkerGuard()
    {
        const string command = "kyber-weave-arbiter hook --harness copilot-cli --scope global";

        SquadRenderResult disabled = await RenderCopilotGloballyAsync(
            new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: 5));

        SquadDeploymentFile hookFile = Assert.Single(
            disabled.Files,
            file => file.Target == "copilot" && file.RelativePath == "hooks/kyber-arbiter.json");
        using JsonDocument document = JsonDocument.Parse(hookFile.Content);
        JsonElement hooks = document.RootElement.GetProperty("hooks");
        foreach (string eventName in new[] { "preToolUse", "postToolUse", "subagentStop" })
        {
            JsonElement entry = Assert.Single(hooks.GetProperty(eventName).EnumerateArray());
            Assert.Equal(command, entry.GetProperty("bash").GetString());
            Assert.Equal(command, entry.GetProperty("powershell").GetString());
            Assert.Equal(5, entry.GetProperty("timeoutSec").GetInt32());
        }

        Assert.Equal("task", hooks.GetProperty("preToolUse")[0].GetProperty("matcher").GetString());
    }

    private async Task<SquadRenderResult> RenderCopilotGloballyAsync(SquadArbiterWiring? arbiter)
    {
        FixedGlobalRoots globalRoots = new(_fixture.Path);
        SquadRenderResult result = await _fixture.Registry([new CopilotRenderer()]).RenderAsync(new SquadRenderRequest(
            SourceDirectory: _fixture.Path,
            Targets: [SquadTarget.Copilot],
            Scope: SquadDeploymentScope.Global,
            Arbiter: arbiter).Prepared(_fixture, globalRoots), globalRoots);
        Assert.True(result.Success, string.Join("; ", result.Errors));
        return result;
    }

    private sealed class FixedGlobalRoots(string root) : ISquadGlobalRootResolver
    {
        public string ResolveGlobalRoot(SquadTarget target) => Path.Combine(root, SquadTargetCatalog.GetToken(target));

        /// <inheritdoc />
        public string? HomeDirectory => null;
    }
}
