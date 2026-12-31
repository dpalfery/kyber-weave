using KyberWeave.Application.Arbiter;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Arbiter;

/// <summary>
/// A user-level hook file counts only when the harness would run it before a dispatch. What Squad renders is read back
/// as a hook by <c>ArbiterOffHookInstallRenderingTests</c>. A plugin is not read: the global receipt decides.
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
        // Commented out.
        { SquadTarget.Cursor, "{\"hooks\":{\"preToolUse\":[]}} // {C}" },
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

        Assert.False(ArbiterPromptHooks.UserHookRunsBeforeDispatch(_files, _environment, null, target, path));
        // What `squad doctor` asks before it requires the program.
        Assert.False(Installed(NoReceipt()));
    }

    public static TheoryData<SquadTarget> PluginTargets =>
    [
        SquadTarget.Kilo,
        SquadTarget.OpenCode,
        SquadTarget.Pi,
        SquadTarget.CommandCode,
    ];

    [Theory]
    [MemberData(nameof(PluginTargets))]
    public void APlugin_CountsWhenTheInstallRecordListsIt(SquadTarget target)
    {
        string path = WritePlugin(target, "// Its text is not read.");

        Assert.True(Installed(Recording(target, path)));
    }

    [Theory]
    [MemberData(nameof(PluginTargets))]
    public void APluginTheInstallRecordDoesNotList_IsNotOne(SquadTarget target)
    {
        string token = SquadTargetCatalog.GetToken(target);
        string path = WritePlugin(
            target, $$"""Bun.spawn(["kyber-weave-arbiter", "hook", "--harness", "{{token}}", "--scope", "global"]);""");

        Assert.False(ArbiterPromptHooks.UserHookRunsBeforeDispatch(_files, _environment, null, target, path));
        Assert.False(Installed(NoReceipt()));
    }

    [Theory]
    [MemberData(nameof(PluginTargets))]
    public void ARecordedPluginThatIsGone_IsNotOne(SquadTarget target)
    {
        string path = ArbiterGlobalHookPaths.Resolve(target, Home, _roots)!;

        Assert.False(Installed(Recording(target, path)));
    }

    /// <summary>A receipt that cannot be read lists no plugin, and does not hide a hook in a shared file.</summary>
    [Theory]
    [InlineData(typeof(InvalidDataException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    // What an empty receipt file raises.
    [InlineData(typeof(ArgumentException))]
    public void AnUnreadableReceipt_StillLeavesSharedHookFilesRead(Type failure)
    {
        WritePlugin(SquadTarget.Kilo, "// kyber-arbiter");
        FakeSquadStateStore store = NoReceipt();
        store.ReadReceiptFailure = (Exception)Activator.CreateInstance(failure)!;

        Assert.False(Installed(store));

        string cursor = ArbiterGlobalHookPaths.Resolve(SquadTarget.Cursor, Home, _roots)!;
        _files.CreateDirectory(Path.GetDirectoryName(cursor)!);
        _files.WriteAllText(
            cursor,
            """{"hooks":{"preToolUse":[{"matcher":"Task","command":"kyber-weave-arbiter hook --harness cursor --scope global"}]}}""");

        Assert.True(Installed(store));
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

    private static FakeSquadStateStore NoReceipt() => new(new FakeSquadUserPaths(Home));

    private string WritePlugin(SquadTarget target, string content)
    {
        string path = ArbiterGlobalHookPaths.Resolve(target, Home, _roots)!;
        _files.CreateDirectory(Path.GetDirectoryName(path)!);
        _files.WriteAllText(path, content);
        return path;
    }

    private FakeSquadStateStore Recording(SquadTarget target, string path)
    {
        string relative = Path.GetRelativePath(_roots.ResolveGlobalRoot(target), path).Replace('\\', '/');
        FakeSquadStateStore store = NoReceipt();
        store.Add(new SquadReceipt(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Global,
            Home,
            DateTimeOffset.UnixEpoch,
            [],
            [new SquadOwnedFile(relative, new string('0', 64), SquadTargetCatalog.GetToken(target), Adopted: false)]));
        return store;
    }

    // What `squad doctor` asks before it requires the program.
    private bool Installed(FakeSquadStateStore store) =>
        ArbiterPromptHooks.UserDispatchHookInstalled(store, _files, _environment, _roots, Home);
}
