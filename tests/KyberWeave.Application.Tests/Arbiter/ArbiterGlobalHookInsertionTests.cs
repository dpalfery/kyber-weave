using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Docs.Search;
using KyberWeave.Core.Docs.Validation;
using KyberWeave.Domain.Docs;
using KyberWeave.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// The user-level hook at global scope for a harness whose project hook it can probe. When the project
/// enables the Arbiter but carries no hook of its own for that harness, the user-level hook inserts the
/// task prompt itself: deferring would leave the worker with only the header lines. When the project does
/// carry one, it keeps deferring and lets that hook decide.
/// </summary>
public sealed class ArbiterGlobalHookInsertionTests
{
    private const string TaskPrompt = "<task>\nImplement the parser.\n</task>\n\n<left-out>\nNothing was left out.\n</left-out>";
    private const string TaskDispatch =
        "KYBER-ARBITER: true\nPLAN_FILE: docs/plans/plan.md\nTASK: T3\n\nImplement the plan parser.";
    private const string AntigravityNoHookLog =
        "Arbiter global scope: no project antigravity hook; inserting the task prompt without evaluation.";
    private const string OpenCodeNoHookLog =
        "Arbiter global scope: no project opencode hook; inserting the task prompt without evaluation.";
    private const string FactoryNoHookLog =
        "Arbiter global scope: no project factory hook; inserting the task prompt without evaluation.";
    private const string CursorNoHookLog =
        "Arbiter global scope: no project cursor hook; inserting the task prompt without evaluation.";
    private const string PiNoHookLog =
        "Arbiter global scope: no project pi hook; inserting the task prompt without evaluation.";

    [Fact]
    public async Task GlobalScope_AntigravityWithoutAProjectHook_InsertsTheTaskPrompt()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Uncover("antigravity");
        string payload = AntigravityDispatch(scenario.ProjectRoot, TaskDispatch);

        HookRun run = await RunGlobal(scenario.Project, "antigravity", payload, new ScriptedPrompts());

        Assert.Equal(0, run.Exit);
        Assert.Contains(AntigravityNoHookLog, run.Stderr, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        JsonElement overwrite = document.RootElement.GetProperty("overwrite");
        Assert.StartsWith(TaskPrompt, overwrite.GetProperty("Prompt").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalScope_WhenTheProjectHookFileCannotBeRead_InsertsAndLogsTheFailure()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Answer = (_, _, _) => throw new UnauthorizedAccessException("denied");
        string payload = AntigravityDispatch(scenario.ProjectRoot, TaskDispatch);

        HookRun run = await RunGlobal(scenario.Project, "antigravity", payload, new ScriptedPrompts());

        Assert.Equal(0, run.Exit);
        Assert.Contains("could not be read (denied)", run.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("KW-ARB-HOOK-001", run.Stderr, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        Assert.StartsWith(
            TaskPrompt,
            document.RootElement.GetProperty("overwrite").GetProperty("Prompt").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalScope_WhenCheckingTheProjectHookFailsAnyOtherWay_StillInserts()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Answer = (_, _, _) => throw new ArgumentException("duplicate key");
        string payload = AntigravityDispatch(scenario.ProjectRoot, TaskDispatch);

        HookRun run = await RunGlobal(scenario.Project, "antigravity", payload, new ScriptedPrompts());

        Assert.DoesNotContain("KW-ARB-HOOK-001", run.Stderr, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        Assert.StartsWith(
            TaskPrompt,
            document.RootElement.GetProperty("overwrite").GetProperty("Prompt").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalScope_AntigravityWithAProjectHook_DefersAndWritesThePlainAllow()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Cover("antigravity");
        string payload = AntigravityDispatch(scenario.ProjectRoot, TaskDispatch);

        HookRun run = await RunGlobal(scenario.Project, "antigravity", payload, new ScriptedPrompts());

        Assert.Equal(0, run.Exit);
        Assert.Contains(ArbiterGlobalHookScenario.DeferredLog, run.Stderr, StringComparison.Ordinal);
        Assert.Contains("antigravity", run.Stderr, StringComparison.Ordinal);
        Assert.Equal("{\"decision\":\"allow\"}", run.Stdout);
        Assert.DoesNotContain(AntigravityNoHookLog, run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalScope_OpenCodeWithoutAProjectHook_InsertsTheTaskPrompt()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Uncover("opencode");
        string payload = OpenCodeDispatch(scenario.ProjectRoot, TaskDispatch);

        HookRun run = await RunGlobal(scenario.Project, "opencode", payload, new ScriptedPrompts());

        Assert.Equal(0, run.Exit);
        Assert.Contains(OpenCodeNoHookLog, run.Stderr, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        JsonElement root = document.RootElement;
        Assert.Equal("allow", root.GetProperty("decision").GetString());
        Assert.StartsWith(
            TaskPrompt,
            root.GetProperty("args").GetProperty("prompt").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalScope_OpenCodeWithAProjectHook_DefersAndWritesNoDocument()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Cover("opencode");
        string payload = OpenCodeDispatch(scenario.ProjectRoot, TaskDispatch);

        HookRun run = await RunGlobal(scenario.Project, "opencode", payload, new ScriptedPrompts());

        Assert.Equal(0, run.Exit);
        Assert.Contains(ArbiterGlobalHookScenario.DeferredLog, run.Stderr, StringComparison.Ordinal);
        Assert.Contains("opencode", run.Stderr, StringComparison.Ordinal);
        Assert.True(string.IsNullOrWhiteSpace(run.Stdout),
            $"A deferred OpenCode dispatch must emit no decision document. Output: {run.Stdout}");
        Assert.DoesNotContain(OpenCodeNoHookLog, run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalScope_FactoryWithoutAProjectHook_InsertsTheTaskPrompt()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Uncover("factory");
        string payload = FactoryDispatch(scenario.ProjectRoot, TaskDispatch);

        HookRun run = await RunGlobal(scenario.Project, "factory", payload, new ScriptedPrompts());

        Assert.Equal(0, run.Exit);
        Assert.Contains(FactoryNoHookLog, run.Stderr, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        JsonElement updated = document.RootElement.GetProperty("hookSpecificOutput").GetProperty("updatedInput");
        Assert.StartsWith(TaskPrompt, updated.GetProperty("prompt").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalScope_FactoryWithAProjectHook_DefersAndWritesNoDocument()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Cover("factory");
        string payload = FactoryDispatch(scenario.ProjectRoot, TaskDispatch);

        HookRun run = await RunGlobal(scenario.Project, "factory", payload, new ScriptedPrompts());

        Assert.Equal(0, run.Exit);
        Assert.Contains(ArbiterGlobalHookScenario.DeferredLog, run.Stderr, StringComparison.Ordinal);
        Assert.Contains("factory", run.Stderr, StringComparison.Ordinal);
        Assert.True(string.IsNullOrWhiteSpace(run.Stdout),
            $"A deferred Factory dispatch must emit no decision document. Output: {run.Stdout}");
        Assert.DoesNotContain(FactoryNoHookLog, run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalScope_CursorWithoutAProjectHook_InsertsTheTaskPrompt()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Uncover("cursor");
        string payload = ArbiterGlobalHookScenario.CursorTaskDispatch(scenario.ProjectRoot);

        HookRun run = await RunGlobal(scenario.Project, "cursor", payload, new ScriptedPrompts());

        Assert.Equal(0, run.Exit);
        Assert.Contains(CursorNoHookLog, run.Stderr, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        JsonElement updated = document.RootElement.GetProperty("updated_input");
        Assert.StartsWith(TaskPrompt, updated.GetProperty("prompt").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalScope_CursorWithAProjectHook_DefersAndWritesNoDocument()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Cover("cursor");
        string payload = ArbiterGlobalHookScenario.CursorTaskDispatch(scenario.ProjectRoot);

        HookRun run = await RunGlobal(scenario.Project, "cursor", payload, new ScriptedPrompts());

        Assert.Equal(0, run.Exit);
        Assert.Contains(ArbiterGlobalHookScenario.DeferredLog, run.Stderr, StringComparison.Ordinal);
        Assert.Contains("cursor", run.Stderr, StringComparison.Ordinal);
        Assert.True(string.IsNullOrWhiteSpace(run.Stdout),
            $"A deferred Cursor dispatch must emit no decision document. Output: {run.Stdout}");
        Assert.DoesNotContain(CursorNoHookLog, run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalScope_PiWithoutAProjectHook_InsertsTheTaskPrompt()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Uncover("pi");
        string payload = PiDispatch(scenario.ProjectRoot, TaskDispatch);

        HookRun run = await RunGlobal(scenario.Project, "pi", payload, new ScriptedPrompts());

        Assert.Equal(0, run.Exit);
        Assert.Contains(PiNoHookLog, run.Stderr, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        JsonElement root = document.RootElement;
        Assert.Equal("allow", root.GetProperty("decision").GetString());
        Assert.StartsWith(
            TaskPrompt,
            root.GetProperty("args").GetProperty("prompt").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalScope_PiWithAProjectHook_DefersAndWritesNoDocument()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Cover("pi");
        string payload = PiDispatch(scenario.ProjectRoot, TaskDispatch);

        HookRun run = await RunGlobal(scenario.Project, "pi", payload, new ScriptedPrompts());

        Assert.Equal(0, run.Exit);
        Assert.Contains(ArbiterGlobalHookScenario.DeferredLog, run.Stderr, StringComparison.Ordinal);
        Assert.Contains("pi", run.Stderr, StringComparison.Ordinal);
        Assert.True(string.IsNullOrWhiteSpace(run.Stdout),
            $"A deferred Pi dispatch must emit no decision document. Output: {run.Stdout}");
        Assert.DoesNotContain(PiNoHookLog, run.Stderr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("copilot-cli", "copilot-cli/pre-task-object.json", "toolArgs", null)]
    [InlineData("copilot-vscode", "copilot-vscode/pre-runsubagent-dispatch.json", "tool_input", "conductor")]
    public async Task GlobalScope_CopilotWithoutAProjectHook_InsertsTheTaskPrompt(
        string harness, string fixture, string argumentsKey, string? caller)
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        UseTheRealProbe(scenario);
        string payload = CopilotDispatch(scenario.ProjectRoot, fixture, argumentsKey);

        HookRun run = await RunGlobal(scenario.Project, harness, payload, new ScriptedPrompts(), caller);

        Assert.Equal(0, run.Exit);
        Assert.Contains($"no project {harness} hook", run.Stderr, StringComparison.Ordinal);
        Assert.Contains("Nothing was left out.", run.Stdout, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("copilot-cli", "copilot-cli/pre-task-object.json", "toolArgs", null)]
    [InlineData("copilot-vscode", "copilot-vscode/pre-runsubagent-dispatch.json", "tool_input", "conductor")]
    public async Task GlobalScope_CopilotWithItsProjectHook_DefersToIt(
        string harness, string fixture, string argumentsKey, string? caller)
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        UseTheRealProbe(scenario);
        scenario.WriteProjectFile(
            ".github/hooks/kyber-arbiter.json",
            """
            { "version": 1, "hooks": { "preToolUse": [
              { "type": "command", "matcher": "task", "bash": "kyber-weave-arbiter hook --harness copilot-cli" }
            ] } }
            """);
        scenario.WriteProjectFile(
            ".github/agents/conductor.agent.md",
            "---\nname: conductor\nhooks:\n  PreToolUse:\n  - type: command\n"
            + "    command: kyber-weave-arbiter hook --harness copilot-vscode --caller conductor\n---\n\nBody.\n");
        string payload = CopilotDispatch(scenario.ProjectRoot, fixture, argumentsKey);

        HookRun run = await RunGlobal(scenario.Project, harness, payload, new ScriptedPrompts(), caller);

        Assert.Equal(0, run.Exit);
        Assert.Contains(ArbiterGlobalHookScenario.DeferredLog, run.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("Nothing was left out.", run.Stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// The whole path over the real prompt service: the hook passes on the agent the harness is starting, so a
    /// handoff with no task file carries that agent's gates, and the task part its dispatcher wrote survives.
    /// </summary>
    [Fact]
    public async Task ATechnologyOnlyDispatchCarriesTheDispatchedAgentsGatesThroughTheRealPromptService()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Uncover("factory");
        using DocFixture docs = PlanTaskFileProbe.CorpusInMemory(PlanTaskFileProbe.PlanMarkdown());
        const string task = "<task>\nSlug: add-flag\nAdd the flag.\n</task>";
        string payload = FactoryDispatch(scenario.ProjectRoot, "TECHNOLOGY: csharp\n" + task, "dev-easy");

        HookRun run = await RunGlobal(scenario.Project, "factory", payload, new RealPrompts(docs));

        Assert.Equal(0, run.Exit);
        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        string? prompt = document.RootElement.GetProperty("hookSpecificOutput").GetProperty("updatedInput")
            .GetProperty("prompt").GetString();
        Assert.NotNull(prompt);
        Assert.Contains("`easy-gate`", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("medium-gate", prompt, StringComparison.Ordinal);
        Assert.EndsWith(task, prompt, StringComparison.Ordinal);
    }

    /// <summary>A handoff after a failed fix has no planned task, and the worker still has to learn of that attempt.</summary>
    [Fact]
    public async Task ATechnologyOnlyRetryStillTellsTheWorkerAnAttemptFailed()
    {
        using ArbiterGlobalHookScenario scenario = ArbiterGlobalHookScenario.Create();
        scenario.ProjectHooks.Uncover("factory");
        using DocFixture docs = PlanTaskFileProbe.CorpusInMemory(PlanTaskFileProbe.PlanMarkdown());
        string payload = FactoryDispatch(
            scenario.ProjectRoot,
            "TECHNOLOGY: csharp\nFAILED_ATTEMPTS: 1\n<task>\nSlug: fix-flag\nFix the flag.\n</task>",
            "dev-hard");

        HookRun run = await RunGlobal(scenario.Project, "factory", payload, new RealPrompts(docs));

        Assert.Equal(0, run.Exit);
        using JsonDocument document = JsonDocument.Parse(run.Stdout);
        string? prompt = document.RootElement.GetProperty("hookSpecificOutput").GetProperty("updatedInput")
            .GetProperty("prompt").GetString();
        Assert.NotNull(prompt);
        Assert.Contains("FAILED_ATTEMPTS: 1", prompt, StringComparison.Ordinal);
    }

    private static async Task<HookRun> RunGlobal(
        InMemoryArbiterHost host,
        string harness,
        string payload,
        ITaskPromptServiceFactory prompts,
        string? caller = null)
    {
        HookCommand command = host.HookCommand(host.Registry(host.Engine()), prompts: prompts);
        using StringWriter stdout = new();
        using StringWriter stderr = new();
        int exit = await command.RunAsync(harness, caller, payload, stdout, stderr, HookScope.Global, host.HomeDirectory);
        return new HookRun(exit, stdout.ToString(), stderr.ToString());
    }

    /// <summary>
    /// With the hook installed everywhere and the Arbiter off, this is every helper call a user makes: no label, no
    /// task line, no configuration. Nothing may be rewritten and no prompt may be asked for. Antigravity is the one
    /// harness that requires an answer, and its plain allow keeps the user's approval checks.
    /// </summary>
    [Theory]
    [InlineData("claude", "")]
    [InlineData("codex", "")]
    [InlineData("copilot-cli", "")]
    [InlineData("copilot-vscode", "")]
    [InlineData("cursor", "")]
    [InlineData("devin", "")]
    [InlineData("factory", "")]
    [InlineData("opencode", "")]
    [InlineData("kilo", "")]
    [InlineData("pi", "")]
    [InlineData("commandcode", "")]
    [InlineData("antigravity", "{\"decision\":\"allow\"}")]
    public async Task GlobalScope_AnOrdinaryDispatchWithTheArbiterOff_IsLeftExactlyAsItWas(string harness, string expected)
    {
        InMemoryArbiterHost host = InMemoryArbiterHost.Create();
        ScriptedPrompts prompts = new();

        HookRun run = await RunGlobal(
            host, harness, Dispatch(harness, host.RepoRoot, "Find where the parser lives."), prompts);

        Assert.Equal(0, run.Exit);
        Assert.Equal(expected, run.Stdout);
        Assert.Empty(prompts.Requests);
    }

    /// <summary>
    /// The same requests as a Squad agent writes them, label and technology line, are read as helper calls, so the case
    /// above is not vacuous.
    /// </summary>
    [Theory]
    [InlineData("claude")]
    [InlineData("codex")]
    [InlineData("copilot-cli")]
    [InlineData("copilot-vscode")]
    [InlineData("cursor")]
    [InlineData("devin")]
    [InlineData("factory")]
    [InlineData("opencode")]
    [InlineData("kilo")]
    [InlineData("pi")]
    [InlineData("commandcode")]
    [InlineData("antigravity")]
    public async Task GlobalScope_TheSameDispatchFromASquadAgent_GetsAPrompt(string harness)
    {
        InMemoryArbiterHost host = InMemoryArbiterHost.Create();
        ScriptedPrompts prompts = new();

        HookRun run = await RunGlobal(
            host, harness, Dispatch(harness, host.RepoRoot, "KYBER-ARBITER: true\nTECHNOLOGY: csharp\n\nFind where the parser lives."), prompts);

        Assert.Equal(0, run.Exit);
        Assert.Equal("csharp", Assert.Single(prompts.Requests).Technology);
        Assert.Contains("Implement the parser.", JsonNode.Parse(run.Stdout)!.ToJsonString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The project and user hooks are now both installed by default, so the second one to run sees a prompt the first
    /// already inserted, for a planned task and for a helper's role skills alike, and leaves it alone.
    /// </summary>
    [Theory]
    [InlineData(TaskPrompt + "\n\nKYBER-ARBITER: true\nTASK: T3")]
    [InlineData("<kw-skills>\nRead these.\n</kw-skills>\n\nKYBER-ARBITER: true\n\nFind the parser.")]
    public async Task GlobalScope_APromptTheOtherHookAlreadyInserted_IsNotInsertedAgain(string prompt)
    {
        InMemoryArbiterHost host = InMemoryArbiterHost.Create();
        ScriptedPrompts prompts = new();

        HookRun run = await RunGlobal(host, "claude", Dispatch("claude", host.RepoRoot, prompt), prompts);

        Assert.Equal(0, run.Exit);
        Assert.Equal(string.Empty, run.Stdout);
        Assert.Empty(prompts.Requests);
    }

    private static string Dispatch(string harness, string root, string prompt)
    {
        if (harness == "antigravity")
        {
            return AntigravityDispatch(root, prompt);
        }

        JsonObject arguments = new()
        {
            ["description"] = "Look around",
            ["prompt"] = prompt,
            ["message"] = prompt,
            ["subagent_type"] = "Explore",
            ["agent_type"] = harness == "copilot-cli" ? "explore" : "Explore",
        };
        JsonObject payload = harness switch
        {
            "opencode" or "kilo" or "pi" or "commandcode" => new JsonObject
            {
                ["schema"] = PluginEnvelope.SchemaV1,
                ["harness"] = harness,
                ["phase"] = "before",
                ["tool"] = harness switch { "pi" => "Agent", "commandcode" => "agent", _ => "task" },
                ["args"] = arguments,
            },
            "copilot-cli" => new JsonObject { ["toolName"] = "task", ["toolArgs"] = arguments },
            _ => new JsonObject
            {
                ["hook_event_name"] = harness == "cursor" ? "preToolUse" : "PreToolUse",
                ["tool_name"] = harness switch
                {
                    "claude" => "Agent",
                    "codex" => "spawn_agent",
                    "copilot-vscode" => "runSubagent",
                    "devin" => "run_subagent",
                    _ => "Task",
                },
                ["tool_input"] = arguments,
            },
        };
        payload["cwd"] = root;
        return payload.ToJsonString();
    }

    private static void UseTheRealProbe(ArbiterGlobalHookScenario scenario) =>
        scenario.ProjectHooks.Answer =
            new ProjectDispatchHookProbe(scenario.Project.Files, new FakeProcessEnvironment()).CoversHarness;

    private static string CopilotDispatch(string root, string fixture, string argumentsKey) =>
        ArbiterGlobalHookScenario.Fixture(root, fixture, payload =>
        {
            payload["cwd"] = root;
            payload[argumentsKey]!["prompt"] = TaskDispatch;
        });

    private static string AntigravityDispatch(string root, string prompt) =>
        ArbiterGlobalHookScenario.Fixture(root, "antigravity/real-pre-conductor-marked.json", payload =>
        {
            payload["workspacePaths"] = new JsonArray(root);
            payload["toolCall"]!["args"]!["Prompt"] = prompt;
        });

    private static string OpenCodeDispatch(string root, string prompt)
    {
        JsonObject envelope = new()
        {
            ["schema"] = PluginEnvelope.SchemaV1,
            ["harness"] = "opencode",
            ["phase"] = "before",
            ["tool"] = "task",
            ["call-id"] = "call-1",
            ["session"] = "ses-1",
            ["cwd"] = root,
            ["args"] = new JsonObject
            {
                ["description"] = "Implement T3",
                ["prompt"] = prompt,
                ["subagent_type"] = "dev-medium",
            },
        };
        return envelope.ToJsonString();
    }

    private static string FactoryDispatch(string root, string prompt, string agent = "dev-medium")
    {
        JsonObject payload = new()
        {
            ["session_id"] = "session-factory-1",
            ["transcript_path"] = Path.Combine(root, ".factory", "transcripts", "session-factory-1.jsonl"),
            ["cwd"] = root,
            ["permission_mode"] = "default",
            ["hook_event_name"] = "PreToolUse",
            ["tool_name"] = "Task",
            ["tool_input"] = new JsonObject
            {
                ["prompt"] = prompt,
                ["subagent_type"] = agent,
                ["description"] = "Implement T3",
            },
        };
        return payload.ToJsonString();
    }

    private static string PiDispatch(string root, string prompt)
    {
        JsonObject envelope = new()
        {
            ["schema"] = PluginEnvelope.SchemaV1,
            ["harness"] = "pi",
            ["phase"] = "before",
            ["tool"] = "Agent",
            ["call-id"] = "call-1",
            ["session"] = "ses-1",
            ["cwd"] = root,
            ["args"] = new JsonObject
            {
                ["description"] = "Implement T3",
                ["prompt"] = prompt,
                ["subagent_type"] = "dev-medium",
            },
        };
        return envelope.ToJsonString();
    }

    /// <summary>The real prompt service over an in-memory corpus whose developer tiers have different gates.</summary>
    private sealed class RealPrompts(DocFixture docs) : ITaskPromptServiceFactory
    {
        private static readonly KyberWeaveConfig s_config = KyberWeaveConfigAssembler.FromYaml("""
            ontology:
              docs-root: 6-Docs
              technologies: [csharp]

            review:
              task-gates:
                dev-easy:
                  - id: easy-gate
                    run: [echo, easy]
                dev-medium:
                  - id: medium-gate
                    run: [echo, medium]
            """);

        public ITaskPromptService ForRepository(string repositoryRoot, KyberWeaveConfig config)
        {
            IServiceProvider provider = DocsMemoryServicesD.Services(docs);
            DocumentIndex index = DocumentIndex.Build(
                docs.Loader(s_config.Ontology).Load(), FakeCodeGraphResolver.WithSymbols());
            return new Configured(new TaskPromptService(
                provider.GetRequiredService<IPlanTaskService>(),
                provider.GetRequiredService<IPacketHostFacts>(),
                provider.GetRequiredService<IWritableFileSystem>(),
                index.StandardsFor,
                provider.GetRequiredService<IProcessEnvironment>(),
                FixedKwSkillCatalog.Empty));
        }

        public Task<ITaskPromptService> ForRepositoryAsync(
            string repositoryRoot,
            KyberWeaveConfig config,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ForRepository(repositoryRoot, config));

        /// <summary>Builds every prompt under this corpus's configuration rather than the scenario's.</summary>
        private sealed class Configured(TaskPromptService inner) : ITaskPromptService
        {
            public TaskPromptResult Build(TaskPromptRequest request, KyberWeaveConfig config) => inner.Build(request, s_config);

            public Task<TaskPromptResult> BuildAsync(
                TaskPromptRequest request,
                KyberWeaveConfig config,
                CancellationToken cancellationToken = default) =>
                inner.BuildAsync(request, s_config, cancellationToken);
        }
    }

    /// <summary>The prompt service a test answers, and the requests it was asked for.</summary>
    private sealed class ScriptedPrompts : ITaskPromptServiceFactory, ITaskPromptService
    {
        public List<TaskPromptRequest> Requests { get; } = [];

        public ITaskPromptService ForRepository(string repositoryRoot, KyberWeaveConfig config) => this;

        public Task<ITaskPromptService> ForRepositoryAsync(
            string repositoryRoot,
            KyberWeaveConfig config,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ITaskPromptService>(this);

        public TaskPromptResult Build(TaskPromptRequest request, KyberWeaveConfig config)
        {
            Requests.Add(request);
            return new TaskPromptResult(true, TaskPrompt, "csharp-dev", "medium", "plan", request.Technology, [], null);
        }

        public Task<TaskPromptResult> BuildAsync(
            TaskPromptRequest request,
            KyberWeaveConfig config,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Build(request, config));
    }
}
