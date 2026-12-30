using System.Text.Json.Nodes;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Model;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;

namespace KyberWeave.Core.Squad.Rendering;

/// <summary>
/// Renders canonical Squad source into Claude Code's native subagent and skill file formats.
/// </summary>
/// <remarks>
/// <para>
/// Subagent and skill contract verified against Claude Code documentation
/// (code.claude.com/docs/en/sub-agents and code.claude.com/docs/en/skills) on 2026-08-23, with
/// primary-agent entry-point facts re-verified on 2026-09-25: subagents are stored at
/// <c>.claude/agents/&lt;name&gt;.md</c> (file stem equals the canonical identity — not
/// Copilot's <c>.agent.md</c> double extension) containing Markdown with YAML frontmatter.
/// Required keys are <c>name</c> and <c>description</c>; optional <c>model</c> accepts aliases
/// <c>opus</c> / <c>sonnet</c> / <c>haiku</c> / <c>inherit</c> (or full model ids). Skills are
/// <c>.claude/skills/&lt;name&gt;/SKILL.md</c>.
/// </para>
/// <para>
/// Claude's <c>tools</c> frontmatter key is an allow-list. Omitting it inherits every tool
/// available to subagents — silent permission widening for any canonical <c>deny</c> — so
/// this renderer always emits an explicit list. Only <c>allow</c> grants a tool; <c>ask</c>
/// and <c>deny</c> both withhold. <c>ask</c> is recorded as
/// <see cref="SquadDegradationRecord"/> with code <c>safety-narrowed</c> because Claude's
/// <c>permissionMode</c> is session-wide for the subagent, not per-capability, and setting
/// it would either widen (<c>bypassPermissions</c> / <c>acceptEdits</c> / <c>dontAsk</c>)
/// or override the parent session preference (<c>default</c>). <c>permissionMode</c> is
/// therefore omitted entirely.
/// </para>
/// <para>
/// Base ungoverned tools on every agent: <c>TodoWrite</c>, <c>Skill</c>. MCP server-level
/// wildcards are granted by two rules, not one (ADR 0050). <c>mcp__kw-docs__*</c> is
/// granted whenever <c>filesystem.read</c> is allowed, the pure orchestrator (profile id
/// <c>orchestrator</c>) included: that server carries <c>docs_get_coding_standard_for_technology</c>, and the
/// role that assigns work is the role deciding which standards apply to whom.
/// <c>mcp__codegraph__*</c> and <c>mcp__context7__*</c> keep the orchestrator carve-out,
/// because a role that only routes work has no use for code-graph or library lookups. When
/// <c>delegate: allow</c> and
/// <see cref="SquadAgent.DelegatesTo"/> is non-empty, the allow-list emits
/// <c>Agent(name1, name2, …)</c>; official docs state the parentheses roster is ignored
/// when the definition runs as a nested subagent, so that limitation is recorded as
/// <c>permission-not-expressible</c>.
/// </para>
/// <para>
/// Skills carry <c>name</c>, <c>description</c>, and <c>license: MIT</c>. Multi-line
/// descriptions collapse to a single line. Profile-declared shared identities suppress
/// their skill projections per the native single-projection rule enforced by
/// <c>SquadRendererRegistry</c>.
/// </para>
/// <para>
/// <strong>Primary-agent entry point:</strong> A primary agent with a fallback profile
/// declaring <c>no-primary-agent: skill</c> renders as both a subagent at
/// <c>.claude/agents/&lt;name&gt;.md</c> and an entry-point skill at
/// <c>.claude/skills/&lt;name&gt;/SKILL.md</c>, invoked as <c>/&lt;name&gt;</c> in the main
/// conversation. The subagent file is kept for enforced invocation via <c>claude --agent
/// &lt;name&gt;</c> (the only mode where <c>Agent(roster)</c> and model are enforced). The skill
/// frontmatter contains exactly <c>name</c>, <c>description</c>, and <c>license</c>; its body
/// matches the canonical agent body verbatim, and its resource closure is projected beside it.
/// The skill's description stays in Claude's context, so Claude may auto-load <c>/&lt;name&gt;</c>
/// into the main conversation without the user typing it. Entry-point skill details merge into
/// the single existing <c>permission-not-expressible</c> record, which states that the session's
/// tools, permission mode, MCP servers and model apply to <c>/&lt;name&gt;</c>, and that
/// <c>claude --agent &lt;name&gt;</c> is the enforced alternative. Scope precedence differs:
/// skills resolve personal over project, so a project Squad install and a global one can place
/// <c>/&lt;name&gt;</c> and <c>@agent-&lt;name&gt;</c> at different versions. Under
/// <c>no-primary-agent: omit</c>, no entry-point skill is emitted and the agent's records remain
/// unchanged.
/// </para>
/// <para>
/// <strong>Arbiter hooks (Req 6.1, 25.2):</strong> When the render request carries an
/// enabled <see cref="SquadArbiterWiring"/> under <see cref="SquadDeploymentScope.Project"/>
/// scope, dispatcher agents (non-empty <c>delegates-to</c>) gain frontmatter <c>hooks</c>
/// with <c>PreToolUse</c> and <c>PostToolUse</c> entries matched on <c>^(Agent|Task)$</c>,
/// and guarded implementation specialists (<c>worker</c> / <c>publishing-worker</c> profiles)
/// gain a <c>PreToolUse</c> entry matched on <c>^(Read|Grep|Glob|Bash|PowerShell)$</c>. Each entry runs
/// <c>kyber-weave-arbiter hook --harness claude --caller &lt;agent&gt;</c> with the wiring's
/// timeout. The conductor's entry-point skill carries the same dispatch hooks as its agent.
/// Per-agent hooks make the caller trusted without a new agent field, which
/// <c>agent.schema.json</c> (<c>additionalProperties: false</c>) would refuse. Nothing is
/// rendered when the wiring is null or disabled, or the scope is Global (Req 22.2), so a
/// render without Arbiter is byte-identical to before the field existed. The one exception is
/// the architect shell guard (<c>KW-ARB-SHELL-001</c>): a shell-guarded agent (the <c>architect</c>
/// profile) gains a <c>PreToolUse</c> entry matched on <c>^(Bash|PowerShell)$</c> at Project scope,
/// beside its other hooks, and at Global scope that entry is the only hook its agent file carries.
/// No other agent gets a hook at Global scope.
/// </para>
/// <para>
/// <strong>Arbiter hand-back hooks (Req 21.3):</strong> Every agent named in any
/// dispatcher's <c>delegates-to</c> roster additionally gains a frontmatter
/// <c>PreToolUse</c> entry matched on <c>^SubagentHandback$</c>, running the same
/// <c>kyber-weave-arbiter hook --harness claude --caller &lt;agent&gt;</c> command line
/// with the wiring's timeout, where <c>&lt;agent&gt;</c> is the dispatch target carrying
/// the hook. It sits alongside any dispatch or guard entry the target already has, so a
/// dispatcher that is itself a target keeps both PreToolUse entries, and a guarded worker
/// that is a target keeps its read guard plus the hand-back entry. The hook never denies
/// a hand-back; on a non-allow outcome the Arbiter returns <c>allow</c> with
/// <c>updatedInput</c> so the dispatcher receives the envelope inside the hand-back.
/// </para>
/// </remarks>
public sealed class ClaudeRenderer : SquadHarnessRenderer
{
    /// <summary>
    /// Anchored matchers for Arbiter frontmatter hooks. A matcher containing characters
    /// outside <c>[A-Za-z0-9_-, |]</c> is an unanchored JavaScript regex, so all three
    /// are anchored explicitly.
    /// </summary>
    /// <remarks>
    /// <see cref="HandbackMatcher"/> names a Claude tool, not a regex fragment: since
    /// v2.1.271 a sub-agent returns through <c>SubagentHandback</c>, and the vendor
    /// documents matching a <c>PreToolUse</c> or <c>PostToolUse</c> hook on it and reading
    /// <c>tool_input.message</c> [F1].
    /// </remarks>
    internal const string DispatchMatcher = "^(Agent|Task)$";
    private const string ReadGuardMatcher = "^(Read|Grep|Glob|Bash|PowerShell)$";
    private const string HandbackMatcher = "^SubagentHandback$";

    /// <summary>
    /// The user-level worker guard's matcher: every tool, because it counts a developer dispatch's tool calls
    /// against its budget, and it checks the tools that write a file by path. The guard acts only on a call made
    /// inside a Squad subagent, which Claude marks with <c>agent_id</c> and <c>agent_type</c>.
    /// </summary>
    public const string WorkerGuardMatcher = "*";

    /// <summary>
    /// The user-level matcher for the tool a dispatching agent stops a background agent with. A stopped agent's turn
    /// never ends, so this <c>PostToolUse</c> entry is what closes its dispatch.
    /// </summary>
    public const string StopMatcher = "^TaskStop$";

    /// <summary>
    /// The architect shell guard's matcher (<c>KW-ARB-SHELL-001</c>): the two shell tools a shell-guarded
    /// agent may call, anchored like the others.
    /// </summary>
    private const string ShellGuardMatcher = "^(Bash|PowerShell)$";

    /// <summary>
    /// The MCP wildcard every read-entitled subagent carries, the pure orchestrator included.
    /// </summary>
    private const string UniversalMcpTool = $"mcp__{McpServerNames.Docs}__*";

    /// <summary>
    /// The MCP wildcards that keep the pure-orchestrator carve-out: a role that only routes work
    /// has no use for code-graph or library lookups.
    /// </summary>
    private static readonly string[] OrchestratorExcludedMcpTools =
    [
        "mcp__codegraph__*",
        "mcp__context7__*"
    ];

    /// <summary>
    /// Lowers the semantic capability vocabulary onto Claude Code's built-in tool names,
    /// verified against code.claude.com/docs/en/sub-agents on 2026-08-23. <c>TodoWrite</c> and
    /// <c>Skill</c> are ungoverned. <c>network.publish</c> is absent deliberately: no built-in
    /// publish tool exists. <c>delegate</c> is handled separately so a non-empty
    /// <see cref="SquadAgent.DelegatesTo"/> can emit <c>Agent(roster)</c>.
    /// </summary>
    /// <remarks>
    /// The order is fixed so a rendered agent file is byte-stable regardless of how the profile's
    /// permissions enumerate. <c>Agent</c> is a placeholder: a roster form
    /// <c>Agent(name1, name2, …)</c> occupies the same slot when present.
    /// </remarks>
    private static readonly SquadToolMap Tools = new(
        [
            ("filesystem.read", ["Read"]),
            ("filesystem.search", ["Grep", "Glob"]),
            ("filesystem.write", ["Edit", "Write", "NotebookEdit"]),
            ("process.execute", ["Bash", "PowerShell"]),
            ("network.read", ["WebFetch", "WebSearch"])
        ],
        [
            "TodoWrite",
            "Skill",
            "Read",
            "mcp__codegraph__*",
            $"mcp__{McpServerNames.Docs}__*",
            "mcp__context7__*",
            "Grep",
            "Glob",
            "Edit",
            "Write",
            "NotebookEdit",
            "Bash",
            "PowerShell",
            "WebFetch",
            "WebSearch",
            "Agent"
        ],
        ["TodoWrite", "Skill"]);

    private static readonly SquadYamlEmitter Yaml = new(new SerializerBuilder()
        .WithTypeConverter(new ClaudeToolsFlowSequenceConverter())
        .Build());

    private static readonly SquadHarnessSpec HarnessSpec = new(
        SquadTarget.Claude,
        "Claude",
        ".claude",
        "agents",
        SquadModelPolicy.InheritOmitted);

    public ClaudeRenderer()
        : base(HarnessSpec)
    {
    }

    private protected override void RenderArbiter(SquadHarnessRenderContext context)
    {
        if (context.Scope != SquadDeploymentScope.Global || !context.DispatchHooks)
        {
            return;
        }

        if (context.EnabledArbiter is not { } arbiter)
        {
            // Arbiter off: the dispatch call alone, before and after. The return entry is for a project that turns the
            // Arbiter on in its configuration, so a dispatch the pre-launch check records is also closed.
            SquadRenderedBlockEntry DispatchEntry(string container) => new(
                container,
                new JsonObject
                {
                    ["matcher"] = DispatchMatcher,
                    ["hooks"] = new JsonArray(
                        new JsonObject
                        {
                            ["type"] = "command",
                            ["command"] = ArbiterHookWiring.HookCommandLine(SquadTarget.Claude, context.Scope),
                            ["timeout"] = context.DispatchHookTimeoutSeconds
                        })
                });

            context.Blocks.Add(new SquadRenderedBlock(
                HarnessRegistry.ClaudeToken,
                "settings.json",
                SquadHookBlockFormat.Claude,
                [DispatchEntry("PreToolUse"), DispatchEntry("PostToolUse")]));
            return;
        }

        context.Blocks.Add(new SquadRenderedBlock(
            HarnessRegistry.ClaudeToken,
            "settings.json",
            SquadHookBlockFormat.Claude,
            [
                new SquadRenderedBlockEntry(
                    "PreToolUse",
                    new JsonObject
                    {
                        ["matcher"] = "^(Agent|Task)$",
                        ["hooks"] = new JsonArray(
                            new JsonObject
                            {
                                ["type"] = "command",
                                ["command"] = ArbiterHookWiring.HookCommandLine(SquadTarget.Claude, context.Scope),
                                ["timeout"] = arbiter.HookTimeoutSeconds
                            })
                    }),
                new SquadRenderedBlockEntry(
                    "PreToolUse",
                    new JsonObject
                    {
                        ["matcher"] = HandbackMatcher,
                        ["hooks"] = new JsonArray(
                            new JsonObject
                            {
                                ["type"] = "command",
                                ["command"] = ArbiterHookWiring.HookCommandLine(SquadTarget.Claude, context.Scope),
                                ["timeout"] = arbiter.HookTimeoutSeconds
                            })
                    }),
                new SquadRenderedBlockEntry(
                    "PreToolUse",
                    new JsonObject
                    {
                        ["matcher"] = WorkerGuardMatcher,
                        ["hooks"] = new JsonArray(
                            new JsonObject
                            {
                                ["type"] = "command",
                                ["command"] = ArbiterHookWiring.WorkerGuardCommandLine(SquadTargetCatalog.GetToken(SquadTarget.Claude)),
                                ["timeout"] = arbiter.HookTimeoutSeconds
                            })
                    }),
                new SquadRenderedBlockEntry(
                    "PostToolUse",
                    new JsonObject
                    {
                        ["matcher"] = "^(Agent|Task)$",
                        ["hooks"] = new JsonArray(
                            new JsonObject
                            {
                                ["type"] = "command",
                                ["command"] = ArbiterHookWiring.HookCommandLine(SquadTarget.Claude, context.Scope),
                                ["timeout"] = arbiter.HookTimeoutSeconds
                            })
                    }),
                new SquadRenderedBlockEntry(
                    "PostToolUse",
                    new JsonObject
                    {
                        ["matcher"] = StopMatcher,
                        ["hooks"] = new JsonArray(
                            new JsonObject
                            {
                                ["type"] = "command",
                                ["command"] = ArbiterHookWiring.HookCommandLine(SquadTarget.Claude, context.Scope),
                                ["timeout"] = arbiter.HookTimeoutSeconds
                            })
                    }),
                // Claude Code fires SubagentStop with no matcher. The entry closes a dispatch whose return
                // hook timed out, so its worker does not keep holding its task's files for the rest of the run.
                new SquadRenderedBlockEntry(
                    "SubagentStop",
                    new JsonObject
                    {
                        ["hooks"] = new JsonArray(
                            new JsonObject
                            {
                                ["type"] = "command",
                                ["command"] = ArbiterHookWiring.HookCommandLine(SquadTarget.Claude, context.Scope),
                                ["timeout"] = arbiter.HookTimeoutSeconds
                            })
                    })
            ]));
    }

    private protected override void RenderAgent(SquadHarnessRenderContext context, SquadAgent agent)
    {
        ArbiterPlan arbiter = context.GetOrCreateState(ArbiterPlan.Create);
        context.AddPrincipal(RenderAgentFile(context, agent, arbiter), agent.Resources);

        context.AddEntryPointSkillProjection(
            agent,
            "a subagent",
            () => RenderEntryPointSkill(context, agent, arbiter),
            (fallbackProfile, path, reused) => BuildPrimaryAgentDegradationRecords(
                agent,
                fallbackProfile,
                context.CapabilityProfiles,
                context.CapabilityVocabulary,
                reused,
                reused ? path : ""),
            () => BuildDegradationRecords(agent, context.CapabilityProfiles));
    }

    /// <summary>
    /// The entry-point skill stays registered for the session, so a dispatching primary agent's
    /// skill carries the same dispatch hooks as its subagent file.
    /// </summary>
    private static SquadDeploymentFile RenderEntryPointSkill(
        SquadHarnessRenderContext context,
        SquadAgent agent,
        ArbiterPlan arbiter)
    {
        Dictionary<string, object?>? hooks = BuildArbiterHooks(
            agent,
            context,
            arbiter.Dispatchers,
            arbiter.Guarded,
            arbiter.DispatchTargets,
            arbiter.ShellGuarded);
        return context.RenderSkillDocument(
            agent.Name,
            agent.Description,
            agent.InstructionBody,
            Yaml,
            hooks is null ? null : new Dictionary<string, object?>(StringComparer.Ordinal) { ["hooks"] = hooks });
    }

    private static SquadDeploymentFile RenderAgentFile(
        SquadHarnessRenderContext context,
        SquadAgent agent,
        ArbiterPlan arbiter)
    {
        Dictionary<string, object?> frontmatter = new(StringComparer.Ordinal)
        {
            ["name"] = agent.Name,
            ["description"] = agent.Description
        };

        string? model = context.ResolveModel(agent);
        if (model is not null)
        {
            frontmatter["model"] = model;
        }

        // Always emit tools: omitting the key inherits every subagent tool (widening).
        frontmatter["tools"] = new ClaudeToolsFlowSequence(ResolveTools(agent, context.CapabilityProfiles));

        Dictionary<string, object?>? hooks = BuildArbiterHooks(
            agent,
            context,
            arbiter.Dispatchers,
            arbiter.Guarded,
            arbiter.DispatchTargets,
            arbiter.ShellGuarded);
        if (hooks is not null)
        {
            frontmatter["hooks"] = hooks;
        }

        return context.CreateFile(
            $"{context.AgentsDirectory}/{agent.Name}.md",
            Yaml.Compose(frontmatter, agent.InstructionBody));
    }

    /// <summary>
    /// Builds the Arbiter frontmatter <c>hooks</c> value for one agent, or null when no hook
    /// applies. Dispatchers (non-empty <c>delegates-to</c>) gate their <c>Agent</c>/<c>Task</c>
    /// dispatches pre- and post-call; guarded implementation specialists gate their
    /// planning-path reads pre-call; every agent named in any dispatcher's
    /// <c>delegates-to</c> roster gates its hand-back pre-call on <c>SubagentHandback</c>;
    /// a shell-guarded agent (the architect) gates its <c>Bash</c>/<c>PowerShell</c> calls pre-call
    /// (<c>KW-ARB-SHELL-001</c>).
    /// A dispatcher that is also guarded keeps both the dispatch hooks and the read
    /// guard: the guard applies whenever a guarded agent runs, so the dispatch gate
    /// observing delegations does not cover planning-path reads. The hand-back entry sits alongside whichever dispatch or guard entry
    /// the target already has. Returns null when no wiring is configured. With the Arbiter off only the dispatch
    /// hook is written, for dispatchers, because prompt insertion runs with or without the Arbiter. At Global scope
    /// the shell guard is the only hook rendered: a shell-guarded agent gets that one entry and every other agent gets none.
    /// </summary>
    private static Dictionary<string, object?>? BuildArbiterHooks(
        SquadAgent agent,
        SquadHarnessRenderContext context,
        IReadOnlySet<string> dispatcherAgents,
        IReadOnlySet<string> guardedAgents,
        IReadOnlySet<string> dispatchTargets,
        IReadOnlySet<string> shellGuardedAgents)
    {
        SquadArbiterWiring? arbiter = context.EnabledArbiter;
        SquadDeploymentScope scope = context.Scope;
        if (arbiter is null && !context.DispatchHooks)
        {
            return null;
        }

        int timeoutSeconds = arbiter?.HookTimeoutSeconds ?? context.DispatchHookTimeoutSeconds;
        bool isShellGuarded = shellGuardedAgents.Contains(agent.Name);

        // The command is built only for an entry that will be written. HookCommandLine rejects a name that is not a
        // plain agent name, so building it for an agent that gets no hook would fail a render that needs no hook.
        Dictionary<string, object?> HookEntry(string matcher) => new(StringComparer.Ordinal)
        {
            ["matcher"] = matcher,
            ["hooks"] = new List<object?>
            {
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["type"] = "command",
                    ["command"] = ArbiterHookWiring.HookCommandLine(SquadTarget.Claude, agent.Name, scope),
                    ["timeout"] = timeoutSeconds
                }
            }
        };

        // With the Arbiter off the one hook action left is prompt insertion, which only a dispatcher needs: it runs
        // on the dispatch call, not on the worker's own reads or shell.
        if (arbiter is null)
        {
            return scope == SquadDeploymentScope.Project && dispatcherAgents.Contains(agent.Name)
                ? new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["PreToolUse"] = new List<object?> { HookEntry(DispatchMatcher) },
                    ["PostToolUse"] = new List<object?> { HookEntry(DispatchMatcher) }
                }
                : null;
        }

        if (scope == SquadDeploymentScope.Global)
        {
            return isShellGuarded
                ? new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["PreToolUse"] = new List<object?> { HookEntry(ShellGuardMatcher) }
                }
                : null;
        }

        bool isDispatcher = dispatcherAgents.Contains(agent.Name);
        bool isGuarded = guardedAgents.Contains(agent.Name);
        bool isDispatchTarget = dispatchTargets.Contains(agent.Name);

        if (!isDispatcher && !isGuarded && !isDispatchTarget && !isShellGuarded)
        {
            return null;
        }

        List<object?> preToolUse = [];
        if (isDispatcher)
        {
            preToolUse.Add(HookEntry(DispatchMatcher));
        }

        if (isGuarded)
        {
            preToolUse.Add(HookEntry(ReadGuardMatcher));
        }

        if (isDispatchTarget)
        {
            preToolUse.Add(HookEntry(HandbackMatcher));
        }

        if (isShellGuarded)
        {
            preToolUse.Add(HookEntry(ShellGuardMatcher));
        }

        if (isDispatcher)
        {
            return new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["PreToolUse"] = preToolUse,
                ["PostToolUse"] = new List<object?> { HookEntry(DispatchMatcher) }
            };
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["PreToolUse"] = preToolUse
        };
    }

    /// <summary>
    /// Names the dispatch targets: every agent named in any agent's non-empty
    /// <c>delegates-to</c> roster. The renderer attaches a hand-back hook to each target
    /// that exists as a source agent; roster names with no source agent simply never match.
    /// </summary>
    private static IReadOnlySet<string> DispatchTargets(SquadSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        HashSet<string> targets = new(StringComparer.Ordinal);
        foreach (SquadAgent agent in source.Agents)
        {
            foreach (string target in agent.DelegatesTo)
            {
                targets.Add(target);
            }
        }

        return targets;
    }

    /// <summary>
    /// Lowers a capability profile onto Claude Code's closed tool allow-list. Only
    /// <see cref="SquadPermissionDecision.Allow"/> grants: <c>ask</c> and <c>deny</c> both
    /// withhold, which keeps the lowering non-broadening by construction.
    /// </summary>
    private static IReadOnlyList<string> ResolveTools(
        SquadAgent agent,
        IReadOnlyDictionary<string, SquadCapabilityProfile> capabilityProfiles)
    {
        HashSet<string> granted = Tools.Grant(agent.CapabilityProfile, capabilityProfiles);
        string? agentToolEntry = null;

        // An unresolvable profile grants nothing beyond the ungoverned tools. Falling back
        // to "grant everything" here would turn a source error into silent widening.
        if (capabilityProfiles.TryGetValue(agent.CapabilityProfile, out SquadCapabilityProfile? profile))
        {
            if (profile.Permissions.TryGetValue("delegate", out SquadPermissionDecision delegateDecision) &&
                delegateDecision == SquadPermissionDecision.Allow)
            {
                agentToolEntry = agent.DelegatesTo.Count > 0
                    ? $"Agent({string.Join(", ", agent.DelegatesTo)})"
                    : "Agent";
                granted.Add(agentToolEntry);
            }

            // Two rules, not one (ADR 0050): kw-docs carries docs_get_coding_standard_for_technology, so it
            // reaches every read-entitled agent — the pure orchestrator included, because the
            // role that assigns work is the role deciding which standards apply to whom. The
            // other two servers keep the orchestrator carve-out.
            if (CapabilityDegradations.GrantsUniversalMcpServers(agent.CapabilityProfile, capabilityProfiles))
            {
                granted.Add(UniversalMcpTool);
            }

            if (CapabilityDegradations.GrantsOrchestratorExcludedMcpServers(
                    agent.CapabilityProfile,
                    capabilityProfiles))
            {
                foreach (string mcpTool in OrchestratorExcludedMcpTools)
                {
                    granted.Add(mcpTool);
                }
            }
        }

        List<string> ordered = [];
        foreach (string tool in Tools.Order)
        {
            if (string.Equals(tool, "Agent", StringComparison.Ordinal))
            {
                if (agentToolEntry is not null)
                {
                    ordered.Add(agentToolEntry);
                }

                continue;
            }

            if (granted.Contains(tool))
            {
                ordered.Add(tool);
            }
        }

        return ordered;
    }

    /// <remarks>
    /// When <paramref name="reusedCanonicalSkill"/> is set, <paramref name="reusedCanonicalSkillPath"/>
    /// carries the scope-resolved path of the reused canonical skill:
    /// <c>.claude/skills/&lt;name&gt;/SKILL.md</c> under Project scope, the bare
    /// <c>skills/&lt;name&gt;/SKILL.md</c> under Global scope, where the physical root is already
    /// <c>~/.claude</c>. The record must name the path that was actually emitted; hardcoding the
    /// project-scope literal points the reader at a file that was never written.
    /// </remarks>
    private static IEnumerable<SquadDegradationRecord> BuildPrimaryAgentDegradationRecords(
        SquadAgent agent,
        SquadFallbackProfile fallbackProfile,
        IReadOnlyDictionary<string, SquadCapabilityProfile> capabilityProfiles,
        IReadOnlyList<string> capabilityVocabulary,
        bool reusedCanonicalSkill = false,
        string reusedCanonicalSkillPath = "")
    {
        bool isSkillMode = string.Equals(fallbackProfile.NoPrimaryAgent, "skill", StringComparison.Ordinal);

        if (isSkillMode)
        {
            string entryPointDetails = reusedCanonicalSkill
                ? $"The same-name canonical skill at `{reusedCanonicalSkillPath}` is " +
                  "the entry point and carries the role; no duplicate entry-point skill is " +
                  "emitted, because the canonical skill already occupies that identity."
                : $"Fallback profile '{agent.Fallback}' declares no-primary-agent: skill, so " +
                  $"this agent also renders as an entry-point skill invoked as `/{agent.Name}` " +
                  "in the main conversation.";

            yield return new SquadDegradationRecord(
                HarnessRegistry.ClaudeToken,
                agent.Name,
                agent.Name,
                "role-skill-fallback",
                agent.BodyDigest,
                $"Claude has a real primary-agent primitive only through " +
                $"'claude --agent <name>' or the 'agent' setting; Claude Code enforces " +
                $"tools, Agent(roster) and model only in those modes. {entryPointDetails} " +
                "Where the entry point runs in the main conversation, the primary-agent " +
                "enforcement does not apply. The subagent file is kept.");
        }

        List<string> notExpressibleDetails = [];

        // Primary agents always declare every capability decision in permission-not-expressible,
        // so the entry point and subagent descriptions both state what is not enforced.
        notExpressibleDetails.Add(
            $"Capability decisions ({CapabilityDegradations.DescribeCapabilityDecisions(agent, capabilityProfiles, capabilityVocabulary)}).");

        if (isSkillMode)
        {
            // The entry-point skill runs in the main conversation under session-wide permissions,
            // not under the primary-agent enforcement that `claude --agent` provides.
            notExpressibleDetails.Add(
                $"The session's tools, permission mode, MCP servers and model apply to `/{agent.Name}`.");
        }

        if (capabilityProfiles.TryGetValue(agent.CapabilityProfile, out SquadCapabilityProfile? profile) &&
            profile.Permissions.TryGetValue("delegate", out SquadPermissionDecision delegateDecision) &&
            delegateDecision == SquadPermissionDecision.Allow &&
            agent.DelegatesTo.Count > 0)
        {
            // Official docs state Agent(roster) is ignored when running as a nested subagent,
            // so the roster protection only applies when this agent is the primary via `claude --agent`.
            notExpressibleDetails.Add(
                "Claude Code ignores Agent(roster) parentheses when this definition " +
                "runs as a nested subagent; the permitted delegation roster is not enforced " +
                "for nested Task/Agent spawns. Roster: " +
                string.Join(", ", agent.DelegatesTo) + ".");
        }

        if (string.Equals(
                agent.CapabilityProfile,
                CapabilityDegradations.PureOrchestratorProfile,
                StringComparison.Ordinal) &&
            isSkillMode)
        {
            // Name the set the subagent file actually withholds. kw-docs follows the same
            // read entitlement as the other two, so an orchestrator whose profile denies
            // filesystem.read (or resolves to no profile) loses it as well; a note that always
            // carried the two carve-out servers would describe a grant the subagent file does not
            // make. The narrowing applies to the allow-list only — the entry-point skill inherits
            // session MCP servers, which may differ.
            bool grantsKyberWeave = CapabilityDegradations.GrantsUniversalMcpServers(
                agent.CapabilityProfile,
                capabilityProfiles);
            string withheld = grantsKyberWeave
                ? "no mcp__codegraph__*, mcp__context7__*"
                : $"no mcp__codegraph__*, mcp__context7__*, mcp__{McpServerNames.Docs}__*";
            string reason = grantsKyberWeave
                ? "because a role that only routes work has no use for code-graph or library lookups"
                : "because this agent's capability profile does not allow filesystem.read";

            notExpressibleDetails.Add(
                $"The pure-orchestrator MCP withholding ({withheld}, {reason}) applies to the " +
                "subagent file only, not the entry-point skill.");
        }

        if (isSkillMode)
        {
            notExpressibleDetails.Add(
                $"`claude --agent {agent.Name}` is the enforced alternative where tools, Agent(roster) and model are enforced.");
        }

        if (notExpressibleDetails.Count > 0)
        {
            yield return new SquadDegradationRecord(
                HarnessRegistry.ClaudeToken,
                agent.Name,
                agent.Name,
                "permission-not-expressible",
                agent.BodyDigest,
                string.Join(" ", notExpressibleDetails));
        }

        SquadPermissionDecision executeDecision = profile is not null &&
                                                  profile.Permissions.TryGetValue("process.execute",
                                                      out SquadPermissionDecision exec)
            ? exec
            : SquadPermissionDecision.Deny;
        SquadPermissionDecision writeDecision = profile is not null &&
                                                profile.Permissions.TryGetValue("filesystem.write",
                                                    out SquadPermissionDecision write)
            ? write
            : SquadPermissionDecision.Deny;

        SquadDegradationRecord? notIsolable = CapabilityDegradations.BuildCapabilityNotIsolable(
            HarnessRegistry.ClaudeToken,
            agent.Name,
            agent.Name,
            agent.BodyDigest,
            executeDecision,
            writeDecision,
            ["Bash", "PowerShell"],
            ["Edit", "NotebookEdit", "Write"]);

        if (notIsolable is not null)
        {
            yield return notIsolable;
        }
    }

    private static IEnumerable<SquadDegradationRecord> BuildDegradationRecords(
        SquadAgent agent,
        IReadOnlyDictionary<string, SquadCapabilityProfile> capabilityProfiles)
    {
        if (!capabilityProfiles.TryGetValue(agent.CapabilityProfile, out SquadCapabilityProfile? profile))
        {
            yield break;
        }

        // 'deny' needs no record: the rendered allow-list withholds the tool. Only 'ask'
        // loses meaning — Claude has no per-capability confirmation gate on subagents.
        List<string> narrowed = profile.Permissions
            .Where(pair => pair.Value == SquadPermissionDecision.Ask)
            .Select(pair => pair.Key)
            .OrderBy(capability => capability, StringComparer.Ordinal)
            .ToList();

        if (narrowed.Count > 0)
        {
            yield return new SquadDegradationRecord(
                HarnessRegistry.ClaudeToken,
                agent.Name,
                agent.Name,
                "safety-narrowed",
                agent.BodyDigest,
                $"Capability profile '{agent.CapabilityProfile}' requires 'ask' for " +
                $"{string.Join(", ", narrowed)}. Claude Code's tool allow-list is binary " +
                "and permissionMode is session-wide for the subagent, so these narrow to " +
                "'deny' and the corresponding tools are withheld from the agent's 'tools' list.");
        }

        List<string> notExpressibleDetails = [];

        if (profile.Permissions.TryGetValue("network.publish", out SquadPermissionDecision publishDecision) &&
            publishDecision == SquadPermissionDecision.Allow)
        {
            notExpressibleDetails.Add(
                "Capability 'network.publish' is allowed but no built-in Claude Code tool exists to express it.");
        }

        // Parentheses roster applies for `claude --agent` main-thread use; official docs
        // (2026-08-23) state it is ignored when the same file runs as a nested subagent.
        if (profile.Permissions.TryGetValue("delegate", out SquadPermissionDecision delegateDecision) &&
            delegateDecision == SquadPermissionDecision.Allow &&
            agent.DelegatesTo.Count > 0)
        {
            notExpressibleDetails.Add(
                "Claude Code ignores Agent(roster) parentheses when this definition " +
                "runs as a nested subagent; the permitted delegation roster is not enforced " +
                "for nested Task/Agent spawns. Roster: " +
                string.Join(", ", agent.DelegatesTo) + ".");
        }

        if (notExpressibleDetails.Count > 0)
        {
            yield return new SquadDegradationRecord(
                HarnessRegistry.ClaudeToken,
                agent.Name,
                agent.Name,
                "permission-not-expressible",
                agent.BodyDigest,
                string.Join(" ", notExpressibleDetails));
        }

        SquadPermissionDecision executeDecision =
            profile.Permissions.TryGetValue("process.execute", out SquadPermissionDecision exec)
                ? exec
                : SquadPermissionDecision.Deny;
        SquadPermissionDecision writeDecision =
            profile.Permissions.TryGetValue("filesystem.write", out SquadPermissionDecision write)
                ? write
                : SquadPermissionDecision.Deny;

        SquadDegradationRecord? notIsolable = CapabilityDegradations.BuildCapabilityNotIsolable(
            HarnessRegistry.ClaudeToken,
            agent.Name,
            agent.Name,
            agent.BodyDigest,
            executeDecision,
            writeDecision,
            ["Bash", "PowerShell"],
            ["Edit", "NotebookEdit", "Write"]);

        if (notIsolable is not null)
        {
            yield return notIsolable;
        }
    }

    /// <summary>
    /// The agents each Arbiter hook attaches to. The dispatch, read-guard and
    /// hand-back sets take effect at Project scope only; the shell-guarded set also takes effect at Global scope.
    /// With the Arbiter off, only the dispatcher set is filled, because the dispatch hook still installs to insert
    /// each worker's prompt.
    /// </summary>
    private sealed record ArbiterPlan(
        IReadOnlySet<string> Dispatchers,
        IReadOnlySet<string> Guarded,
        IReadOnlySet<string> DispatchTargets,
        IReadOnlySet<string> ShellGuarded)
    {
        public static ArbiterPlan Create(SquadHarnessRenderContext context) =>
            context.EnabledArbiter is null
                ? new ArbiterPlan(
                    context.DispatchHooks
                        ? ArbiterHookWiring.Dispatchers(context.Source)
                        : new HashSet<string>(StringComparer.Ordinal),
                    new HashSet<string>(StringComparer.Ordinal),
                    new HashSet<string>(StringComparer.Ordinal),
                    new HashSet<string>(StringComparer.Ordinal))
                : new ArbiterPlan(
                    ArbiterHookWiring.Dispatchers(context.Source),
                    ArbiterHookWiring.GuardedAgents(context.Source),
                    ClaudeRenderer.DispatchTargets(context.Source),
                    ArbiterHookWiring.ShellGuardedAgents(context.Source));
    }

    /// <summary>
    /// Strongly-typed sequence wrapper to direct YamlDotNet serialization through
    /// <see cref="ClaudeToolsFlowSequenceConverter"/>.
    /// </summary>
    private sealed class ClaudeToolsFlowSequence(IEnumerable<string> tools) : List<string>(tools);

    /// <summary>
    /// Serializes Claude agent tools as an inline YAML flow sequence. Entries containing
    /// <c>(</c> or <c>*</c> emit as single-quoted scalars so YamlDotNet / consumers do not
    /// misparse MCP wildcards or <c>Agent(roster)</c> forms.
    /// </summary>
    private sealed class ClaudeToolsFlowSequenceConverter : IYamlTypeConverter
    {
        public bool Accepts(Type type)
        {
            return type == typeof(ClaudeToolsFlowSequence);
        }

        public object ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
        {
            throw new NotSupportedException("Deserialization of ClaudeToolsFlowSequence is not supported.");
        }

        public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer)
        {
            if (value is not ClaudeToolsFlowSequence tools)
            {
                return;
            }

            emitter.Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, true, SequenceStyle.Flow));
            foreach (string tool in tools)
            {
                bool needsQuoting = tool.Contains('(', StringComparison.Ordinal) ||
                                    tool.Contains('*', StringComparison.Ordinal);

                emitter.Emit(new Scalar(
                    AnchorName.Empty,
                    TagName.Empty,
                    tool,
                    needsQuoting ? ScalarStyle.SingleQuoted : ScalarStyle.Plain,
                    true,
                    true));
            }

            emitter.Emit(new SequenceEnd());
        }
    }
}
