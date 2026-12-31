using KyberWeave.Application.Arbiter;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Arbiter;

/// <summary>
/// A user-level hook file counts only when the harness would run it before a dispatch. What Squad renders is read back
/// as a hook by <c>ArbiterOffHookInstallRenderingTests</c>; these are the files that only look like one.
/// </summary>
public sealed class ArbiterUserHookReadingTests
{
    private const string Home = "/kw/home";

    private readonly InMemoryFileSystem _files = new();
    private readonly FakeProcessEnvironment _environment = new(currentDirectory: Home, homeDirectory: Home);
    private readonly FakeSquadGlobalRootResolver _roots = new(Home);

    public static TheoryData<SquadTarget, string> NotHooks => new()
    {
        // Another event, another tool, or a string that only names the program.
        { SquadTarget.Cursor, """{"hooks":{"postToolUse":[{"matcher":"Task","command":"{C}"}]}}""" },
        { SquadTarget.Cursor, """{"hooks":{"preToolUse":[{"matcher":"Shell","command":"{C}"}]}}""" },
        { SquadTarget.Cursor, """{"hooks":{},"note":"{C}"}""" },
        { SquadTarget.Codex, """{"hooks":{"PreToolUse":[{"matcher":"Bash","hooks":[{"command":"{C}"}]}]}}""" },
        { SquadTarget.Devin, """{"PostToolUse":[{"matcher":"^run_subagent$","hooks":[{"command":"{C}"}]}]}""" },
        { SquadTarget.Factory, """{"PreToolUse":[{"matcher":"Task","hooks":[{"command":"echo {C}"}]}]}""" },
        { SquadTarget.Cursor, """{"hooks":{"preToolUse":[{"matcher":"Task","command":"echo {C}"}]}}""" },
        // A longer harness name, and a matcher that is not text.
        { SquadTarget.Factory, """{"PreToolUse":[{"matcher":"Task","hooks":[{"command":"kyber-weave-arbiter hook --harness factory2 --scope global"}]}]}""" },
        { SquadTarget.Claude, """{"hooks":{"PreToolUse":[{"matcher":123,"hooks":[{"command":"{C}"}]}]}}""" },
        { SquadTarget.Cursor, """{"hooks":{"preToolUse":[{"matcher":123,"command":"{C}"}]}}""" },
        { SquadTarget.Antigravity, """{"note":"{C}"}""" },
        { SquadTarget.Claude, """{"permissions":{"allow":["Bash({C})"]},"hooks":{}}""" },
        // Commented out, in a shared file and in a plugin.
        { SquadTarget.Cursor, "{\"hooks\":{\"preToolUse\":[]}} // {C}" },
        { SquadTarget.Kilo, "\"tool.execute.before\": 0;\n// Bun.spawn([\"kyber-weave-arbiter\", \"hook\", \"--harness\", \"kilo\", \"--scope\", \"global\"])" },
        { SquadTarget.OpenCode, "ctx.tool.hook(\"execute.before\", run);\n/* Bun.spawn([\"kyber-weave-arbiter\", \"hook\", \"--harness\", \"opencode\", \"--scope\", \"global\"]) */" },
        // A plugin that spawns for another harness or at project scope, and one that only spells the command.
        { SquadTarget.Kilo, "\"tool.execute.before\": 0;\nBun.spawn([\"kyber-weave-arbiter\", \"hook\", \"--harness\", \"opencode\", \"--scope\", \"global\"]);" },
        { SquadTarget.Kilo, "\"tool.execute.before\": 0;\nBun.spawn([\"kyber-weave-arbiter\", \"hook\", \"--harness\", \"kilo\"]);" },
        { SquadTarget.Kilo, "\"tool.execute.before\": 0;\nconst commandLine = \"kyber-weave-arbiter hook --harness kilo --scope global\";" },
        { SquadTarget.Pi, "// kyber-arbiter" },
        // The spawn written inside a string, and one that no tool call reaches.
        { SquadTarget.Kilo, "\"tool.execute.before\": 0;\nconst example = `Bun.spawn([\"kyber-weave-arbiter\", \"hook\", \"--harness\", \"kilo\", \"--scope\", \"global\"])`;" },
        { SquadTarget.Kilo, "\"session.start\": async () => Bun.spawn([\"kyber-weave-arbiter\", \"hook\", \"--harness\", \"kilo\", \"--scope\", \"global\"])," },
    };

    [Theory]
    [MemberData(nameof(NotHooks))]
    public void AFileThatOnlyLooksLikeAHook_IsNotOne(SquadTarget target, string content)
    {
        string path = ArbiterGlobalHookPaths.Resolve(target, Home, _roots)!;
        _files.CreateDirectory(Path.GetDirectoryName(path)!);
        _files.WriteAllText(path, content.Replace(
            "{C}",
            $"kyber-weave-arbiter hook --harness {SquadTargetCatalog.GetToken(target)} --scope global",
            StringComparison.Ordinal));

        Assert.False(ArbiterPromptHooks.UserHookRunsBeforeDispatch(_files, _environment, target, path));
        // What `squad doctor` asks before it requires the program.
        Assert.False(ArbiterPromptHooks.UserDispatchHookInstalled(_files, _environment, _roots, Home));
    }

    /// <summary>Earlier Squad plugins have no dispatch filter; they run the hook before every tool.</summary>
    [Theory]
    [InlineData(SquadTarget.Kilo)]
    [InlineData(SquadTarget.OpenCode)]
    public void APluginThatRunsBeforeEveryTool_IsStillAHook(SquadTarget target)
    {
        string path = ArbiterGlobalHookPaths.Resolve(target, Home, _roots)!;
        _files.CreateDirectory(Path.GetDirectoryName(path)!);
        _files.WriteAllText(
            path,
            $$"""
            "tool.execute.before": async (input) => {
              Bun.spawn(["kyber-weave-arbiter", "hook", "--harness", "{{SquadTargetCatalog.GetToken(target)}}", "--scope", "global"]);
            },
            """);

        Assert.True(ArbiterPromptHooks.UserHookRunsBeforeDispatch(_files, _environment, target, path));
    }

    [Theory]
    [InlineData("plugin/kyber-arbiter.ts")]
    [InlineData("./plugin/kyber-arbiter.ts")]
    [InlineData("Plugin/Kyber-Arbiter.ts")]
    public void OwnedGlobalHookFiles_ReadsEverySpellingOfTheReceiptPath(string recorded)
    {
        SquadReceipt receipt = new(
            "kyber-squad.receipt/v2",
            SquadDeploymentScope.Global,
            Home,
            DateTimeOffset.UnixEpoch,
            [],
            [new SquadOwnedFile(recorded, new string('0', 64), "kilo", Adopted: false)]);

        Assert.Equal([SquadTarget.Kilo], ArbiterPromptHooks.OwnedGlobalHookFiles(receipt));
    }
}
