using System.Text;
using System.Text.Json.Nodes;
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
    [InlineData("arbiter:\n  disabled-targets: ['', pi]\n", "arbiter:\n  disabled-targets: ['pi', 'kilo']\n")]
    [InlineData("arbiter:\n  disabled-targets: ['a #b']\n", "arbiter:\n  disabled-targets: ['a #b', 'kilo']\n")]
    [InlineData("arbiter:\n  disabled-targets: [ # why\n    pi, # ]\n    ]\n  enabled: true\n", "arbiter:\n  disabled-targets: ['pi', 'kilo'] # why\n  enabled: true\n")]
    [InlineData("arbiter:\n  disabled-targets: [\n    pi\n    ] # [\n  enabled: true\n", "arbiter:\n  disabled-targets: ['pi', 'kilo'] # [\n  enabled: true\n")]
    [InlineData("arbiter:\n  disabled-targets: # why\n    # first\n    - pi\n  enabled: true\n", "arbiter:\n  disabled-targets: ['pi', 'kilo'] # why\n    # first\n  enabled: true\n")]
    [InlineData("arbiter:\r\n  disabled-targets:\r\n    - pi\r\n  enabled: true\r\n", "arbiter:\r\n  disabled-targets: ['pi', 'kilo']\r\n  enabled: true\r\n")]
    [InlineData("\"arbiter\":\n  enabled: true\n", "\"arbiter\":\n  disabled-targets: ['kilo']\n  enabled: true\n")]
    public void With_AddsATarget_KeepingTheRestOfTheFile(string before, string expected)
    {
        Assert.Equal(expected, ArbiterDisabledTargets.With(before, "kilo", disabled: true));
    }

    [Theory]
    [InlineData("arbiter:\n  disabled-targets: [pi, kilo]\n  enabled: true\n", "arbiter:\n  disabled-targets: ['pi']\n  enabled: true\n")]
    [InlineData("arbiter:\n  disabled-targets:\n    - kilo\n  enabled: true\n", "arbiter:\n  enabled: true\n")]
    [InlineData("arbiter:\n  enabled: true\n", "arbiter:\n  enabled: true\n")]
    [InlineData("arbiter:\n  disabled-targets: [kilo] # why\n  enabled: true\n", "arbiter:\n  # why\n  enabled: true\n")]
    [InlineData("arbiter:\n  disabled-targets: # why\n    - kilo\n  enabled: true\n", "arbiter:\n  # why\n  enabled: true\n")]
    [InlineData("arbiter:\n  disabled-targets: [ # why\n    kilo\n    ] # end\n", "arbiter:\n  # why\n  # end\n")]
    [InlineData("arbiter:\n  disabled-targets: [ # why\n    pi, kilo\n    ] # end\n", "arbiter:\n  disabled-targets: ['pi'] # why\n  # end\n")]
    [InlineData("arbiter:\n  disabled-targets: [ # why\n    # mid\n    pi, kilo\n    ] # end\n", "arbiter:\n  disabled-targets: ['pi'] # why\n    # mid\n  # end\n")]
    public void With_RemovesATarget_KeepingTheRestOfTheFile(string before, string expected)
    {
        Assert.Equal(expected, ArbiterDisabledTargets.With(before, "kilo", disabled: false));
    }

    /// <summary>A list that cannot be edited as text is reported, never half rewritten or silently left.</summary>
    [Theory]
    [InlineData("arbiter:\n  disabled-targets: [pi\n", true)]
    [InlineData("arbiter: {disabled-targets: [pi]}\n", true)]
    [InlineData("arbiter: {disabled-targets: [kilo]}\n", false)]
    public void With_AListItCannotEdit_Throws(string yaml, bool disabled)
    {
        Assert.Throws<InvalidDataException>(() => ArbiterDisabledTargets.With(yaml, "kilo", disabled));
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

    /// <summary>
    /// Uninstall keeps exactly the hooks Squad writes with the Arbiter off, and what it leaves of each is what that
    /// render writes: the only difference the Arbiter makes to a kept file is the Copilot worker guard it strips.
    /// </summary>
    [Theory]
    [MemberData(nameof(Harnesses))]
    public async Task Uninstall_KeepsExactlyTheHooksTheArbiterOffRenderWrites(string token, SquadDeploymentScope scope)
    {
        using ArbiterSquadFixture fixture = ArbiterSquadFixture.CreateInMemory(new InMemoryFileSystem());
        Assert.True(SquadTargetCatalog.TryResolve(token, out SquadTarget target));

        SquadRenderResult on = await ResultAsync(fixture, token, scope, new SquadArbiterWiring(true, 30));
        SquadRenderResult off = await ResultAsync(fixture, token, scope, new SquadArbiterWiring(false, 30));

        foreach (SquadDeploymentFile file in on.Files.Where(file =>
                     Path.GetFileName(file.RelativePath).StartsWith("kyber-arbiter.", StringComparison.Ordinal)))
        {
            Assert.Equal(
                off.Files.Any(other => other.RelativePath == file.RelativePath),
                ArbiterUninstaller.KeepsFile(target, scope, file.RelativePath));
        }

        foreach (SquadDeploymentFile kept in off.Files.Where(file => ArbiterUninstaller.KeepsFile(target, scope, file.RelativePath)))
        {
            string armed = Encoding.UTF8.GetString(on.Files.Single(file => file.RelativePath == kept.RelativePath).Content.Span);
            string left = target == SquadTarget.Copilot && scope == SquadDeploymentScope.Global
                ? ArbiterPromptHooks.WithoutCopilotWorkerGuard(armed)
                : armed;
            string written = Encoding.UTF8.GetString(kept.Content.Span);
            if (kept.RelativePath.EndsWith(".json", StringComparison.Ordinal))
            {
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse(written), JsonNode.Parse(left)), left);
            }
            else
            {
                Assert.Equal(written, left);
            }
        }

        if (ArbiterUninstaller.KeepsBlock(target, scope))
        {
            foreach (SquadRenderedBlock block in on.Blocks ?? [])
            {
                SquadRenderedBlock written = Assert.Single(off.Blocks ?? [], other => other.RelativePath == block.RelativePath);
                string left = SquadHookJsonBlock.RemoveArbiterOnlyContent(block.Format, Document(block));
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Document(written)), JsonNode.Parse(left)), left);
            }
        }

        foreach (string path in (on.Blocks ?? []).Select(block => block.RelativePath))
        {
            Assert.Equal(
                (off.Blocks ?? []).Any(other => other.RelativePath == path),
                ArbiterUninstaller.KeepsBlock(target, scope));
        }
    }

    /// <summary>
    /// A kept block keeps the ownership record of every entry it still holds. The armed Claude block holds the same
    /// entry before and after a dispatch, so cutting one must not drop the other's record.
    /// </summary>
    [Theory]
    [InlineData("claude", SquadDeploymentScope.Global)]
    [InlineData("factory", SquadDeploymentScope.Project)]
    [InlineData("factory", SquadDeploymentScope.Global)]
    public async Task CuttingTheGuards_KeepsTheRecordOfEveryEntryLeft(string token, SquadDeploymentScope scope)
    {
        using ArbiterSquadFixture fixture = ArbiterSquadFixture.CreateInMemory(new InMemoryFileSystem());
        SquadRenderedBlock block = Assert.Single(
            (await ResultAsync(fixture, token, scope, new SquadArbiterWiring(true, 30))).Blocks ?? []);
        (string armed, IReadOnlyList<SquadHookOwnedEntry> owned) = SquadHookJsonBlock.SpliceContent(
            block.Format,
            existing: null,
            Entries(block, "PreToolUse"),
            Entries(block, "PostToolUse"),
            Entries(block, "SubagentStop"),
            Entries(block, "SessionStart"),
            Entries(block, "SessionEnd"));
        List<(string Container, string Sha256)> removed = [];

        string left = SquadHookJsonBlock.RemoveArbiterOnlyContent(block.Format, armed, removed);
        SquadOwnedBlock kept = ArbiterUninstaller.WithoutRecords(
            new SquadOwnedBlock(
                block.RelativePath,
                token,
                CreatedFile: true,
                [.. owned.Select(entry => new SquadOwnedBlockEntry(entry.Location, entry.Digest))]),
            removed);

        Assert.Equal(2, kept.Entries.Count);
        Assert.Empty(SquadHookJsonBlock.FindDrift(
            block.Format, left, kept.Entries.ToDictionary(entry => entry.Container, entry => entry.Sha256)));
    }

    private static List<JsonNode> Entries(SquadRenderedBlock block, string container) =>
        [.. block.Entries.Where(entry => entry.Container == container).Select(entry => entry.Entry.DeepClone())];

    private static async Task<string> RenderAsync(
        ArbiterSquadFixture fixture, string token, SquadDeploymentScope scope, SquadArbiterWiring arbiter)
    {
        SquadRenderResult result = await ResultAsync(fixture, token, scope, arbiter);
        IEnumerable<string> files = result.Files.Select(file =>
            $"{file.RelativePath}\n{Encoding.UTF8.GetString(file.Content.Span)}");
        return string.Join('\n', files.Concat(Blocks(result)).Order(StringComparer.Ordinal));
    }

    private static string Document(SquadRenderedBlock block)
    {
        JsonObject containers = [];
        foreach (IGrouping<string, SquadRenderedBlockEntry> group in block.Entries.GroupBy(entry => entry.Container))
        {
            containers[group.Key] = new JsonArray([.. group.Select(entry => entry.Entry.DeepClone())]);
        }

        return containers.ToJsonString();
    }

    private static IEnumerable<string> Blocks(SquadRenderResult result) =>
        (result.Blocks ?? []).SelectMany(block => block.Entries.Select(entry =>
            $"{block.RelativePath} {entry.Container} {entry.Entry.ToJsonString()}"));

    private static async Task<SquadRenderResult> ResultAsync(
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
        FakeSquadGlobalRootResolver globalRoots = new("/kw/home");
        SquadRenderResult result = await registry.RenderAsync(new SquadRenderRequest(
            SourceDirectory: fixture.Path,
            Targets: [target],
            Scope: scope,
            Arbiter: arbiter).Prepared(fixture, globalRoots), globalRoots);
        Assert.True(result.Success, string.Join("; ", result.Errors));
        return result;
    }
}
