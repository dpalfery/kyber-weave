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
        { SquadTarget.Factory, """{"PreToolUse":[{"matcher":"*","hooks":[{"command":"echo {C}-is-not-this"}]}]}""" },
        { SquadTarget.Antigravity, """{"note":"{C}"}""" },
        { SquadTarget.Claude, """{"permissions":{"allow":["Bash({C})"]},"hooks":{}}""" },
        // Commented out, in a shared file and in a plugin.
        { SquadTarget.Cursor, "{\"hooks\":{\"preToolUse\":[]}} // {C}" },
        { SquadTarget.Kilo, "// Bun.spawn([\"kyber-weave-arbiter\", \"hook\", \"--harness\", \"kilo\"])" },
        { SquadTarget.OpenCode, "/* Bun.spawn([\"kyber-weave-arbiter\", \"hook\"]) */" },
        { SquadTarget.Pi, "// kyber-arbiter" },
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
