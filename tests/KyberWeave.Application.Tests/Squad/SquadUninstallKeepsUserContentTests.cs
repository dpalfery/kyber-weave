using System.Text.Json.Nodes;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Testing.Squad;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using static KyberWeave.Testing.Squad.ArbiterHookBlockSamples;
using static KyberWeave.Testing.Squad.SquadLockSamples;

namespace KyberWeave.Application.Tests.Squad;

/// <summary>
/// A shared hook file Squad created can gain the user's own settings later. Removing Squad's hooks
/// deletes that file only when nothing but Squad's own content is left in it.
/// </summary>
public sealed class SquadUninstallKeepsUserContentTests
{
    private const string ClaudeCommand = "kyber-weave-arbiter hook --harness claude --scope global";

    private static readonly DateTimeOffset InstalledAt = new(2026, 8, 14, 12, 34, 56, TimeSpan.Zero);

    private readonly InMemorySquadState _state = new();

    private readonly SquadGlobalRoots _roots;

    public SquadUninstallKeepsUserContentTests()
    {
        _state.Files.CreateDirectory(Home);
        _roots = new SquadGlobalRoots(_ => null, Home);
    }

    private string Home => _state.UserPaths.HomeDirectory;

    private string ClaudeSettings => Path.Combine(_roots.ResolveGlobalRoot(SquadTarget.Claude), "settings.json");

    private string CursorHooks => Path.Combine(_roots.ResolveGlobalRoot(SquadTarget.Cursor), "hooks.json");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UninstallKeepsSettingsTheUserAddedToAClaudeFileSquadCreated(bool singleHarness)
    {
        InstallClaudeAndCursor(ClaudeBlock());
        AddUserSettings();

        Uninstall(singleHarness ? SquadTarget.Claude : null);

        AssertOnlyUserSettingsRemain();
        Assert.Equal(singleHarness, _state.Files.FileExists(CursorHooks));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UninstallDeletesAnUntouchedClaudeFileSquadCreated(bool singleHarness)
    {
        InstallClaudeAndCursor(ClaudeBlock());

        Uninstall(singleHarness ? SquadTarget.Claude : null);

        Assert.False(_state.Files.FileExists(ClaudeSettings));
        Assert.Equal(singleHarness, _state.Files.FileExists(CursorHooks));
    }

    [Fact]
    public void UninstallDeletesAnUntouchedFileWhoseSecondContainerSquadCreatedEmpty()
    {
        InstallClaudeAndCursor(ClaudeBlock(withPostToolUse: false));

        Uninstall();

        Assert.False(_state.Files.FileExists(ClaudeSettings));
    }

    [Fact]
    public void UpdateThatRetiresTheClaudeBlockKeepsSettingsTheUserAdded()
    {
        InstallClaudeAndCursor(ClaudeBlock());
        AddUserSettings();

        _state.Transaction(globalRoots: _roots).Execute(_state.Planner.CreateUpdate(
            Home,
            SquadDeploymentScope.Global,
            CursorLock(),
            [],
            ReadReceipt(),
            [],
            replaceManaged: false,
            new FakeTimeProvider(InstalledAt),
            globalRoots: _roots,
            blocks: [CursorHooksBlock()]));

        AssertOnlyUserSettingsRemain();
    }

    [Fact]
    public void UninstallKeepsACursorFileWhoseHooksValueTheUserSetToNull()
    {
        InstallClaudeAndCursor(ClaudeBlock());
        JsonObject hooksFile = JsonNode.Parse(_state.Files.ReadAllText(CursorHooks))!.AsObject();
        hooksFile["preToolUse"] = hooksFile["hooks"]!["preToolUse"]!.DeepClone();
        hooksFile["hooks"] = null;
        _state.Files.WriteAllText(CursorHooks, hooksFile.ToJsonString());

        Uninstall();

        Assert.True(_state.Files.FileExists(CursorHooks), "The user's hooks file was deleted.");
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""{"version":1,"hooks":null}"""),
            JsonNode.Parse(_state.Files.ReadAllText(CursorHooks))));
    }

    [Fact]
    public void UninstallKeepsAHookListTheUserSpelledInAnUnsupportedCasing()
    {
        InstallClaudeAndCursor(ClaudeBlock());
        JsonObject settings = JsonNode.Parse(_state.Files.ReadAllText(ClaudeSettings))!.AsObject();
        settings["hooks"]!["subagentStop"] = new JsonArray();
        _state.Files.WriteAllText(ClaudeSettings, settings.ToJsonString());

        Uninstall();

        Assert.True(_state.Files.FileExists(ClaudeSettings), "The user's settings file was deleted.");
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""{"hooks":{"subagentStop":[]}}"""),
            JsonNode.Parse(_state.Files.ReadAllText(ClaudeSettings))));
    }

    [Fact]
    public void APlanMadeWithPerTargetRootsIsRefusedByATransactionWithoutThem()
    {
        InstallClaudeAndCursor(ClaudeBlock());
        string installed = _state.Files.ReadAllText(ClaudeSettings);
        SquadDeploymentPlan uninstall = _state.Planner.CreateUninstall(
            Home,
            SquadDeploymentScope.Global,
            ReadReceipt(),
            _roots);

        InvalidOperationException refused =
            Assert.Throws<InvalidOperationException>(() => _state.Transaction().Execute(uninstall));

        Assert.Contains("globalRoots", refused.Message, StringComparison.Ordinal);
        Assert.Equal(installed, _state.Files.ReadAllText(ClaudeSettings));
    }

    private void AddUserSettings()
    {
        JsonObject settings = JsonNode.Parse(_state.Files.ReadAllText(ClaudeSettings))!.AsObject();
        settings["model"] = "opus";
        settings["permissions"] = new JsonObject { ["allow"] = new JsonArray("Bash(git status)") };
        _state.Files.WriteAllText(ClaudeSettings, settings.ToJsonString());
    }

    private void AssertOnlyUserSettingsRemain()
    {
        Assert.True(_state.Files.FileExists(ClaudeSettings), "The user's settings file was deleted.");
        JsonNode expected = JsonNode.Parse(
            """{"model":"opus","permissions":{"allow":["Bash(git status)"]}}""")!;
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(_state.Files.ReadAllText(ClaudeSettings))));
    }

    private void InstallClaudeAndCursor(SquadRenderedBlock claude)
    {
        _state.Transaction(globalRoots: _roots).Execute(_state.Planner.CreateInstall(
            Home,
            SquadDeploymentScope.Global,
            CursorLock(),
            [],
            [],
            adopt: false,
            new FakeTimeProvider(InstalledAt),
            globalRoots: _roots,
            blocks: [claude, CursorHooksBlock()]));
        Assert.All(ReadReceipt().Blocks, block => Assert.True(block.CreatedFile));
    }

    private void Uninstall(SquadTarget? onlyTarget = null) =>
        _state.Transaction(globalRoots: _roots).Execute(_state.Planner.CreateUninstall(
            Home,
            SquadDeploymentScope.Global,
            ReadReceipt(),
            _roots,
            onlyTarget: onlyTarget));

    private SquadReceipt ReadReceipt() =>
        Assert.IsType<SquadReceipt>(_state.Store.ReadReceipt(Home, SquadDeploymentScope.Global));

    private static SquadRenderedBlock ClaudeBlock(bool withPostToolUse = true)
    {
        List<SquadRenderedBlockEntry> entries = [new("PreToolUse", MatcherGroup(ClaudeCommand, "Task"))];
        if (withPostToolUse)
        {
            entries.Add(new SquadRenderedBlockEntry("PostToolUse", MatcherGroup(ClaudeCommand, "Task")));
        }

        return new SquadRenderedBlock("claude", "settings.json", SquadHookBlockFormat.Claude, entries);
    }

    private static SquadRenderedBlock CursorHooksBlock() =>
        new(
            "cursor",
            "hooks.json",
            SquadHookBlockFormat.Cursor,
            [
                new SquadRenderedBlockEntry(
                    "preToolUse",
                    CursorEntry("kyber-weave-arbiter hook --harness cursor --scope global", "Task")),
            ]);
}
