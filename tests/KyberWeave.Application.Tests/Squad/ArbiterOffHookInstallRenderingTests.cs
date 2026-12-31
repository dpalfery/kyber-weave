using System.Text;
using System.Text.Json.Nodes;
using KyberWeave.Application.Arbiter;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using KyberWeave.Tests.Fixtures;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// With the Arbiter off, every harness whose hook can rewrite a dispatch still gets the dispatch hook, at project and
/// at user scope, and none of the file or worker guards, which run on every tool call.
/// </summary>
public sealed class ArbiterOffHookInstallRenderingTests : IDisposable
{
    private readonly ArbiterSquadFixture _fixture = ArbiterSquadFixture.CreateInMemory(new InMemoryFileSystem());

    public void Dispose() => _fixture.Dispose();

    public static TheoryData<SquadTarget, SquadDeploymentScope, string> Harnesses => new()
    {
        { SquadTarget.Claude, SquadDeploymentScope.Global, "claude" },
        { SquadTarget.Codex, SquadDeploymentScope.Project, "codex" },
        { SquadTarget.Codex, SquadDeploymentScope.Global, "codex" },
        { SquadTarget.Copilot, SquadDeploymentScope.Global, "copilot-cli" },
        { SquadTarget.Cursor, SquadDeploymentScope.Project, "cursor" },
        { SquadTarget.Cursor, SquadDeploymentScope.Global, "cursor" },
        { SquadTarget.Devin, SquadDeploymentScope.Project, "devin" },
        { SquadTarget.Devin, SquadDeploymentScope.Global, "devin" },
        { SquadTarget.Antigravity, SquadDeploymentScope.Project, "antigravity" },
        { SquadTarget.Antigravity, SquadDeploymentScope.Global, "antigravity" },
        { SquadTarget.Factory, SquadDeploymentScope.Project, "factory" },
        { SquadTarget.Factory, SquadDeploymentScope.Global, "factory" },
        { SquadTarget.Kilo, SquadDeploymentScope.Project, "kilo" },
        { SquadTarget.Kilo, SquadDeploymentScope.Global, "kilo" },
        { SquadTarget.OpenCode, SquadDeploymentScope.Project, "opencode" },
        { SquadTarget.OpenCode, SquadDeploymentScope.Global, "opencode" },
        { SquadTarget.Pi, SquadDeploymentScope.Project, "pi" },
        { SquadTarget.Pi, SquadDeploymentScope.Global, "pi" },
        { SquadTarget.CommandCode, SquadDeploymentScope.Project, "commandcode" },
        { SquadTarget.CommandCode, SquadDeploymentScope.Global, "commandcode" },
    };

    /// <summary>
    /// The user-level hook stands aside for a project only when the project has a hook of its own. The probe has to read
    /// what the renderer writes, and to report nothing for a project that has none.
    /// </summary>
    [Theory]
    [InlineData(SquadTarget.Antigravity, "antigravity")]
    [InlineData(SquadTarget.Codex, "codex")]
    [InlineData(SquadTarget.CommandCode, "commandcode")]
    [InlineData(SquadTarget.Cursor, "cursor")]
    [InlineData(SquadTarget.Devin, "devin")]
    [InlineData(SquadTarget.Factory, "factory")]
    [InlineData(SquadTarget.Kilo, "kilo")]
    [InlineData(SquadTarget.OpenCode, "opencode")]
    [InlineData(SquadTarget.Pi, "pi")]
    public async Task CoversHarness_ReadsTheProjectHookTheRendererWrites(SquadTarget target, string harness)
    {
        const string root = "/kw/probed";
        SquadRenderResult result = await _fixture.Registry([Renderer(target)]).RenderAsync(new SquadRenderRequest(
            SourceDirectory: _fixture.Path,
            Targets: [target],
            Scope: SquadDeploymentScope.Project,
            Arbiter: new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: 5)).Prepared(_fixture));
        InMemoryFileSystem files = new();
        files.CreateDirectory(root);
        ProjectDispatchHookProbe probe = new(files, new FakeProcessEnvironment(currentDirectory: root));

        Assert.False(probe.CoversHarness(root, harness));

        foreach (SquadDeploymentFile file in result.Files)
        {
            Write(files, root, file.RelativePath, Encoding.UTF8.GetString(file.Content.Span));
        }

        foreach (SquadRenderedBlock block in result.Blocks ?? [])
        {
            Write(files, root, block.RelativePath, Splice(block));
        }

        Assert.True(probe.CoversHarness(root, harness));
    }

    private static void Write(InMemoryFileSystem files, string root, string relativePath, string content)
    {
        string path = Path.Combine(root, relativePath);
        files.CreateDirectory(Path.GetDirectoryName(path)!);
        files.WriteAllText(path, content);
    }

    [Theory]
    [MemberData(nameof(Harnesses))]
    public async Task RenderAsync_ArbiterOff_InstallsTheDispatchHookAndNoGuard(
        SquadTarget target, SquadDeploymentScope scope, string harness)
    {
        SquadRenderResult result = await _fixture.Registry([Renderer(target)]).RenderAsync(new SquadRenderRequest(
            SourceDirectory: _fixture.Path,
            Targets: [target],
            Scope: scope,
            Arbiter: new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: 5)),
            new FixedGlobalRoots(_fixture.Path));
        Assert.True(result.Success, string.Join("; ", result.Errors));

        List<SquadRenderedBlockEntry> entries = [.. (result.Blocks ?? []).SelectMany(block => block.Entries)];
        List<string> hooks =
        [
            .. entries.Select(entry => entry.Entry.ToJsonString()),
            .. result.Files
                .Where(file => Path.GetFileName(file.RelativePath).StartsWith("kyber-arbiter.", StringComparison.Ordinal))
                .Select(file => Encoding.UTF8.GetString(file.Content.Span)),
        ];

        Assert.Contains(hooks, hook => hook.Contains("kyber-weave-arbiter", StringComparison.Ordinal)
            && hook.Contains(harness, StringComparison.Ordinal));
        Assert.DoesNotContain(hooks, hook => hook.Contains("worker-guard", StringComparison.Ordinal));
        Assert.DoesNotContain(hooks, hook => hook.Contains("\"*\"", StringComparison.Ordinal));
        Assert.DoesNotContain(entries, entry => entry.Container is "SessionStart" or "SessionEnd" or "SubagentStop");
        Assert.DoesNotContain(result.Degradations, record => record.Code == "arbiter-not-enforced");
        AssertExactlyTheDispatchHook(result, entries, target, scope, harness);
        if (scope == SquadDeploymentScope.Global)
        {
            AssertReadAsAUserHook(result, target);
        }
    }

    /// <summary>
    /// Claude has no project hook file: the hook rides on the agents that dispatch, and on no one else.
    /// </summary>
    [Fact]
    public async Task RenderAsync_ArbiterOffAtClaudeProjectScope_HooksOnlyTheDispatchersDispatchCall()
    {
        SquadRenderResult result = await _fixture.Registry([Renderer(SquadTarget.Claude)]).RenderAsync(
            new SquadRenderRequest(
                SourceDirectory: _fixture.Path,
                Targets: [SquadTarget.Claude],
                Scope: SquadDeploymentScope.Project,
                Arbiter: new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: 5)).Prepared(_fixture));
        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Empty(result.Blocks ?? []);

        Dictionary<string, string> hooked = result.Files
            .Select(file => (Name: Path.GetFileNameWithoutExtension(file.RelativePath),
                Text: Encoding.UTF8.GetString(file.Content.Span)))
            .Where(file => file.Text.Contains("kyber-weave-arbiter", StringComparison.Ordinal))
            .ToDictionary(file => file.Name, file => file.Text, StringComparer.Ordinal);

        Assert.Equal(
            [ArbiterSquadFixture.Architect, ArbiterSquadFixture.CodeReviewer, ArbiterSquadFixture.Conductor,
                ArbiterSquadFixture.ProductOwner],
            hooked.Keys.Order(StringComparer.Ordinal));
        Assert.All(hooked, agent =>
        {
            Assert.Contains("PreToolUse", agent.Value, StringComparison.Ordinal);
            Assert.Contains("PostToolUse", agent.Value, StringComparison.Ordinal);
            string command = ArbiterHookWiring.HookCommandLine("claude", agent.Key, SquadDeploymentScope.Project);
            Assert.Equal(2, agent.Value.Split(command).Length - 1);
            Assert.Equal(2, agent.Value.Split("^(Agent|Task)$").Length - 1);
            Assert.DoesNotContain("Bash", agent.Value.Split("\n---", 2)[0].Split("hooks:", 2)[1], StringComparison.Ordinal);
        });
    }

    private static readonly Dictionary<SquadTarget, string> DispatchMatchers = new()
    {
        [SquadTarget.Claude] = "^(Agent|Task)$",
        [SquadTarget.Codex] = "^(Agent|(.*[._:/])?spawn_agent)$",
        [SquadTarget.Devin] = "^run_subagent$",
        [SquadTarget.Antigravity] = "^invoke_subagent$",
        [SquadTarget.Factory] = "Task",
        [SquadTarget.Cursor] = "Task",
    };

    // The whole disabled hook set: which events, which matcher and which command, so a dropped return entry or a
    // dropped --scope fails here.
    private static void AssertExactlyTheDispatchHook(
        SquadRenderResult result,
        IReadOnlyList<SquadRenderedBlockEntry> entries,
        SquadTarget target,
        SquadDeploymentScope scope,
        string harness)
    {
        string command = ArbiterHookWiring.HookCommandLine(harness, scope);
        if (DispatchMatchers.TryGetValue(target, out string? matcher))
        {
            Assert.Equal(
                ["POSTTOOLUSE", "PRETOOLUSE"],
                entries.Select(entry => entry.Container.ToUpperInvariant()).Order(StringComparer.Ordinal));
            Assert.All(entries, entry =>
            {
                Assert.Equal(matcher, (string?)entry.Entry["matcher"]);
                JsonNode ran = target == SquadTarget.Cursor
                    ? entry.Entry
                    : Assert.Single(entry.Entry["hooks"]!.AsArray())!;
                Assert.Equal(command, (string?)ran["command"]);
            });
            return;
        }

        Assert.Empty(entries);
        string hookFile = Encoding.UTF8.GetString(Assert.Single(
            result.Files,
            file => Path.GetFileName(file.RelativePath).StartsWith("kyber-arbiter.", StringComparison.Ordinal))
            .Content.Span);
        if (target == SquadTarget.Copilot)
        {
            JsonObject hooks = JsonNode.Parse(hookFile)!["hooks"]!.AsObject();
            Assert.Equal(["preToolUse", "postToolUse", "subagentStop"], hooks.Select(pair => pair.Key));
            Assert.All(hooks, pair =>
            {
                JsonNode entry = Assert.Single(pair.Value!.AsArray())!;
                Assert.Equal(pair.Key == "subagentStop" ? null : "task", (string?)entry["matcher"]);
                Assert.Equal(command, (string?)entry["bash"]);
                Assert.Equal(command, (string?)entry["powershell"]);
            });
            return;
        }

        // The call that starts the hook, with its whole argument list, and the handler that reaches it as one block:
        // the before-tool registration, the dispatch-tool filter and the call, with nothing between them.
        (string spawn, string handler) = target switch
        {
            SquadTarget.Kilo => ("Bun.spawn([\"kyber-weave-arbiter\", ", """
                "tool.execute.before": async (input, output) => {
                if (!["task"].includes(input.tool)) {
                return;
                }
                const root = resolveRepositoryRoot(directory);
                const envelope = {
                schema: "kyber-arbiter.plugin-event/v1",
                harness: "kilo",
                phase: "before",
                tool: input.tool,
                "call-id": input.callID,
                session: input.sessionID,
                cwd: root,
                args: input.args ?? output.args,
                };
                const decision = await runArbiterHook(envelope, root);
                """),
            SquadTarget.OpenCode => ("Bun.spawn([\"kyber-weave-arbiter\", ", """
                const before = await ctx.tool.hook("execute.before", async (event: any) => {
                if (!["task","subagent"].includes(event.tool)) {
                return;
                }
                const root = resolveRepositoryRoot(ctx.location?.directory);
                const envelope = {
                schema: "kyber-arbiter.plugin-event/v1",
                harness: "opencode",
                phase: "before",
                tool: event.tool,
                "call-id": event.id,
                session: event.sessionID,
                cwd: root,
                args: event.input,
                };
                const decision = await runArbiterHook(envelope, root);
                """),
            SquadTarget.Pi => ("spawnSync(\"kyber-weave-arbiter\", [", """
                pi.on("tool_call", async (event: any) => {
                if (event.toolName !== "Agent") {
                return;
                }
                const envelope = {
                schema: "kyber-arbiter.plugin-event/v1",
                harness: "pi",
                phase: "before",
                tool: event.toolName,
                "call-id": event.toolCallId,
                session: event.sessionId ?? event.session ?? "",
                cwd: process.cwd(),
                args: event.input,
                };
                const decision = runArbiterHook(envelope);
                """),
            // No executed-mod test covers Command Code, so its spawn is asserted inside the helper the handler calls.
            SquadTarget.CommandCode => ("function runArbiterHook(envelope: unknown): ArbiterDecision {\ntry {\nconst result = spawnSync(\"kyber-weave-arbiter\", [", """
                beforeToolCall: ({ toolName, input, toolCallId }, ctx) => {
                if (toolName !== "agent") {
                return undefined;
                }
                const envelope = {
                schema: "kyber-arbiter.plugin-event/v1",
                harness: "commandcode",
                phase: "before",
                tool: toolName,
                "call-id": toolCallId,
                session: ctx?.session ?? "",
                cwd: ctx?.cwd ?? process.cwd(),
                args: input,
                };
                const decision = runArbiterHook(envelope);
                """),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Not a plugin harness."),
        };
        string global = scope == SquadDeploymentScope.Global ? ", \"--scope\", \"global\"" : string.Empty;
        string unindented = string.Join('\n', hookFile.Split('\n').Select(line => line.Trim()));
        Assert.Contains($"{spawn}\"hook\", \"--harness\", \"{harness}\"{global}]", unindented, StringComparison.Ordinal);
        Assert.Contains(handler.ReplaceLineEndings("\n"), unindented, StringComparison.Ordinal);
    }

    // What Squad writes at user scope is what the doctor and the gating report read back as a hook.
    private static void AssertReadAsAUserHook(SquadRenderResult result, SquadTarget target)
    {
        InMemoryFileSystem files = new();
        string? path = null;
        foreach (SquadDeploymentFile file in result.Files.Where(file =>
                     Path.GetFileName(file.RelativePath).StartsWith("kyber-arbiter.", StringComparison.Ordinal)))
        {
            Write(files, "/kw/user", file.RelativePath, Encoding.UTF8.GetString(file.Content.Span));
            path = Path.Combine("/kw/user", file.RelativePath);
        }

        foreach (SquadRenderedBlock block in result.Blocks ?? [])
        {
            Write(files, "/kw/user", block.RelativePath, Splice(block));
            path = Path.Combine("/kw/user", block.RelativePath);
        }

        Assert.NotNull(path);
        // The record an install leaves: a plugin counts only if its rendered path is the one the check looks for.
        SquadReceipt receipt = new(
            "kyber-squad.receipt/v3",
            SquadDeploymentScope.Global,
            "/kw/user",
            DateTimeOffset.UnixEpoch,
            [],
            [
                .. result.Files.Select(file => new SquadOwnedFile(
                    file.RelativePath, new string('0', 64), SquadTargetCatalog.GetToken(target), Adopted: false)),
            ]);
        Assert.True(ArbiterPromptHooks.UserHookRunsBeforeDispatch(
            files, new FakeProcessEnvironment(currentDirectory: "/kw/user"), receipt, target, path));
    }

    private static string Splice(SquadRenderedBlock block)
    {
        // Cursor spells its containers in lower case.
        List<JsonNode> Entries(string container) =>
            [.. block.Entries
                .Where(entry => entry.Container.Equals(container, StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.Entry.DeepClone())];

        return SquadHookJsonBlock.SpliceContent(
            block.Format, existing: null, Entries("PreToolUse"), Entries("PostToolUse")).Content;
    }

    private static ISquadRenderer Renderer(SquadTarget target) => target switch
    {
        SquadTarget.Claude => new ClaudeRenderer(),
        SquadTarget.Codex => new CodexRenderer(),
        SquadTarget.Copilot => new CopilotRenderer(),
        SquadTarget.Cursor => new CursorRenderer(),
        SquadTarget.Devin => new DevinRenderer(),
        SquadTarget.Antigravity => new AntigravityRenderer(),
        SquadTarget.Factory => new FactoryRenderer(),
        SquadTarget.Kilo => new KiloRenderer(),
        SquadTarget.OpenCode => new OpenCodeRenderer(),
        SquadTarget.Pi => new PiRenderer(),
        SquadTarget.CommandCode => new CommandCodeRenderer(),
        _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Not a harness this test covers."),
    };

    private sealed class FixedGlobalRoots(string root) : ISquadGlobalRootResolver
    {
        public string ResolveGlobalRoot(SquadTarget target) => Path.Combine(root, SquadTargetCatalog.GetToken(target));

        public string? HomeDirectory => null;
    }
}
