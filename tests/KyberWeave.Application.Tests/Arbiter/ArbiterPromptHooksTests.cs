using System.Security;
using System.Text.RegularExpressions;
using KyberWeave.Application.Arbiter;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Testing.Squad;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>Which project deployments carry a hook that runs the Arbiter program.</summary>
public sealed class ArbiterPromptHooksTests
{
    private readonly InMemorySquadState _state = new();

    public static TheoryData<string, string> ProjectShims => new()
    {
        { ".opencode/plugins/kyber-arbiter.ts", ArbiterPluginShim.Render("opencode") },
        { ".pi/extensions/kyber-arbiter.ts", PiRenderer.RenderArbiterExtension(30, SquadDeploymentScope.Project) },
        { ".commandcode/mods/kyber-arbiter.ts", CommandCodeRenderer.RenderArbiterMod(30, SquadDeploymentScope.Project) },
    };

    [Theory]
    [MemberData(nameof(ProjectShims))]
    public void AProjectShimThatSpawnsTheProgramByArgumentsIsFound(string relativePath, string shim)
    {
        string root = Seed([relativePath], [], (relativePath, shim));

        Assert.True(Installed(root));
    }

    [Theory]
    [InlineData("""// spawnSync("kyber-weave-arbiter", ["hook", "--harness", "pi"], {});""")]
    [InlineData("""/* Bun.spawn(["kyber-weave-arbiter", "hook"]) */""")]
    public void ACommentedOutSpawnIsNotAHook(string shim)
    {
        const string path = ".pi/extensions/kyber-arbiter.ts";
        string root = Seed([path], [], (path, shim));

        Assert.False(Installed(root));
    }

    [Fact]
    public void AFileThatTimesOutTheMatchDoesNotHideALaterHook()
    {
        string root = Seed(["slow.md", "hook.md"], [], ("slow.md", "text"), ("hook.md", "kyber-weave-arbiter hook"));
        _state.Files.FailWhen(
            operation => operation.Name == "ReadAllText" && operation.Path!.EndsWith("slow.md", StringComparison.Ordinal),
            new RegexMatchTimeoutException());

        Assert.True(Installed(root));
    }

    [Fact]
    public void AHookInASharedFileOwnedAsABlockIsFound()
    {
        const string path = ".codex/hooks.json";
        string root = Seed(
            [],
            [new SquadOwnedBlock(path, "codex", CreatedFile: true, [new SquadOwnedBlockEntry("hooks", new string('a', 64))])],
            (path, """{"hooks":{"PreToolUse":[{"hooks":[{"command":"kyber-weave-arbiter hook --harness codex"}]}]}}"""));

        Assert.True(Installed(root));
    }

    [Fact]
    public void AnUnreadableFileDoesNotHideALaterHook()
    {
        string root = Seed(
            ["locked.md", "hook.md"],
            [],
            ("locked.md", "text"),
            ("hook.md", "kyber-weave-arbiter hook --harness copilot-vscode"));
        _state.Files.FailWhen(
            operation => operation.Name == "ReadAllText" && operation.Path!.EndsWith("locked.md", StringComparison.Ordinal),
            new UnauthorizedAccessException());

        Assert.True(Installed(root));
    }

    [Fact]
    public void AReceiptThatALockedDownRootRefusesReadsAsNoHook()
    {
        string root = Seed(["hook.md"], [], ("hook.md", "kyber-weave-arbiter hook"));
        _state.Files.FailWhen(
            operation => operation.Path?.EndsWith(".json", StringComparison.Ordinal) == true,
            new SecurityException());

        Assert.False(Installed(root));
    }

    // The second column is whether the report counts a gate, the third whether a refresh keeps the guard. The report
    // counts only what Squad renders, so it never claims a gate that does not run. A refresh keeps any spelling of the
    // line, so it never removes a guard someone edited by hand.
    [Theory]
    [InlineData("""{"bash":"kyber-weave-arbiter worker-guard --harness copilot-cli"}""", true, true)]
    [InlineData("""{"matcher":".*","bash":" kyber-weave-arbiter worker-guard --harness copilot-cli "}""", true, true)]
    [InlineData("""{"matcher":"no-such-tool","bash":"kyber-weave-arbiter worker-guard --harness copilot-cli"}""", false, true)]
    [InlineData("""{"bash":"kyber-weave-arbiter   worker-guard  --harness copilot-cli"}""", false, true)]
    [InlineData("""{"bash":"exec kyber-weave-arbiter worker-guard --harness copilot-cli"}""", false, true)]
    [InlineData("""{"bash":"echo 'kyber-weave-arbiter worker-guard --harness copilot-cli'"}""", false, true)]
    [InlineData("""{"bash":"false && kyber-weave-arbiter worker-guard --harness copilot-cli"}""", false, true)]
    [InlineData("""{"powershell":"kyber-weave-arbiter worker-guard --harness copilot-cli"}""", false, true)]
    [InlineData("""{"bash":"\"kyber-weave-arbiter\" worker-guard --harness copilot-cli"}""", false, true)]
    [InlineData("""{"powershell":"kyber-weave-arbiter.exe worker-guard --harness=copilot-cli"}""", false, true)]
    [InlineData("""{"bash":"kyber-weave-arbiter hook --harness copilot-cli --scope global"}""", false, false)]
    public void AGateIsClaimedStrictlyAndAGuardIsKeptLeniently(string entry, bool runs, bool kept)
    {
        string content = $$$"""{"hooks":{"preToolUse":[{{{entry}}}]}}""";

        Assert.Equal(runs, ArbiterPromptHooks.CopilotHookRunsWorkerGuard(content, _state.Environment));
        Assert.Equal(kept, ArbiterPromptHooks.CopilotHookCarriesWorkerGuard(content));
    }

    private bool Installed(string root) =>
        ArbiterPromptHooks.ProjectDispatchHookInstalled(_state.Store, _state.Files, root);

    private string Seed(
        string[] owned,
        SquadOwnedBlock[] blocks,
        params (string RelativePath, string Content)[] files)
    {
        string root = Path.Combine(_state.Files.Root, "work", "project");
        foreach ((string relativePath, string content) in files)
        {
            string path = Path.Combine(root, relativePath);
            _state.Files.CreateDirectory(Path.GetDirectoryName(path)!);
            _state.Files.WriteAllText(path, content);
        }

        SquadReceipt receipt = new(
            Schema: blocks.Length == 0 ? "kyber-squad.receipt/v1" : SquadStateSchemas.ReceiptSchemaV3,
            Scope: SquadDeploymentScope.Project,
            TargetRoot: ".",
            InstalledAtUtc: DateTimeOffset.UnixEpoch,
            Degradations: [],
            Files: [.. owned.Select(path => new SquadOwnedFile(path, new string('a', 64), "copilot", Adopted: false))])
        {
            Blocks = blocks,
        };
        string receiptPath = _state.Store.ResolveReceiptPath(root, SquadDeploymentScope.Project);
        _state.Files.CreateDirectory(Path.GetDirectoryName(receiptPath)!);
        _state.Files.WriteAllText(receiptPath, _state.Store.SerializeReceipt(receipt));
        return root;
    }
}
