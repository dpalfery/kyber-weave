using System.Text;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// Which project-scope hook a project actually declares for one harness. The user-level hook asks this
/// before deferring a dispatch: a project with no hook of its own must not be deferred to, or the worker
/// starts with only the header lines. Antigravity, Factory, Cursor, OpenCode, Pi, Command Code and both
/// Copilot hook surfaces are read; every other harness keeps today's deferral.
/// </summary>
public sealed class ProjectDispatchHookProbeTests
{
    private const string AntigravityHookPath = ".agents/hooks.json";
    private const string FactoryHookPath = ".factory/hooks.json";
    private const string FactorySettingsPath = ".factory/settings.json";
    private const string CursorHookPath = ".cursor/hooks.json";
    private const string OpenCodeShimPath = ".opencode/plugins/kyber-arbiter.ts";
    private const string PiShimPath = ".pi/extensions/kyber-arbiter.ts";
    private const string CommandCodeModPath = ".commandcode/mods/kyber-arbiter.ts";
    private const string CopilotCliHookPath = ".github/hooks/kyber-arbiter.json";
    private const string ConductorAgentPath = ".github/agents/conductor.agent.md";

    private readonly InMemoryFileSystem _files = new();
    private readonly ProjectDispatchHookProbe _probe;

    public ProjectDispatchHookProbeTests() =>
        _probe = new ProjectDispatchHookProbe(_files, new FakeProcessEnvironment());

    private string Root => Path.Combine(_files.Root, "repo");

    [Fact]
    public void Antigravity_WhenAProjectGroupCarriesTheDispatchHook_Covers()
    {
        Write(
            AntigravityHookPath,
            """
            {
              "kyber-arbiter": {
                "PreToolUse": [
                  {
                    "matcher": "^invoke_subagent$",
                    "hooks": [
                      { "type": "command", "command": "kyber-weave-arbiter hook --harness antigravity" }
                    ]
                  }
                ]
              }
            }
            """);

        Assert.True(_probe.CoversHarness(Root, "antigravity"));
    }

    /// <summary>A command that only mentions the hook, or names a longer harness, starts nothing for this one.</summary>
    [Theory]
    [InlineData("echo kyber-weave-arbiter hook --harness factory")]
    [InlineData("kyber-weave-arbiter hook --harness factory2")]
    public void Factory_WhenTheCommandDoesNotRunItsHook_DoesNotCover(string command)
    {
        Write(
            FactoryHookPath,
            $$"""{"PreToolUse":[{"matcher":"Task","hooks":[{"type":"command","command":"{{command}}"}]}]}""");

        Assert.False(_probe.CoversHarness(Root, "factory"));
    }

    [Fact]
    public void Antigravity_WhenTheOnlyGroupIsNotADispatchHook_DoesNotCover()
    {
        Write(
            AntigravityHookPath,
            """
            {
              "codegraph-index": {
                "SessionStart": [
                  {
                    "hooks": [
                      { "type": "command", "command": "codegraph index" }
                    ]
                  }
                ]
              }
            }
            """);

        Assert.False(_probe.CoversHarness(Root, "antigravity"));
    }

    [Fact]
    public void Antigravity_WhenTheCommandIsTheUserLevelHook_DoesNotCover()
    {
        Write(
            AntigravityHookPath,
            """
            {
              "kyber-arbiter": {
                "PreToolUse": [
                  {
                    "matcher": "^invoke_subagent$",
                    "hooks": [
                      { "type": "command", "command": "kyber-weave-arbiter hook --harness antigravity --scope global" }
                    ]
                  }
                ]
              }
            }
            """);

        Assert.False(_probe.CoversHarness(Root, "antigravity"));
    }

    [Theory]
    [InlineData("kyber-weave-arbiter hook --harness antigravity --scope=global")]
    [InlineData("kyber-weave-arbiter hook --harness antigravity --scope  global")]
    public void Antigravity_WhenTheCommandIsAGlobalScopeSpelling_DoesNotCover(string command)
    {
        Write(
            AntigravityHookPath,
            $$"""
            {
              "kyber-arbiter": {
                "PreToolUse": [
                  {
                    "matcher": "^invoke_subagent$",
                    "hooks": [
                      { "type": "command", "command": "{{command}}" }
                    ]
                  }
                ]
              }
            }
            """);

        Assert.False(_probe.CoversHarness(Root, "antigravity"));
    }

    [Fact]
    public void Antigravity_WhenTheFileIsAbsent_DoesNotCover() =>
        Assert.False(_probe.CoversHarness(Root, "antigravity"));

    [Fact]
    public void Antigravity_WhenTheFileCannotBeRead_SurfacesTheFailure()
    {
        Write(AntigravityHookPath, "{}");
        _files.FailWhen(
            operation => operation.Name == nameof(InMemoryFileSystem.ReadAllText),
            new UnauthorizedAccessException("denied"));

        UnauthorizedAccessException ex = Assert.Throws<UnauthorizedAccessException>(
            () => _probe.CoversHarness(Root, "antigravity"));
        Assert.Equal("denied", ex.Message);
    }

    [Fact]
    public void Antigravity_WhenTheFileIsNotJson_DoesNotCover()
    {
        Write(AntigravityHookPath, "not json");

        Assert.False(_probe.CoversHarness(Root, "antigravity"));
    }

    [Fact]
    public void Antigravity_WhenTheFileIsJsonc_Covers()
    {
        Write(
            AntigravityHookPath,
            """
            {
              // A comment must not hide the hook.
              "kyber-arbiter": {
                "PreToolUse": [
                  {
                    "matcher": "^invoke_subagent$",
                    "hooks": [
                      { "type": "command", "command": "kyber-weave-arbiter hook --harness antigravity" },
                    ],
                  },
                ],
              },
            }
            """);

        Assert.True(_probe.CoversHarness(Root, "antigravity"));
    }

    [Fact]
    public void Factory_WhenAPreToolUseGroupCarriesTheDispatchHook_Covers()
    {
        Write(FactoryHookPath, FactoryHooks(FactoryProjectHook));

        Assert.True(_probe.CoversHarness(Root, "factory"));
    }

    [Fact]
    public void Factory_WhenTheMatcherDoesNotMatchTheDispatchTool_DoesNotCover()
    {
        Write(FactoryHookPath, FactoryHooks(FactoryProjectHook, matcher: "^Bash$"));

        Assert.False(_probe.CoversHarness(Root, "factory"));
    }

    [Fact]
    public void Factory_WhenTheCommandIsTheUserLevelHook_DoesNotCover()
    {
        Write(FactoryHookPath, FactoryHooks(FactoryProjectHook + " --scope global"));

        Assert.False(_probe.CoversHarness(Root, "factory"));
    }

    [Fact]
    public void Factory_WhenTheFileIsAbsent_DoesNotCover() =>
        Assert.False(_probe.CoversHarness(Root, "factory"));

    [Fact]
    public void Factory_WhenTheFileIsNotJson_DoesNotCover()
    {
        Write(FactoryHookPath, "not json");

        Assert.False(_probe.CoversHarness(Root, "factory"));
    }

    [Fact]
    public void Factory_WhenTheFileIsJsonc_Covers()
    {
        Write(
            FactoryHookPath,
            """
            {
              // Factory tolerates JSONC, so a comment must not hide the hook.
              "PreToolUse": [
                {
                  "matcher": "Task",
                  "hooks": [
                    { "type": "command", "command": "kyber-weave-arbiter hook --harness factory" },
                  ],
                },
              ],
            }
            """);

        Assert.True(_probe.CoversHarness(Root, "factory"));
    }

    [Fact]
    public void Factory_WhenHooksJsonIsAbsent_ReadsTheSettingsHooksKey()
    {
        Write(FactorySettingsPath, $$"""{"hooks": {{FactoryHooks(FactoryProjectHook)}}}""");

        Assert.True(_probe.CoversHarness(Root, "factory"));
    }

    [Fact]
    public void Factory_WhenHooksJsonAndSettingsBothExist_HooksJsonWins()
    {
        // The settings file carries a hook, but Factory reads hooks.json and ignores the key,
        // so a hooks.json with no dispatch hook must not be covered.
        Write(FactoryHookPath, FactoryHooks(FactoryProjectHook, matcher: "^Bash$"));
        Write(FactorySettingsPath, $$"""{"hooks": {{FactoryHooks(FactoryProjectHook)}}}""");

        Assert.False(_probe.CoversHarness(Root, "factory"));
    }

    [Fact]
    public void Cursor_WhenAPreToolUseEntryCarriesTheDispatchHook_Covers()
    {
        Write(
            CursorHookPath,
            """
            {
              "version": 1,
              "hooks": {
                "preToolUse": [
                  {
                    "command": "kyber-weave-arbiter hook --harness cursor",
                    "matcher": "Task"
                  }
                ]
              }
            }
            """);

        Assert.True(_probe.CoversHarness(Root, "cursor"));
    }

    [Fact]
    public void Cursor_WhenTheEntryHasNoMatcher_Covers()
    {
        Write(
            CursorHookPath,
            """
            {
              "version": 1,
              "hooks": {
                "preToolUse": [
                  { "command": "kyber-weave-arbiter hook --harness cursor" }
                ]
              }
            }
            """);

        Assert.True(_probe.CoversHarness(Root, "cursor"));
    }

    [Fact]
    public void Cursor_WhenTheCommandIsTheUserLevelHook_DoesNotCover()
    {
        Write(
            CursorHookPath,
            """
            {
              "version": 1,
              "hooks": {
                "preToolUse": [
                  {
                    "command": "kyber-weave-arbiter hook --harness cursor --scope global",
                    "matcher": "Task"
                  }
                ]
              }
            }
            """);

        Assert.False(_probe.CoversHarness(Root, "cursor"));
    }

    [Fact]
    public void Cursor_WhenTheMatcherDoesNotMatchTheDispatchTool_DoesNotCover()
    {
        Write(
            CursorHookPath,
            """
            {
              "version": 1,
              "hooks": {
                "preToolUse": [
                  {
                    "command": "kyber-weave-arbiter hook --harness cursor",
                    "matcher": "^Bash$"
                  }
                ]
              }
            }
            """);

        Assert.False(_probe.CoversHarness(Root, "cursor"));
    }

    [Fact]
    public void Cursor_WhenOnlyASessionStartEntryExists_DoesNotCover()
    {
        Write(
            CursorHookPath,
            """
            {
              "version": 1,
              "hooks": {
                "sessionStart": [
                  { "command": "kyber-weave-arbiter hook --harness cursor" }
                ]
              }
            }
            """);

        Assert.False(_probe.CoversHarness(Root, "cursor"));
    }

    [Fact]
    public void Cursor_WhenTheFileIsAbsent_DoesNotCover() =>
        Assert.False(_probe.CoversHarness(Root, "cursor"));

    [Fact]
    public void Cursor_WhenTheFileIsNotJson_DoesNotCover()
    {
        Write(CursorHookPath, "not json");

        Assert.False(_probe.CoversHarness(Root, "cursor"));
    }

    [Fact]
    public void Cursor_WhenTheFileIsJsonc_Covers()
    {
        Write(
            CursorHookPath,
            """
            {
              // A comment must not hide the hook.
              "version": 1,
              "hooks": {
                "preToolUse": [
                  { "command": "kyber-weave-arbiter hook --harness cursor" },
                ],
              },
            }
            """);

        Assert.True(_probe.CoversHarness(Root, "cursor"));
    }

    [Fact]
    public void OpenCode_WhenTheShimCarriesTheProjectHook_Covers()
    {
        Write(
            OpenCodeShimPath,
            """
            const command = "kyber-weave-arbiter";
            export const KyberArbiter = async () => command;
            """);

        Assert.True(_probe.CoversHarness(Root, "opencode"));
    }

    [Fact]
    public void OpenCode_WhenTheShimIsTheUserLevelHook_DoesNotCover()
    {
        Write(
            OpenCodeShimPath,
            """
            const command = ["kyber-weave-arbiter", "--scope", "global"];
            export const KyberArbiter = async () => command;
            """);

        Assert.False(_probe.CoversHarness(Root, "opencode"));
    }

    [Fact]
    public void OpenCode_WhenTheShimIsAbsent_DoesNotCover() =>
        Assert.False(_probe.CoversHarness(Root, "opencode"));

    [Theory]
    [InlineData("""const command = ["kyber-weave-arbiter","--scope","global"];""")]
    [InlineData("""const command = ['kyber-weave-arbiter', '--scope', 'global'];""")]
    [InlineData("""const command = ["kyber-weave-arbiter", "--scope", "GLOBAL"];""")]
    public void OpenCode_WhenTheGlobalShimUsesAnotherSpelling_DoesNotCover(string shim)
    {
        Write(OpenCodeShimPath, shim);

        Assert.False(_probe.CoversHarness(Root, "opencode"));
    }

    [Fact]
    public void OpenCode_WhenTheMarkerIsOnlyAComment_DoesNotCover()
    {
        Write(
            OpenCodeShimPath,
            """
            // const command = "kyber-weave-arbiter";
            export const unused = 1;
            """);

        Assert.False(_probe.CoversHarness(Root, "opencode"));
    }

    [Fact]
    public void OpenCode_WhenACommentMentionsTheGlobalFlag_StillCoversTheProjectHook()
    {
        Write(
            OpenCodeShimPath,
            """
            // ["kyber-weave-arbiter", "--scope", "global"]
            const command = "kyber-weave-arbiter";
            """);

        Assert.True(_probe.CoversHarness(Root, "opencode"));
    }

    [Fact]
    public void Pi_WhenTheExtensionCarriesTheProjectHook_Covers()
    {
        Write(
            PiShimPath,
            """
            const command = "kyber-weave-arbiter";
            export const KyberArbiter = async () => command;
            """);

        Assert.True(_probe.CoversHarness(Root, "pi"));
    }

    [Fact]
    public void Pi_WhenTheExtensionIsTheUserLevelHook_DoesNotCover()
    {
        Write(
            PiShimPath,
            """
            const command = ["kyber-weave-arbiter", "--scope", "global"];
            export const KyberArbiter = async () => command;
            """);

        Assert.False(_probe.CoversHarness(Root, "pi"));
    }

    [Fact]
    public void Pi_WhenTheExtensionIsAbsent_DoesNotCover() =>
        Assert.False(_probe.CoversHarness(Root, "pi"));

    [Fact]
    public void CommandCode_WhenTheProjectModCarriesTheProjectHook_Covers()
    {
        Write(
            CommandCodeModPath,
            """
            const command = "kyber-weave-arbiter";
            export default function (cmd) { cmd.hooks({}); }
            """);

        Assert.True(_probe.CoversHarness(Root, "commandcode"));
    }

    [Fact]
    public void CommandCode_WhenTheProjectModIsTheUserLevelHook_DoesNotCover()
    {
        Write(
            CommandCodeModPath,
            """
            const command = ["kyber-weave-arbiter", "--scope", "global"];
            export default function (cmd) { cmd.hooks({}); }
            """);

        Assert.False(_probe.CoversHarness(Root, "commandcode"));
    }

    [Fact]
    public void CommandCode_WhenTheProjectModIsAbsent_DoesNotCover() =>
        Assert.False(_probe.CoversHarness(Root, "commandcode"));

    [Theory]
    [InlineData("claude")]
    [InlineData("zcode")]
    public void AnotherHarness_KeepsTheDeferral(string harness) =>
        Assert.True(_probe.CoversHarness(Root, harness));

    [Fact]
    public void CopilotCli_WhenTheProjectHooksFileIsTheOneSquadRenders_Covers()
    {
        SquadDeploymentFile rendered = CopilotRenderer.RenderCliHooksFile(
            60, SquadDeploymentScope.Project, CopilotCliHookPath, includeWorkerGuard: false);
        Write(CopilotCliHookPath, Encoding.UTF8.GetString(rendered.Content.Span));

        Assert.True(_probe.CoversHarness(Root, "copilot-cli"));
    }

    [Fact]
    public void CopilotCli_WhenTheProjectHooksFileIsAbsent_DoesNotCover() =>
        Assert.False(_probe.CoversHarness(Root, "copilot-cli"));

    [Theory]
    [InlineData("task", "bash", "kyber-weave-arbiter hook --harness copilot-cli --scope global")]
    [InlineData("view", "bash", "kyber-weave-arbiter hook --harness copilot-cli")]
    [InlineData("task", "powershell", "kyber-weave-arbiter hook --harness copilot-cli")]
    [InlineData("task", "bash", "kyber-weave-arbiter worker-guard --harness copilot-cli")]
    [InlineData("task", "bash", "echo kyber-weave-arbiter hook --harness copilot-cli")]
    public void CopilotCli_WhenNothingRunsTheProjectHookBeforeADispatch_DoesNotCover(
        string matcher, string shellField, string command)
    {
        Write(
            CopilotCliHookPath,
            $$"""
            { "version": 1, "hooks": { "preToolUse": [
              { "type": "command", "matcher": "{{matcher}}", "{{shellField}}": "{{command}}" }
            ] } }
            """);

        Assert.False(_probe.CoversHarness(Root, "copilot-cli"));
    }

    [Fact]
    public void CopilotCli_WhenTheProjectHooksFileIsNotJson_DoesNotCover()
    {
        Write(CopilotCliHookPath, "{ not json");

        Assert.False(_probe.CoversHarness(Root, "copilot-cli"));
    }

    private static string AgentFile(string eventName, string command) =>
        $"---\nname: conductor\ndescription: Fixture.\nhooks:\n  {eventName}:\n  - type: command\n    command: {command}\n---\n\nBody.\n";

    [Fact]
    public void CopilotVsCode_WhenTheCallingAgentDeclaresTheProjectHook_Covers()
    {
        Write(ConductorAgentPath, AgentFile(
            "PreToolUse", ArbiterHookWiring.HookCommandLine("copilot-vscode", "conductor")));

        Assert.True(_probe.CoversHarness(Root, "copilot-vscode", "conductor"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("dev-easy")]
    [InlineData("../agents/conductor")]
    public void CopilotVsCode_WhenTheCallerNamesNoAgentFileOfItsOwn_DoesNotCover(string? caller)
    {
        Write(ConductorAgentPath, AgentFile(
            "PreToolUse", ArbiterHookWiring.HookCommandLine("copilot-vscode", "conductor")));

        Assert.False(_probe.CoversHarness(Root, "copilot-vscode", caller));
    }

    [Theory]
    [InlineData("preToolUse", "kyber-weave-arbiter hook --harness copilot-vscode --caller conductor")]
    [InlineData("PostToolUse", "kyber-weave-arbiter hook --harness copilot-vscode --caller conductor")]
    [InlineData("PreToolUse", "kyber-weave-arbiter hook --harness copilot-vscode --caller conductor --scope global")]
    [InlineData("PreToolUse", "kyber-weave-arbiter guard")]
    [InlineData("PreToolUse", "echo kyber-weave-arbiter hook --harness copilot-vscode --caller conductor")]
    [InlineData("PreToolUse", "kyber-weave-arbiter hook --harness copilot-vscode --caller dev-easy")]
    public void CopilotVsCode_WhenTheAgentRunsNoProjectHookBeforeADispatch_DoesNotCover(string eventName, string command)
    {
        Write(ConductorAgentPath, AgentFile(eventName, command));

        Assert.False(_probe.CoversHarness(Root, "copilot-vscode", "conductor"));
    }

    [Theory]
    [InlineData("No frontmatter here.\n")]
    [InlineData("---\nname: conductor\n---\n\nBody.\n")]
    [InlineData("---\nhooks: [unclosed\n---\n\nBody.\n")]
    public void CopilotVsCode_WhenTheAgentFileDeclaresNothingReadable_DoesNotCover(string content)
    {
        Write(ConductorAgentPath, content);

        Assert.False(_probe.CoversHarness(Root, "copilot-vscode", "conductor"));
    }

    private const string FactoryProjectHook = "kyber-weave-arbiter hook --harness factory";

    private static string FactoryHooks(string command, string matcher = "Task") =>
        $$"""
        {
          "PreToolUse": [
            {
              "matcher": "{{matcher}}",
              "hooks": [
                { "type": "command", "command": "{{command}}" }
              ]
            }
          ]
        }
        """;

    private void Write(string relativePath, string content)
    {
        string path = Path.Combine(Root, relativePath);
        string directory = Path.GetDirectoryName(path)!;
        _files.CreateDirectory(directory);
        _files.WriteAllText(path, content);
    }
}
