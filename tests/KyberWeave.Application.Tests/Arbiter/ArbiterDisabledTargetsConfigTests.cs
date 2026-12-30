using KyberWeave.Application.Arbiter;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using KyberWeave.Tests.Fixtures;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// The <c>arbiter.disabled-targets</c> list: how it is edited in place, and that a listed target renders as it does with
/// the Arbiter off, so a later <c>squad update</c> writes back nothing the uninstall removed.
/// </summary>
public sealed class ArbiterDisabledTargetsConfigTests
{
    [Theory]
    [InlineData("arbiter:\n  enabled: true # on\n", "arbiter:\n  disabled-targets: ['kilo']\n  enabled: true # on\n")]
    [InlineData("arbiter:\n  disabled-targets: [pi]\n", "arbiter:\n  disabled-targets: ['pi', 'kilo']\n")]
    [InlineData("arbiter:\n  disabled-targets:\n    - pi\n  enabled: true\n", "arbiter:\n  disabled-targets: ['pi', 'kilo']\n  enabled: true\n")]
    [InlineData("docs: {}\n", "docs: {}\n\narbiter:\n  disabled-targets: ['kilo']\n")]
    public void With_AddsATarget_KeepingTheRestOfTheFile(string before, string expected)
    {
        Assert.Equal(expected, ArbiterDisabledTargets.With(before, "kilo", disabled: true));
    }

    [Theory]
    [InlineData("arbiter:\n  disabled-targets: [pi, kilo]\n  enabled: true\n", "arbiter:\n  disabled-targets: ['pi']\n  enabled: true\n")]
    [InlineData("arbiter:\n  disabled-targets:\n    - kilo\n  enabled: true\n", "arbiter:\n  enabled: true\n")]
    [InlineData("arbiter:\n  enabled: true\n", "arbiter:\n  enabled: true\n")]
    public void With_RemovesATarget_KeepingTheRestOfTheFile(string before, string expected)
    {
        Assert.Equal(expected, ArbiterDisabledTargets.With(before, "kilo", disabled: false));
    }

    public static TheoryData<string, SquadDeploymentScope> Harnesses
    {
        get
        {
            TheoryData<string, SquadDeploymentScope> data = [];
            foreach (string target in new[]
                     {
                         "antigravity", "claude", "codex", "commandcode", "copilot", "cursor", "devin", "factory", "kilo",
                         "opencode", "pi",
                     })
            {
                data.Add(target, SquadDeploymentScope.Project);
                data.Add(target, SquadDeploymentScope.Global);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Harnesses))]
    public async Task Render_ADisabledTarget_MatchesTheArbiterTurnedOff(string target, SquadDeploymentScope scope)
    {
        using ArbiterSquadFixture fixture = ArbiterSquadFixture.CreateInMemory(new InMemoryFileSystem());

        string off = await RenderAsync(fixture, target, scope, new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: 30));
        string disabled = await RenderAsync(
            fixture,
            target,
            scope,
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: 30) { DisabledTargets = [target] });

        Assert.Equal(off, disabled);
    }

    private static async Task<string> RenderAsync(
        ArbiterSquadFixture fixture, string token, SquadDeploymentScope scope, SquadArbiterWiring arbiter)
    {
        Assert.True(SquadTargetCatalog.TryResolve(token, out SquadTarget target));
        ISquadRenderer[] renderers =
        [
            new AntigravityRenderer(), new ClaudeRenderer(), new CodexRenderer(), new CommandCodeRenderer(),
            new CopilotRenderer(), new CursorRenderer(), new DevinRenderer(), new FactoryRenderer(), new KiloRenderer(),
            new OpenCodeRenderer(), new PiRenderer(),
        ];
        SquadRendererRegistry registry = fixture.Registry(
            [renderers.Single(renderer => renderer.SupportedTargets.Contains(target))]);
        SquadRenderResult result = await registry.RenderAsync(new SquadRenderRequest(
            SourceDirectory: fixture.Path,
            Targets: [target],
            Scope: scope,
            Arbiter: arbiter,
            GlobalRoots: new FakeSquadGlobalRootResolver("/kw/home")).Prepared(fixture));
        Assert.True(result.Success, string.Join("; ", result.Errors));

        IEnumerable<string> files = result.Files.Select(file =>
            $"{file.RelativePath}\n{System.Text.Encoding.UTF8.GetString(file.Content.Span)}");
        IEnumerable<string> blocks = (result.Blocks ?? []).SelectMany(block => block.Entries.Select(entry =>
            $"{block.RelativePath} {entry.Container} {entry.Entry.ToJsonString()}"));
        return string.Join('\n', files.Concat(blocks).Order(StringComparer.Ordinal));
    }
}
