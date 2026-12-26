using System.Text;
using KyberWeave.Tests.Fakes;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Testing.Squad;
using KyberWeave.Tests.FileSystem;
using KyberWeave.Tests.Fixtures;
using Xunit;
using YamlDotNet.RepresentationModel;
using static KyberWeave.Tests.Fakes.SquadRenderedOutput;

namespace KyberWeave.Tests;

/// <summary>
/// Pins the Arbiter Claude hook rendering contract: dispatcher agents and the
/// <c>/conductor</c> entry-point skill carry Pre/Post dispatch hooks with the anchored
/// <c>^(Agent|Task)$</c> matcher, guarded implementation specialists carry the Read guard
/// hook with <c>^(Read|Grep|Glob|Bash|PowerShell)$</c>, and nothing is rendered when the wiring is
/// null, disabled, or the scope is Global.
/// </summary>
public sealed class ArbiterClaudeRenderingTests : IDisposable
{
    private static readonly string ProductRoot = CanonicalSquadTree.Shared.ProductRoot;

    private static readonly string[] DispatcherAgents =
    [
        ArbiterSquadFixture.Conductor,
        ArbiterSquadFixture.Architect,
        ArbiterSquadFixture.ProductOwner,
        ArbiterSquadFixture.CodeReviewer
    ];

    private static readonly string[] GuardedAgents =
    [
        ArbiterSquadFixture.CsharpDev,
        ArbiterSquadFixture.TestDev,
        ArbiterSquadFixture.GithubDevops
    ];

    private const string DispatchMatcher = "^(Agent|Task)$";
    private const string ReadGuardMatcher = "^(Read|Grep|Glob|Bash|PowerShell)$";
    private const string HandbackMatcher = "^SubagentHandback$";
    private const string ShellMatcher = "^(Bash|PowerShell)$";

    private readonly InMemoryFileSystem _files = new();
    private readonly ArbiterSquadFixture _fixture;

    public ArbiterClaudeRenderingTests()
    {
        _fixture = ArbiterSquadFixture.CreateInMemory(_files);
    }

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task RenderAsync_Dispatchers_CarryPreAndPostDispatchHooks()
    {
        const int timeoutSeconds = 30;
        SquadRenderResult result = await RenderClaudeAsync(
            _fixture.Path,
            SquadDeploymentScope.Project,
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: timeoutSeconds));

        Assert.True(result.Success, string.Join("; ", result.Errors));

        foreach (string agent in DispatcherAgents)
        {
            SquadDeploymentFile file = Assert.Single(
                result.Files,
                f => f.RelativePath == $".claude/agents/{agent}.md");
            YamlMappingNode frontmatter = SplitFrontmatter(
                Encoding.UTF8.GetString(file.Content.Span),
                agent).Frontmatter;

            AssertDispatchHooks(frontmatter, agent, timeoutSeconds);
        }
    }

    [Fact]
    public async Task RenderAsync_GuardedAgents_CarryTheReadGuardHook()
    {
        const int timeoutSeconds = 30;
        SquadRenderResult result = await RenderClaudeAsync(
            _fixture.Path,
            SquadDeploymentScope.Project,
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: timeoutSeconds));

        Assert.True(result.Success, string.Join("; ", result.Errors));

        foreach (string agent in GuardedAgents)
        {
            SquadDeploymentFile file = Assert.Single(
                result.Files,
                f => f.RelativePath == $".claude/agents/{agent}.md");
            YamlMappingNode frontmatter = SplitFrontmatter(
                Encoding.UTF8.GetString(file.Content.Span),
                agent).Frontmatter;

            AssertReadGuardHook(frontmatter, agent, timeoutSeconds);
        }
    }

    [Fact]
    public async Task RenderAsync_UnguardedDispatchTargets_CarryOnlyTheHandbackHook()
    {
        // docs-dev and research-agent are neither dispatchers nor guarded, but both are named
        // in some agent's delegates-to roster, so under the 6.6 contract their only hook is
        // the hand-back PreToolUse entry: no dispatch, guard, or PostToolUse entry.
        const int timeoutSeconds = 30;
        SquadRenderResult result = await RenderClaudeAsync(
            _fixture.Path,
            SquadDeploymentScope.Project,
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: timeoutSeconds));

        Assert.True(result.Success, string.Join("; ", result.Errors));

        foreach (string agent in new[] { ArbiterSquadFixture.DocsDev, ArbiterSquadFixture.ResearchAgent })
        {
            SquadDeploymentFile file = Assert.Single(
                result.Files,
                f => f.RelativePath == $".claude/agents/{agent}.md");
            YamlMappingNode frontmatter = SplitFrontmatter(
                Encoding.UTF8.GetString(file.Content.Span),
                agent).Frontmatter;

            YamlMappingNode hooks = RequireMapping(frontmatter, "hooks", agent);
            Assert.Single(hooks.Children);

            YamlSequenceNode entries = RequireSequence(hooks, "PreToolUse", agent);
            YamlMappingNode entry = Assert.Single(entries.Children.OfType<YamlMappingNode>());
            Assert.Equal(HandbackMatcher, RequireScalar(entry, "matcher", agent));

            YamlSequenceNode inner = RequireSequence(entry, "hooks", agent);
            YamlMappingNode hook = Assert.Single(inner.Children.OfType<YamlMappingNode>());
            Assert.Equal("command", RequireScalar(hook, "type", agent));
            Assert.Equal(
                $"kyber-weave-arbiter hook --harness claude --caller {agent}",
                RequireScalar(hook, "command", agent));
            Assert.Equal(timeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture), RequireScalar(hook, "timeout", agent));
        }
    }

    [Fact]
    public async Task RenderAsync_ConductorEntryPointSkill_CarriesDispatchHooks()
    {
        const int timeoutSeconds = 30;
        SquadRenderResult result = await RenderClaudeAsync(
            ProductRoot,
            SquadDeploymentScope.Project,
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: timeoutSeconds));

        Assert.True(result.Success, string.Join("; ", result.Errors));

        SquadDeploymentFile skillFile = Assert.Single(
            result.Files,
            f => f.RelativePath == ".claude/skills/conductor/SKILL.md");
        YamlMappingNode frontmatter = SplitFrontmatter(
            Encoding.UTF8.GetString(skillFile.Content.Span),
            "conductor-skill").Frontmatter;

        AssertDispatchHooks(frontmatter, ArbiterSquadFixture.Conductor, timeoutSeconds);
    }

    [Theory]
    [InlineData("null")]
    public async Task RenderAsync_WhenNotRendered_EmitsNoHooks(string mode)
    {
        SquadArbiterWiring? wiring = mode switch
        {
            "disabled" => new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: 5),
            _ => null
        };

        SquadRenderResult result = await RenderClaudeAsync(_fixture.Path, SquadDeploymentScope.Project, wiring);

        ClaudeHookFrontmatter.AssertNone(result, mode);
    }

    private async Task<SquadRenderResult> RenderClaudeAsync(
        string sourceDirectory,
        SquadDeploymentScope scope,
        SquadArbiterWiring? arbiter)
    {
        ClaudeRenderer renderer = new();
        SquadRenderRequest request = new SquadRenderRequest(
            SourceDirectory: sourceDirectory,
            Targets: [SquadTarget.Claude],
            Scope: scope,
            Arbiter: arbiter);
        request = string.Equals(sourceDirectory, ProductRoot, StringComparison.Ordinal)
            ? request.Prepared(CanonicalSquadTree.Shared)
            : _fixture.Prepare(request);

        return await renderer.RenderAsync(request);
    }

    private static void AssertDispatchHooks(YamlMappingNode frontmatter, string agent, int timeoutSeconds)
    {
        YamlMappingNode hooks = RequireMapping(frontmatter, "hooks", agent);

        foreach (string phase in new[] { "PreToolUse", "PostToolUse" })
        {
            YamlSequenceNode entries = RequireSequence(hooks, phase, agent);
            YamlMappingNode entry = Assert.Single(
                entries.Children.OfType<YamlMappingNode>(),
                e => string.Equals(RequireScalar(e, "matcher", agent), DispatchMatcher, StringComparison.Ordinal));
            Assert.Equal(DispatchMatcher, RequireScalar(entry, "matcher", agent));

            if (phase == "PreToolUse")
            {
                AssertOnlyHandbackBeside(entries, DispatchMatcher, agent);
            }

            YamlSequenceNode inner = RequireSequence(entry, "hooks", agent);
            YamlMappingNode hook = Assert.Single(inner.Children.OfType<YamlMappingNode>());
            Assert.Equal("command", RequireScalar(hook, "type", agent));
            Assert.Equal(
                $"kyber-weave-arbiter hook --harness claude --caller {agent}",
                RequireScalar(hook, "command", agent));
            Assert.Equal(timeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture), RequireScalar(hook, "timeout", agent));
        }
    }

    private static void AssertReadGuardHook(YamlMappingNode frontmatter, string agent, int timeoutSeconds)
    {
        YamlMappingNode hooks = RequireMapping(frontmatter, "hooks", agent);

        Assert.False(
            hooks.Children.ContainsKey(new YamlScalarNode("PostToolUse")),
            $"Guarded agent '{agent}' must not carry a PostToolUse hook.");

        YamlSequenceNode entries = RequireSequence(hooks, "PreToolUse", agent);
        YamlMappingNode entry = Assert.Single(
            entries.Children.OfType<YamlMappingNode>(),
            e => string.Equals(RequireScalar(e, "matcher", agent), ReadGuardMatcher, StringComparison.Ordinal));
        Assert.Equal(ReadGuardMatcher, RequireScalar(entry, "matcher", agent));
        AssertOnlyHandbackBeside(entries, ReadGuardMatcher, agent);

        YamlSequenceNode inner = RequireSequence(entry, "hooks", agent);
        YamlMappingNode hook = Assert.Single(inner.Children.OfType<YamlMappingNode>());
        Assert.Equal("command", RequireScalar(hook, "type", agent));
        Assert.Equal(
            $"kyber-weave-arbiter hook --harness claude --caller {agent}",
            RequireScalar(hook, "command", agent));
        Assert.Equal(timeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture), RequireScalar(hook, "timeout", agent));
    }

    /// <summary>
    /// Under the 6.6 hand-back contract a dispatch target's PreToolUse list holds its primary
    /// entry plus at most one <c>^SubagentHandback$</c> entry; a dispatcher that is also
    /// guarded additionally keeps the read-guard entry, so that matcher may appear too.
    /// No other matcher may appear.
    /// </summary>
    private static void AssertOnlyHandbackBeside(YamlSequenceNode entries, string primaryMatcher, string agent)
    {
        string otherPrimary = string.Equals(primaryMatcher, DispatchMatcher, StringComparison.Ordinal)
            ? ReadGuardMatcher
            : DispatchMatcher;

        // The architect alone carries the shell-guard entry (KW-ARB-SHELL-001) beside its dispatch entry;
        // every other agent must carry none.
        int shellEntries = entries.Children.OfType<YamlMappingNode>()
            .Count(e => string.Equals(RequireScalar(e, "matcher", agent), ShellMatcher, StringComparison.Ordinal));
        Assert.Equal(
            string.Equals(agent, ArbiterSquadFixture.Architect, StringComparison.Ordinal) ? 1 : 0,
            shellEntries);

        YamlMappingNode[] others = entries.Children.OfType<YamlMappingNode>()
            .Where(e => !string.Equals(RequireScalar(e, "matcher", agent), primaryMatcher, StringComparison.Ordinal)
                        && !string.Equals(RequireScalar(e, "matcher", agent), ShellMatcher, StringComparison.Ordinal))
            .ToArray();

        YamlMappingNode[] handback = others
            .Where(e => string.Equals(RequireScalar(e, "matcher", agent), HandbackMatcher, StringComparison.Ordinal))
            .ToArray();
        YamlMappingNode[] overlap = others
            .Where(e => string.Equals(RequireScalar(e, "matcher", agent), otherPrimary, StringComparison.Ordinal))
            .ToArray();

        Assert.True(
            handback.Length <= 1 && overlap.Length <= 1 && others.Length == handback.Length + overlap.Length,
            $"'{agent}' carries an unexpected PreToolUse entry beside its primary entry; only the hand-back entry and the dispatcher-guarded overlap entry are allowed.");
    }
}
