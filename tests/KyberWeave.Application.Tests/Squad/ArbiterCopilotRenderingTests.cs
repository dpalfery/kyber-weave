using System.Text;
using System.Text.Json;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using KyberWeave.Tests.Fixtures;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace KyberWeave.Tests;

/// <summary>
/// Pins the two Arbiter hook surfaces the <see cref="CopilotRenderer"/> lowers to: the
/// <c>hooks</c> frontmatter on VS Code agent files (<c>--harness copilot-vscode</c>, [F2]),
/// the owned Copilot CLI hook file at <c>.github/hooks/kyber-arbiter.json</c>
/// (<c>--harness copilot-cli</c>, [F3]), and that nothing hook-shaped renders when the
/// wiring is disabled or the scope is Global (Req 22.2).
/// </summary>
public sealed class ArbiterCopilotRenderingTests : IDisposable
{
    private static readonly string[] DispatcherAgents =
        [ArbiterSquadFixture.Conductor, ArbiterSquadFixture.Architect, ArbiterSquadFixture.ProductOwner, ArbiterSquadFixture.CodeReviewer];

    private static readonly string[] GuardedAgents =
        [ArbiterSquadFixture.CsharpDev, ArbiterSquadFixture.TestDev, ArbiterSquadFixture.GithubDevops];

    private static readonly string[] UnguardedAgents = [ArbiterSquadFixture.DocsDev, ArbiterSquadFixture.ResearchAgent];

    private static readonly string[] ConductorGuardEvents = ["preToolUse", "userPromptTransformed"];

    private const string CliHooksFilePath = ".github/hooks/kyber-arbiter.json";
    private const int HookTimeoutSeconds = 30;

    private readonly InMemoryFileSystem _files = new();
    private readonly ArbiterSquadFixture _fixture;

    public ArbiterCopilotRenderingTests()
    {
        _fixture = ArbiterSquadFixture.CreateInMemory(_files);
    }

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task RenderAsync_WiresDispatcherAgentsWithPreAndPostToolUseFrontmatterHooks()
    {
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        foreach (string agentName in DispatcherAgents)
        {
            YamlMappingNode frontmatter = FrontmatterOf(AgentFile(result, agentName, SquadDeploymentScope.Project), agentName);
            AssertHookLists(frontmatter, agentName, expectPostToolUse: true);
        }
    }

    [Fact]
    public async Task RenderAsync_WiresGuardedAgentsWithASinglePreToolUseFrontmatterHookList()
    {
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        foreach (string agentName in GuardedAgents)
        {
            YamlMappingNode frontmatter = FrontmatterOf(AgentFile(result, agentName, SquadDeploymentScope.Project), agentName);
            AssertHookLists(frontmatter, agentName, expectPostToolUse: false);
        }
    }

    [Fact]
    public async Task RenderAsync_LeavesUnwiredAgentsWithoutHooksFrontmatter()
    {
        // Req 25.3: agents outside the dispatcher and guarded rosters — docs-dev and the
        // read-only research agent — must keep unguarded dispatch, so no hooks frontmatter.
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        foreach (string agentName in UnguardedAgents)
        {
            YamlMappingNode frontmatter = FrontmatterOf(AgentFile(result, agentName, SquadDeploymentScope.Project), agentName);
            Assert.False(
                frontmatter.Children.ContainsKey(new YamlScalarNode("hooks")),
                $"Agent '{agentName}' must not carry a 'hooks' frontmatter entry.");
        }
    }

    [Fact]
    public async Task RenderAsync_WritesTheOwnedCopilotCliHookFileWithTaskMatcherAndBothShells()
    {
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        SquadDeploymentFile hooksFile = Assert.Single(result.Files, file => file.RelativePath == CliHooksFilePath);
        Assert.Equal("copilot", hooksFile.Target);

        using JsonDocument document = JsonDocument.Parse(hooksFile.Content);
        JsonElement root = document.RootElement;
        Assert.Equal(JsonValueKind.Object, root.ValueKind);
        Assert.Equal(1, root.GetProperty("version").GetInt32());

        JsonElement hooks = root.GetProperty("hooks");
        Assert.Equal(
            new HashSet<string> { "preToolUse", "postToolUse", "subagentStop" },
            hooks.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal));

        foreach (string eventName in new[] { "preToolUse", "postToolUse" })
        {
            JsonElement entry = Assert.Single(hooks.GetProperty(eventName).EnumerateArray());
            Assert.Equal(
                new HashSet<string> { "type", "matcher", "bash", "powershell", "timeoutSec" },
                entry.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal));
            Assert.Equal("command", entry.GetProperty("type").GetString());
            Assert.Equal("task", entry.GetProperty("matcher").GetString());
            Assert.Equal("kyber-weave-arbiter hook --harness copilot-cli", entry.GetProperty("bash").GetString());
            Assert.Equal("kyber-weave-arbiter hook --harness copilot-cli", entry.GetProperty("powershell").GetString());
            Assert.Equal(HookTimeoutSeconds, entry.GetProperty("timeoutSec").GetInt32());
        }

        // A background task's only return is the end of each of its agent's turns, which has no tool to match on.
        JsonElement stop = Assert.Single(hooks.GetProperty("subagentStop").EnumerateArray());
        Assert.Equal(
            new HashSet<string> { "type", "bash", "powershell", "timeoutSec" },
            stop.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal));
        Assert.Equal("kyber-weave-arbiter hook --harness copilot-cli", stop.GetProperty("bash").GetString());
        Assert.Equal("kyber-weave-arbiter hook --harness copilot-cli", stop.GetProperty("powershell").GetString());
        Assert.Equal(HookTimeoutSeconds, stop.GetProperty("timeoutSec").GetInt32());
    }

    [Fact]
    public async Task RenderAsync_DisabledArbiter_RendersTheDispatchHookForDispatchersOnly()
    {
        // Prompt insertion runs with the Arbiter off, so a dispatcher's frontmatter and the project CLI hook file
        // carry the dispatch hook. A guarded worker's own calls are not gated, so its file has no hook.
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        SquadDeploymentFile cliHooks = Assert.Single(result.Files, file => file.RelativePath == CliHooksFilePath);
        string cliText = System.Text.Encoding.UTF8.GetString(cliHooks.Content.Span);
        Assert.True(cliText.Contains("kyber-weave-arbiter hook", StringComparison.Ordinal), cliText);
        foreach (string agentName in DispatcherAgents)
        {
            YamlMappingNode frontmatter = FrontmatterOf(AgentFile(result, agentName, SquadDeploymentScope.Project), agentName);
            Assert.True(
                frontmatter.Children.ContainsKey(new YamlScalarNode("hooks")),
                $"Dispatcher '{agentName}' must carry the dispatch hook while the wiring is disabled.");
        }

        foreach (string agentName in GuardedAgents)
        {
            YamlMappingNode frontmatter = FrontmatterOf(AgentFile(result, agentName, SquadDeploymentScope.Project), agentName);
            Assert.False(
                frontmatter.Children.ContainsKey(new YamlScalarNode("hooks")),
                $"Guarded agent '{agentName}' must not carry a hook while the wiring is disabled.");
        }
    }

    [Fact]
    public async Task RenderAsync_TheShippedProviderBudget_RendersThirtySecondHooksOnEveryEntry()
    {
        // The rendered timeout is derived from the provider budget: the shipped 3 s plus 2 s of headroom used to
        // render 5 s, and a fan-out of concurrent hooks blew through it (run 13). Every entry the Arbiter owns,
        // dispatch, stop and worker guard alike, now carries the shared floor.
        int rendered = ArbiterHookTimeout.SecondsFor(ArbiterProviderConfig.DefaultNone.TimeoutMs);
        Assert.Equal(30, rendered);

        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: rendered),
            SquadDeploymentScope.Project);

        SquadDeploymentFile hooksFile = Assert.Single(result.Files, file => file.RelativePath == CliHooksFilePath);
        using JsonDocument document = JsonDocument.Parse(hooksFile.Content);
        List<int> timeouts = [];
        foreach (JsonProperty container in document.RootElement.GetProperty("hooks").EnumerateObject())
        {
            foreach (JsonElement entry in container.Value.EnumerateArray())
            {
                timeouts.Add(entry.GetProperty("timeoutSec").GetInt32());
            }
        }

        Assert.NotEmpty(timeouts);
        Assert.All(timeouts, timeout => Assert.Equal(rendered, timeout));
    }

    [Fact]
    public async Task RenderAsync_EnabledArbiterUnderGlobalScope_RendersOnlyTheConductorGuard()
    {
        // Req 22.4: a global install reads no project configuration, so even an enabled
        // wiring renders no dispatch gate. Only the conductor's own role guard remains. Under Global scope the .github/ prefix is
        // stripped, so agents resolve from agents/<name>.agent.md.
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Global);

        Assert.DoesNotContain(result.Files, file => file.RelativePath == CliHooksFilePath);
        foreach (string agentName in DispatcherAgents.Concat(GuardedAgents))
        {
            YamlMappingNode frontmatter = FrontmatterOf(AgentFile(result, agentName, SquadDeploymentScope.Global), agentName);
            if (agentName == ArbiterSquadFixture.Conductor)
            {
                YamlMappingNode hooks = Assert.IsType<YamlMappingNode>(frontmatter.Children[new YamlScalarNode("hooks")]);
                Assert.Equal(ConductorGuardEvents.OrderBy(name => name, StringComparer.Ordinal), hooks.Children.Keys.Select(key => ((YamlScalarNode)key).Value!).OrderBy(name => name, StringComparer.Ordinal));
                continue;
            }

            Assert.False(
                frontmatter.Children.ContainsKey(new YamlScalarNode("hooks")),
                $"Agent '{agentName}' must not carry a 'hooks' frontmatter entry under Global scope.");
        }
    }

    [Fact]
    public async Task RenderAsync_DisabledArbiter_ChangesOnlyTheDispatchHookSurface()
    {
        SquadRenderResult omitted = await RenderAsync(null, SquadDeploymentScope.Project);
        SquadRenderResult disabled = await RenderAsync(
            new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        Assert.Equal(
            omitted.Files.Select(file => (file.Target, file.RelativePath)).Append(("copilot", CliHooksFilePath)).Order().ToList(),
            disabled.Files.Select(file => (file.Target, file.RelativePath)).Order().ToList());
        foreach (SquadDeploymentFile file in disabled.Files.Where(file => file.RelativePath != CliHooksFilePath))
        {
            SquadDeploymentFile expected = Assert.Single(
                omitted.Files,
                candidate => candidate.Target == file.Target && candidate.RelativePath == file.RelativePath);
            bool dispatcherAgent = DispatcherAgents.Any(agent =>
                file.RelativePath.EndsWith($"/{agent}.agent.md", StringComparison.Ordinal));
            if (!dispatcherAgent)
            {
                Assert.True(
                    expected.Content.Span.SequenceEqual(file.Content.Span),
                    $"Rendered bytes differ for {file.Target}/{file.RelativePath} when the Arbiter wiring is disabled.");
            }
        }
    }

    [Fact]
    public async Task RenderAsync_neverLowersAHostileAgentNameIntoTheShellCommand()
    {
        // The VS Code frontmatter command is what Copilot hands to a shell. An agent name
        // carrying a space or a metacharacter would be split or executed there, so the
        // render fails naming the agent rather than lowering an unsafe command.
        const string hostile = "evil agent";
        using ArbiterSquadFixture hostileFixture = ArbiterSquadFixture.CreateInMemory(new InMemoryFileSystem());
        hostileFixture.WriteAgent(hostile, "worker", "worker", "[]");

        SquadRendererRegistry registry = hostileFixture.Registry([new CopilotRenderer()]);
        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() =>
            registry.RenderAsync(new SquadRenderRequest(
                SourceDirectory: hostileFixture.Path,
                Targets: [SquadTarget.Copilot],
                Scope: SquadDeploymentScope.Project,
                Arbiter: new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds)).Prepared(hostileFixture)));

        Assert.Contains(hostile, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_lowersTheHookCommandThroughTheSharedHelper()
    {
        // Pins this site to the one validated helper: a second, hand-rolled interpolation
        // here would drift back to the raw form the helper exists to prevent.
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        YamlMappingNode frontmatter = FrontmatterOf(
            AgentFile(result, ArbiterSquadFixture.CsharpDev, SquadDeploymentScope.Project),
            ArbiterSquadFixture.CsharpDev);
        YamlSequenceNode entries = Assert.IsType<YamlSequenceNode>(
            frontmatter.Children[new YamlScalarNode("hooks")] is YamlMappingNode hooks
                ? hooks.Children[new YamlScalarNode("PreToolUse")]
                : throw new InvalidOperationException("no hooks"));
        YamlMappingNode entry = Assert.IsType<YamlMappingNode>(Assert.Single(entries));

        Assert.Equal(
            ArbiterHookWiring.HookCommandLine("copilot-vscode", ArbiterSquadFixture.CsharpDev),
            RequireScalar(entry, "command", ArbiterSquadFixture.CsharpDev));
    }

    [Theory]
    [InlineData(SquadDeploymentScope.Project)]
    [InlineData(SquadDeploymentScope.Global)]
    public async Task RenderAsync_EnabledArbiter_GuardsTheConductorAndGrantsItsWorkersTools(SquadDeploymentScope scope)
    {
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            scope);

        YamlMappingNode frontmatter = FrontmatterOf(AgentFile(result, ArbiterSquadFixture.Conductor, scope), ArbiterSquadFixture.Conductor);
        YamlMappingNode hooks = Assert.IsType<YamlMappingNode>(frontmatter.Children[new YamlScalarNode("hooks")]);
        foreach (string hookEvent in new[] { "preToolUse", "userPromptTransformed" })
        {
            YamlSequenceNode entries = Assert.IsType<YamlSequenceNode>(hooks.Children[new YamlScalarNode(hookEvent)]);
            YamlMappingNode entry = Assert.IsType<YamlMappingNode>(Assert.Single(entries.Children));
            Assert.Equal("kyber-weave-arbiter guard", ((YamlScalarNode)entry.Children[new YamlScalarNode("bash")]).Value);
        }

        string[] tools = [.. ((YamlSequenceNode)frontmatter.Children[new YamlScalarNode("tools")]).Children.Select(tool => ((YamlScalarNode)tool).Value!)];
        Assert.Contains("execute", tools);
        Assert.Contains("edit", tools);
        Assert.Contains("search", tools);
        Assert.Contains("web", tools);
    }

    [Fact]
    public async Task RenderAsync_NoArbiter_LeavesTheConductorUnguardedAndWithoutWorkerTools()
    {
        SquadRenderResult result = await RenderAsync(arbiter: null, SquadDeploymentScope.Global);

        YamlMappingNode frontmatter = FrontmatterOf(AgentFile(result, ArbiterSquadFixture.Conductor, SquadDeploymentScope.Global), ArbiterSquadFixture.Conductor);
        Assert.False(frontmatter.Children.ContainsKey(new YamlScalarNode("hooks")));
        string[] tools = [.. ((YamlSequenceNode)frontmatter.Children[new YamlScalarNode("tools")]).Children.Select(tool => ((YamlScalarNode)tool).Value!)];
        Assert.DoesNotContain("execute", tools);
    }

    private async Task<SquadRenderResult> RenderAsync(SquadArbiterWiring? arbiter, SquadDeploymentScope scope)
    {
        SquadRendererRegistry registry = _fixture.Registry([new CopilotRenderer()]);
        FixedGlobalRoots globalRoots = new(_fixture.Path);
        SquadRenderResult result = await registry.RenderAsync(new SquadRenderRequest(
            SourceDirectory: _fixture.Path,
            Targets: [SquadTarget.Copilot],
            Scope: scope,
            Arbiter: arbiter).Prepared(_fixture, globalRoots), globalRoots);
        Assert.True(result.Success, string.Join("; ", result.Errors));
        return result;
    }

    private sealed class FixedGlobalRoots(string root) : ISquadGlobalRootResolver
    {
        public string ResolveGlobalRoot(SquadTarget target)
        {
            return Path.Combine(root, SquadTargetCatalog.GetToken(target));
        }

        /// <inheritdoc />
        public string? HomeDirectory => null;
    }

    private static SquadDeploymentFile AgentFile(SquadRenderResult result, string agentName, SquadDeploymentScope scope)
    {
        string agentsPrefix = scope == SquadDeploymentScope.Project ? ".github/agents" : "agents";
        return Assert.Single(result.Files, file => file.RelativePath == $"{agentsPrefix}/{agentName}.agent.md");
    }

    private static void AssertHookLists(YamlMappingNode frontmatter, string agentName, bool expectPostToolUse)
    {
        YamlMappingNode hooks = RequireMapping(frontmatter, "hooks", agentName);
        string[] expectedEvents = expectPostToolUse ? ["PreToolUse", "PostToolUse"] : ["PreToolUse"];
        HashSet<string> expectedKeys = new(expectedEvents, StringComparer.Ordinal);
        if (agentName == ArbiterSquadFixture.Conductor)
        {
            expectedKeys.UnionWith(ConductorGuardEvents);
        }

        Assert.Equal(expectedKeys, MappingKeys(hooks));

        foreach (string eventName in expectedEvents)
        {
            YamlSequenceNode entries = Assert.IsType<YamlSequenceNode>(
                hooks.Children[new YamlScalarNode(eventName)]);
            YamlMappingNode entry = Assert.IsType<YamlMappingNode>(Assert.Single(entries));

            // [F2]: a flat command list with no matcher, so every tool call reaches the hook.
            Assert.Equal(
                new HashSet<string> { "type", "command", "timeout" },
                MappingKeys(entry));
            Assert.Equal("command", RequireScalar(entry, "type", agentName));
            Assert.Equal(
                $"kyber-weave-arbiter hook --harness copilot-vscode --caller {agentName}",
                RequireScalar(entry, "command", agentName));
            Assert.Equal($"{HookTimeoutSeconds}", RequireScalar(entry, "timeout", agentName));
        }
    }

    private static YamlMappingNode FrontmatterOf(SquadDeploymentFile file, string agentName)
    {
        string text = Encoding.UTF8.GetString(file.Content.Span);
        const string delimiter = "---\n";
        Assert.True(
            text.StartsWith(delimiter, StringComparison.Ordinal),
            $"'{agentName}' is missing the opening frontmatter delimiter.");
        int end = text.IndexOf("\n---\n", delimiter.Length, StringComparison.Ordinal);
        Assert.True(end > 0, $"'{agentName}' is missing a closing '---' frontmatter delimiter.");

        YamlStream stream = new();
        stream.Load(new StringReader(text[delimiter.Length..(end + 1)]));
        return Assert.IsType<YamlMappingNode>(stream.Documents[0].RootNode);
    }

    private static YamlMappingNode RequireMapping(YamlMappingNode node, string key, string identity)
    {
        Assert.True(
            node.Children.ContainsKey(new YamlScalarNode(key)),
            $"'{identity}' is missing a '{key}' frontmatter entry.");
        return Assert.IsType<YamlMappingNode>(node.Children[new YamlScalarNode(key)]);
    }

    private static string RequireScalar(YamlMappingNode node, string key, string identity)
    {
        Assert.True(
            node.Children.ContainsKey(new YamlScalarNode(key)),
            $"'{identity}' is missing a '{key}' value.");
        YamlScalarNode scalar = Assert.IsType<YamlScalarNode>(node.Children[new YamlScalarNode(key)]);
        Assert.NotNull(scalar.Value);
        return scalar.Value;
    }

    private static HashSet<string> MappingKeys(YamlMappingNode node) =>
        node.Children.Keys
            .Select(key => Assert.IsType<YamlScalarNode>(key).Value)
            .ToHashSet(StringComparer.Ordinal)!;
}
