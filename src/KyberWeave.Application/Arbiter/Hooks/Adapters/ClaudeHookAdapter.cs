using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Arbiter.ModelTargets;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Arbiter.Hooks.Adapters;

/// <summary>
/// The Claude Code hook dialect ([F1] of the task packet): <c>PreToolUse</c> on
/// <c>Agent</c> (alias <c>Task</c>) for dispatch gating, the planning-path Read guard
/// on <c>Read</c>/<c>Grep</c>/<c>Glob</c>/<c>Bash</c> for implementation specialists,
/// <c>PostToolUse</c> on <c>Agent</c> for return events, <c>PostToolUse</c> on <c>TaskStop</c> to close a stopped
/// background agent's dispatch, and <c>PreToolUse</c> on
/// <c>SubagentHandback</c> for background-dispatch returns (Q15 decision, option (a)), and the
/// architect shell guard (<c>KW-ARB-SHELL-001</c>) on <c>Bash</c>/<c>PowerShell</c>.
/// </summary>
/// <remarks>
/// The architect's shell calls are checked against its documented command list before they run,
/// by <see cref="ArchitectShellGuard"/>. This adapter does not check other callers' shell calls
/// with it; for an implementation specialist, a shell call still reaches the planning-path Read
/// guard, which is unchanged, and any other caller's shell call passes through. The payload's <c>agent_type</c> outranks the rendered <c>--caller</c>. An
/// <c>Agent</c> input without <c>subagent_type</c> is not a dispatch and passes through
/// before configuration loads. <c>updatedInput</c> replaces the entire input, so the
/// strip path copies every <c>tool_input</c> field and only rewrites <c>prompt</c>.
/// Background launches (<c>status: async_launched</c>) record the
/// dispatch with the engine, which saves it in the Arbiter's state, and write nothing. A hand-back is keyed
/// by the payload's <c>agent_id</c>, joined to its dispatch through that saved record, and
/// carries <c>tool_input.message</c> as the output; it is never denied, so a
/// non-allow outcome returns <c>allow</c> with the envelope or note appended to
/// <c>message</c> after one blank line.
/// A foreground dispatch can deliver its report the same way: the hand-back arrives first with the report, and the
/// completed <c>PostToolUse</c> then carries only a delivery notice (<see cref="ClaudeDeliveryWrapper"/>). The
/// unpaired hand-back keeps its report in the Arbiter's store, and the completed post takes it and decides it with
/// its own prompt and target; a notice is never recorded as a return. When the post comes first it follows the
/// dispatch, so the later hand-back, or the stop event's <c>last_assistant_message</c>, pairs with its pre.
/// </remarks>
public sealed class ClaudeHookAdapter : IHarnessHookAdapter
{
    /// <summary>The harness token this adapter serves.</summary>
    public const string Token = HarnessRegistry.ClaudeToken;

    /// <summary>
    /// The sub-agents documentation the model-override declaration was read from. The aliases are
    /// checked against this page, not against the code that lists them.
    /// </summary>
    private const string SubAgentsDocs = "https://code.claude.com/docs/en/sub-agents";

    /// <inheritdoc/>
    /// <remarks>
    /// Claude sub-agents take the model in the <c>model</c> field and accept four aliases.
    /// </remarks>
    public ModelOverrideCapability ModelOverride { get; } = new(
        true,
        "model",
        new HashSet<string>(StringComparer.Ordinal) { "sonnet", "opus", "haiku", "fable" },
        SubAgentsDocs);

    private readonly IHookDecisionEngine _engine;

    /// <summary>
    /// A test seam: when set, writing the delivered model throws this exception, so the fallback to a
    /// strip-only allow can be exercised. Never set in production.
    /// </summary>
    internal Exception? ModelWriteFault { get; set; }

    /// <summary>Creates an adapter over the hook decision engine.</summary>
    public ClaudeHookAdapter(IHookDecisionEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
    }

    /// <inheritdoc/>
    public string HarnessToken => Token;

    /// <inheritdoc/>
    public bool IsPassThrough(JsonElement payload, string? renderedCaller)
    {
        string? eventName = GetString(payload, "hook_event_name");
        string? tool = GetString(payload, "tool_name");

        if (string.Equals(eventName, "PostToolUse", StringComparison.Ordinal))
        {
            return !IsDispatchTool(tool) && !IsStopTool(tool);
        }

        if (!string.Equals(eventName, "PreToolUse", StringComparison.Ordinal))
        {
            // Unknown or missing event names are malformed, not pass-through: Handle
            // fails them closed.
            return false;
        }

        if (IsDispatchTool(tool))
        {
            return string.IsNullOrWhiteSpace(SubagentTypeOf(payload));
        }

        if (IsHandbackTool(tool))
        {
            return false;
        }

        if (IsShellTool(tool) && ArchitectShellGuard.IsShellGuarded(ResolveCaller(payload, renderedCaller)))
        {
            return false;
        }

        if (IsReadTool(tool))
        {
            return !ReadGuard.IsImplementationSpecialist(ResolveCaller(payload, renderedCaller));
        }

        return true;
    }

    /// <inheritdoc/>
    public HookCoverageQuery? CoverageQuery(JsonElement payload)
    {
        string? eventName = GetString(payload, "hook_event_name");
        string? tool = GetString(payload, "tool_name");
        if (eventName is null || tool is null || DispatchPhase(eventName, tool) is null)
        {
            return null;
        }

        return new HookCoverageQuery(GetString(payload, "agent_type"), eventName, tool);
    }

    /// <inheritdoc/>
    public DispatchClaimKey? ClaimKey(JsonElement payload)
    {
        string? phase = DispatchPhase(GetString(payload, "hook_event_name"), GetString(payload, "tool_name"));
        string? toolUseId = GetString(payload, "tool_use_id");
        return phase is null || string.IsNullOrWhiteSpace(toolUseId) || toolUseId.Length > DispatchClaimKey.MaxClaimableIdLength
            ? null
            : new DispatchClaimKey(toolUseId, phase);
    }

    /// <inheritdoc/>
    public async Task<string> HandleAsync(
        JsonElement payload,
        string rawJson,
        string? renderedCaller,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(context);
        _ = rawJson;

        string? eventName = GetString(payload, "hook_event_name");
        string? tool = GetString(payload, "tool_name");
        string caller = ResolveCaller(payload, renderedCaller) ?? "unidentified";

        if (string.Equals(eventName, "SubagentStop", StringComparison.Ordinal))
        {
            await HandleSubagentStopAsync(payload, config, context, cancellationToken).ConfigureAwait(false);
            return string.Empty;
        }

        if (string.Equals(eventName, "PreToolUse", StringComparison.Ordinal))
        {
            return await HandlePreAsync(payload, tool, caller, config, context, cancellationToken)
                .ConfigureAwait(false);
        }

        if (string.Equals(eventName, "PostToolUse", StringComparison.Ordinal))
        {
            return await HandlePostAsync(payload, tool, caller, config, context, cancellationToken)
                .ConfigureAwait(false);
        }

        throw new InvalidOperationException(
            $"Malformed Claude hook event: unknown hook_event_name '{eventName ?? "<missing>"}'.");
    }

    /// <summary>
    /// The end of a sub-agent's turn: the agent's work is over, so one dispatch it left open is closed when its
    /// return hook never reached the ledger. Writes nothing to the harness.
    /// </summary>
    /// <remarks>
    /// Before that, the event's <c>last_assistant_message</c> stands in for a report that never came through a
    /// hand-back (D8 (d)). A dispatch the Arbiter follows with no return recorded yet is decided with it. An agent it
    /// does not follow keeps the message for the completed dispatch event, unless a hand-back already kept the report.
    /// This runs first so the recovery below does not close a dispatch whose report is about to be recorded.
    /// </remarks>
    private async Task HandleSubagentStopAsync(
        JsonElement payload,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken)
    {
        await RecordLastAssistantMessageAsync(payload, config, context, cancellationToken).ConfigureAwait(false);
        if (_engine is not ILostReturnRecovery recovery)
        {
            return;
        }

        string? agent = GetString(payload, "agent_type") ?? GetString(payload, "agent_name");
        await recovery.RecoverLostReturnAsync(
            Token,
            GetString(payload, "session_id"),
            string.IsNullOrWhiteSpace(agent) ? [] : [agent],
            context,
            GetString(payload, "agent_id"),
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A background agent the dispatching agent stopped with <c>TaskStop</c>: its turn never ends, so no
    /// <c>SubagentStop</c> or hand-back arrives, and its dispatch would hold its task's files for the whole
    /// unreturned horizon. The stopped task's id is the agent's id, so a followed agent's own dispatch is closed with
    /// a recovered row. A task the Arbiter does not follow, such as a background shell, is left alone.
    /// </summary>
    private async Task HandleTaskStopAsync(
        JsonElement payload,
        HookContext context,
        CancellationToken cancellationToken)
    {
        string? sessionId = GetString(payload, "session_id");
        JsonElement input = payload.TryGetProperty("tool_input", out JsonElement found) ? found : default;
        string? taskId = GetString(input, "task_id") ?? GetString(input, "shell_id");
        if (_engine is not ILostReturnRecovery recovery
            || _engine is not IBackgroundDispatchEngine background
            || string.IsNullOrWhiteSpace(sessionId)
            || string.IsNullOrWhiteSpace(taskId)
            || background.FindBackgroundDispatch(sessionId, taskId, context) is not { } followed)
        {
            return;
        }

        string? target = followed.Dispatch.Target;
        await recovery.RecoverLostReturnAsync(
            Token,
            sessionId,
            string.IsNullOrWhiteSpace(target) ? [] : [target],
            context,
            taskId,
            StopTool,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Uses a stop event's <c>last_assistant_message</c> as the agent's report when no hand-back delivered one. A
    /// delivery notice is never used: it holds no report.
    /// </summary>
    private async Task RecordLastAssistantMessageAsync(
        JsonElement payload,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken)
    {
        string? sessionId = GetString(payload, "session_id");
        string? agentId = GetString(payload, "agent_id");
        string? message = GetString(payload, "last_assistant_message");
        if (_engine is not IBackgroundDispatchEngine background
            || string.IsNullOrWhiteSpace(sessionId)
            || string.IsNullOrWhiteSpace(agentId)
            || string.IsNullOrWhiteSpace(message)
            || ClaudeDeliveryWrapper.IsWrapper(message))
        {
            return;
        }

        if (background.FindBackgroundDispatch(sessionId, agentId, context) is { } saved)
        {
            // A recorded return came through the hand-back, which is the report itself; the stop message adds nothing.
            if (saved.LastResponseDigest is null)
            {
                _ = await background.DecideBackgroundReturnAsync(
                    Token, sessionId, agentId, message, config, context, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        // A hand-back's kept report outranks the stop message, so it is put back when there is one.
        string? kept = background.TakeUnpairedReturn(sessionId, agentId, context);
        background.KeepUnpairedReturn(sessionId, agentId, kept ?? message, context);
    }

    /// <summary>Resolves the caller: the payload's <c>agent_type</c> outranks <c>--caller</c>.</summary>
    internal static string? ResolveCaller(JsonElement payload, string? renderedCaller)
    {
        string? harnessCaller = GetString(payload, "agent_type");
        if (!string.IsNullOrWhiteSpace(harnessCaller))
        {
            return harnessCaller;
        }

        return string.IsNullOrWhiteSpace(renderedCaller) ? null : renderedCaller;
    }

    /// <inheritdoc/>
    public string? RenderPromptInsertion(JsonElement payload, string? renderedCaller, HookContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = renderedCaller;

        if (!string.Equals(GetString(payload, "hook_event_name"), "PreToolUse", StringComparison.Ordinal)
            || !IsDispatchTool(GetString(payload, "tool_name")))
        {
            return null;
        }

        JsonElement toolInput = RequireToolInput(payload);
        string prompt = GetString(toolInput, "prompt") ?? string.Empty;
        DispatchInsertion insertion = DispatchPromptInsertion.Expand(prompt, context, GetString(toolInput, "subagent_type"));
        return insertion.Kind switch
        {
            DispatchInsertionKind.Inserted => RenderPreAllowPrompt(toolInput, insertion.Text),
            DispatchInsertionKind.Stopped => RenderPreDeny(insertion.StopReason),
            _ => null,
        };
    }

    private async Task<string> HandlePreAsync(
        JsonElement payload,
        string? tool,
        string caller,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken)
    {
        if (IsDispatchTool(tool))
        {
            JsonElement toolInput = RequireToolInput(payload);
            string? target = GetString(toolInput, "subagent_type");
            if (string.IsNullOrWhiteSpace(target))
            {
                throw new InvalidOperationException(
                    "Malformed Claude hook event: Agent input carries no subagent_type.");
            }

            string prompt = GetString(toolInput, "prompt")
                ?? throw new InvalidOperationException(
                    "Malformed Claude hook event: Agent input carries no prompt.");
            string? dispatchModel = GetString(toolInput, "model");
            // The model write happens inside the decision when the engine asks for it, so the decision records
            // delivered only for a write that held. An engine that never asks gets the write at render time.
            PendingModelWrite pending = new();
            HookContext decisionContext = context with
            {
                ConfirmModelWrite = token =>
                {
                    pending.Input ??= ModelInputOf(toolInput, prompt);
                    pending.Written = WriteModel(pending.Input, token, context);
                    return pending.Written.Value;
                },
            };
            HookOutcome outcome = await DecidePreAsync(
                payload, caller, target, prompt, config, decisionContext, dispatchModel, cancellationToken)
                .ConfigureAwait(false);

            // The rules judge the short dispatch first; the prompt is inserted only for a dispatch they allowed.
            DispatchInsertion insertion = DispatchPromptInsertion.Expand(prompt, context, target);
            if (outcome.Kind == HookOutcomeKind.Deny)
            {
                return RenderPreDeny(
                    outcome.Reason ?? throw new InvalidOperationException(
                        "Hook engine denied without a reason."));
            }

            // A prompt that cannot be built stops the dispatch: no worker starts with only a task id.
            if (insertion.Kind == DispatchInsertionKind.Stopped)
            {
                return RenderPreDeny(insertion.StopReason);
            }

            bool inserted = insertion.Kind == DispatchInsertionKind.Inserted;
            string sentPrompt = inserted ? insertion.Text : prompt;
            return outcome.Kind switch
            {
                HookOutcomeKind.PassThrough => inserted
                    ? RenderPreAllowPrompt(toolInput, sentPrompt)
                    : string.Empty,
                HookOutcomeKind.Allow when outcome.ModelToken is not null => RenderPreAllowModel(
                    ModelInputOf(pending.Input, toolInput, sentPrompt, inserted), outcome.ModelToken, pending.Written, context),
                // A write the engine asked for that did not hold falls back to today's model allow: the header is
                // stripped for every target, as the model path always did for a token it was asked to write. The
                // prompt inserted for the allowed dispatch still replaces it.
                HookOutcomeKind.Allow when pending.Written is false => RenderPreAllow(
                    ModelInputOf(pending.Input, toolInput, sentPrompt, inserted), _ => { }),
                HookOutcomeKind.Allow => inserted
                    ? RenderPreAllowPrompt(toolInput, sentPrompt)
                    : ReadGuard.IsImplementationSpecialist(target)
                        ? RenderPreAllowStrip(toolInput, sentPrompt)
                        : string.Empty,
                HookOutcomeKind.AllowWithRewrite => RenderPreAllowRaw(
                    outcome.RewrittenInputJson ?? throw new InvalidOperationException(
                        "Hook engine returned allow-with-rewrite without rewritten input."),
                    inserted ? sentPrompt : null),
                HookOutcomeKind.AllowWithNote => RenderPreAllowNote(
                    toolInput,
                    sentPrompt,
                    inserted,
                    outcome.Reason ?? throw new InvalidOperationException(
                        "Hook engine allowed with a note but wrote none.")),
                HookOutcomeKind.Deny => RenderPreDeny(
                    outcome.Reason ?? throw new InvalidOperationException(
                        "Hook engine denied without a reason.")),
                _ => throw new InvalidOperationException(
                    $"Hook engine returned post-dispatch outcome '{outcome.Kind}' for a pre-dispatch event."),
            };
        }

        if (ShellGuardDenial(payload, tool, caller, config, context) is { } shellDenial)
        {
            return shellDenial;
        }

        if (IsReadTool(tool) && tool is not null)
        {
            JsonElement toolInput = RequireToolInput(payload);
            IReadOnlyList<string> dirs = ReadGuard.ProtectedDirectories(config);
            (string root, IReadOnlyList<string> roots) = GuardRoots(payload, context);
            ReadGuardResult verdict = ReadGuard.Check(tool, toolInput, root, dirs, roots);
            return verdict.Allowed
                ? string.Empty
                : RenderPreDeny(verdict.Reason ?? "Denied by the Read guard (Req 25.2, Req 25.4).");
        }

        if (IsHandbackTool(tool))
        {
            return await HandleHandbackAsync(payload, caller, config, context, cancellationToken).ConfigureAwait(false);
        }

        return string.Empty;
    }

    private async Task<string> HandlePostAsync(
        JsonElement payload,
        string? tool,
        string caller,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken)
    {
        if (IsStopTool(tool))
        {
            await HandleTaskStopAsync(payload, context, cancellationToken).ConfigureAwait(false);
            return string.Empty;
        }

        if (!IsDispatchTool(tool))
        {
            return string.Empty;
        }

        if (!payload.TryGetProperty("tool_response", out JsonElement response)
            || response.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException(
                "Malformed Claude hook event: PostToolUse on Agent carries no tool_response.");
        }

        string? status = GetString(response, "status");
        if (string.Equals(status, "async_launched", StringComparison.Ordinal))
        {
            TrackAsyncLaunch(payload, response, caller, context);
            return string.Empty;
        }

        if (!string.Equals(status, "completed", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Malformed Claude hook event: unknown PostToolUse status '{status ?? "<missing>"}'.");
        }

        ReturnKey? key = _engine is IBackgroundDispatchEngine engine
            && GetString(payload, "session_id") is { } completedSession
            && !string.IsNullOrWhiteSpace(completedSession)
            && GetString(response, "agentId") is { } completedAgentId
            && !string.IsNullOrWhiteSpace(completedAgentId)
                ? new ReturnKey(engine, completedSession, completedAgentId)
                : null;
        BackgroundDispatchRecord? saved = key?.Engine.FindBackgroundDispatch(key.SessionId, key.AgentId, context);
        if (saved?.LastResponseDigest is not null)
        {
            // A hand-back already stored this return. The completed post is the same turn seen again.
            return string.Empty;
        }

        string? target = null;
        string prompt = string.Empty;
        if (payload.TryGetProperty("tool_input", out JsonElement toolInput)
            && toolInput.ValueKind == JsonValueKind.Object)
        {
            target = GetString(toolInput, "subagent_type");
            // The return classifies to its dispatch's trigger family, so the
            // original prompt rides along best effort; without it the engine
            // classifies from caller and target alone.
            prompt = GetString(toolInput, "prompt") ?? string.Empty;
        }

        // Taking the kept report removes it either way: a post that carries its own report has no use for it.
        string? kept = key?.Engine.TakeUnpairedReturn(key.SessionId, key.AgentId, context);
        string output = response.GetRawText();
        if (ClaudeDeliveryWrapper.IsWrapper(ReviewSeatRecorder.ReplyText(output)))
        {
            if (kept is null)
            {
                return HandleWrapperWithoutReport(payload, caller, target, prompt, key, saved, context);
            }

            output = kept;
        }

        // A saved launch with no return stored yet records this turn against that pre, so a repeat of the same text
        // is not a second row.
        HookOutcome outcome = saved is not null && key is not null
            ? await key.Engine.DecideBackgroundReturnAsync(
                Token, key.SessionId, key.AgentId, output, config, context, cancellationToken).ConfigureAwait(false)
            : await DecidePostAsync(payload, caller, target, prompt, output, config, context, cancellationToken)
                .ConfigureAwait(false);
        return RenderPostOutcome(outcome);
    }

    /// <summary>Records a background agent's launch against the Arbiter's own state so the return pairs with its pre.</summary>
    private void TrackAsyncLaunch(JsonElement payload, JsonElement response, string caller, HookContext context)
    {
        string? toolUseId = GetString(payload, "tool_use_id");
        string? agentId = GetString(response, "agentId");
        string? sessionId = GetString(payload, "session_id");
        if (_engine is not IBackgroundDispatchEngine background)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(agentId) || string.IsNullOrWhiteSpace(sessionId))
        {
            context.Log.WriteLine(
                $"Arbiter: background launch of agent '{agentId ?? "(none)"}' in session '{sessionId ?? "(none)"}' " +
                "is not recorded; a launch needs both an agent id and a session id.");
            return;
        }

        // The engine saves the dispatch in the Arbiter's own state: each hook event is a separate process,
        // so nothing here may keep it in memory.
        background.TrackBackgroundDispatch(
            new BackgroundDispatch(
                Token,
                sessionId,
                agentId,
                caller,
                SubagentTypeOf(payload),
                PromptOf(payload),
                toolUseId),
            context);
    }

    /// <summary>Renders a post-dispatch decision as the harness's answer text.</summary>
    private static string RenderPostOutcome(HookOutcome outcome) =>
        outcome.Kind switch
        {
            HookOutcomeKind.PassThrough => string.Empty,
            HookOutcomeKind.Allow => string.Empty,
            HookOutcomeKind.Deny => RenderPostBlock(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason.")),
            HookOutcomeKind.PostBlock => RenderPostBlock(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine blocked without a reason.")),
            HookOutcomeKind.PostAnnotation => RenderPostAnnotation(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine annotated without a note.")),
            HookOutcomeKind.AllowWithNote => RenderPostAnnotation(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine allowed with a note but wrote none.")),
            _ => throw new InvalidOperationException(
                $"Hook engine returned pre-dispatch outcome '{outcome.Kind}' for a post-dispatch event."),
        };

    /// <summary>
    /// A completed dispatch whose result is only Claude Code's delivery notice, with no report kept for its agent yet.
    /// Nothing is recorded: the notice is not the report. The dispatch is followed instead, so the hand-back or stop
    /// event that brings the report later is decided with this dispatch's prompt and target and pairs with its pre.
    /// </summary>
    private static string HandleWrapperWithoutReport(
        JsonElement payload,
        string caller,
        string? target,
        string prompt,
        ReturnKey? key,
        BackgroundDispatchRecord? saved,
        HookContext context)
    {
        context.Log.WriteLine(
            $"Arbiter: the completed return of agent '{OneLine(key?.AgentId ?? "(none)")}' in session " +
            $"'{OneLine(key?.SessionId ?? "(none)")}' carries only the delivery notice and no report is kept for it; " +
            "nothing is recorded until the report arrives.");
        if (key is not null && saved is null)
        {
            key.Engine.TrackBackgroundDispatch(
                new BackgroundDispatch(Token, key.SessionId, key.AgentId, caller, target, prompt, GetString(payload, "tool_use_id")),
                context);
        }

        return string.Empty;
    }

    /// <summary>The engine that follows returns across hook processes, with the session and agent a return is keyed by.</summary>
    private sealed record ReturnKey(IBackgroundDispatchEngine Engine, string SessionId, string AgentId);

    /// <summary>
    /// Handles a background-dispatch return through <c>PreToolUse</c> on
    /// <c>SubagentHandback</c>: records it under the payload's <c>agent_id</c>,
    /// joined to its saved dispatch, runs the
    /// post-dispatch rules over <c>tool_input.message</c>, and delivers a non-allow
    /// outcome as <c>allow</c> with the complete input (the envelope or note
    /// appended to <c>message</c> after one blank line). The hand-back is never
    /// denied: a return with no join is recorded unpaired and allowed.
    /// </summary>
    /// <remarks>
    /// A followed dispatch is evaluated by <see cref="IBackgroundDispatchEngine.DecideBackgroundReturnAsync"/> with the
    /// dispatch's own caller, target and prompt, as a foreground return is. An agent with no saved record is
    /// evaluated through the same contextual path with the returning agent as both caller and target and an empty
    /// prompt, and its row carries no <c>pre-id</c>. A plain <see cref="IHookDecisionEngine"/> falls back to the
    /// context-free overload. The pending note is not taken here: it already rides in the hand-back message.
    /// </remarks>
    private async Task<string> HandleHandbackAsync(
        JsonElement payload,
        string caller,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken)
    {
        JsonElement toolInput = RequireToolInput(payload);
        string? agentId = GetString(payload, "agent_id");
        if (string.IsNullOrWhiteSpace(agentId))
        {
            throw new InvalidOperationException(
                "Malformed Claude hook event: SubagentHandback carries no agent_id.");
        }

        string? message = GetString(toolInput, "message");
        if (message is null)
        {
            throw new InvalidOperationException(
                "Malformed Claude hook event: SubagentHandback input carries no message.");
        }

        string? sessionId = GetString(payload, "session_id");
        HookOutcome outcome;
        if (_engine is IBackgroundDispatchEngine background
            && !string.IsNullOrWhiteSpace(sessionId)
            && background.FindBackgroundDispatch(sessionId, agentId, context) is not null)
        {
            // The saved record carries the dispatch's caller, target and prompt, so the return is judged as a
            // foreground return of that dispatch would be, and pairs with its pre event.
            outcome = await background.DecideBackgroundReturnAsync(
                Token, sessionId, agentId, message, config, context, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await context.Log.WriteLineAsync(
                $"Arbiter: no followed background dispatch for agent '{agentId}' in session '{sessionId ?? "(none)"}'; " +
                "its return is recorded unpaired.").ConfigureAwait(false);

            // A foreground dispatch's report arrives here, and its completed event later carries only the delivery
            // notice. The report is kept so that event can record it with the dispatch's own prompt and target.
            if (_engine is IBackgroundDispatchEngine keeper
                && !string.IsNullOrWhiteSpace(sessionId)
                && !ClaudeDeliveryWrapper.IsWrapper(message))
            {
                keeper.KeepUnpairedReturn(sessionId, agentId, message, context);
            }

            outcome = await DecidePostAsync(
                payload, caller, caller, string.Empty, message, config, context, cancellationToken).ConfigureAwait(false);
        }

        return outcome.Kind switch
        {
            HookOutcomeKind.PassThrough => string.Empty,
            HookOutcomeKind.Allow => string.Empty,
            HookOutcomeKind.Deny => RenderHandbackAllow(
                toolInput,
                message,
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason.")),
            HookOutcomeKind.PostBlock => RenderHandbackAllow(
                toolInput,
                message,
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine blocked without a reason.")),
            HookOutcomeKind.PostAnnotation => RenderHandbackAllow(
                toolInput,
                message,
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine annotated without a note.")),
            HookOutcomeKind.AllowWithNote => RenderHandbackAllow(
                toolInput,
                message,
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine allowed with a note but wrote none.")),
            _ => throw new InvalidOperationException(
                $"Hook engine returned pre-dispatch outcome '{outcome.Kind}' for a post-dispatch event."),
        };
    }

    private async Task<HookOutcome> DecidePreAsync(
        JsonElement payload,
        string caller,
        string? target,
        string prompt,
        KyberWeaveConfig config,
        HookContext context,
        string? dispatchModel,
        CancellationToken cancellationToken)
    {
        if (_engine is IContextualHookDecisionEngine contextual)
        {
            return await contextual.DecidePreDispatchAsync(
                Token, caller, target, prompt, config, context,
                GetString(payload, "tool_use_id"), GetString(payload, "session_id"), dispatchModel,
                cancellationToken).ConfigureAwait(false);
        }

        return await _engine.DecidePreDispatchAsync(
            caller, target, prompt, config, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HookOutcome> DecidePostAsync(
        JsonElement payload,
        string caller,
        string? target,
        string prompt,
        string toolOutput,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken)
    {
        if (_engine is IContextualHookDecisionEngine contextual)
        {
            return await contextual.DecidePostDispatchAsync(
                Token, caller, target, prompt, toolOutput, config, context,
                GetString(payload, "tool_use_id"), GetString(payload, "session_id"),
                cancellationToken).ConfigureAwait(false);
        }

        return await _engine.DecidePostDispatchAsync(
            caller, target, toolOutput, config, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The roots the Read guard judges a path against: the run context's worktree and this repository's other
    /// worktrees, so a worker's read in the run worktree is judged there even when the payload cwd is the checkout the
    /// session started in.
    /// </summary>
    /// <summary>The deny document a guarded shell call earns, or null when this is not a guarded shell call.</summary>
    private static string? ShellGuardDenial(
        JsonElement payload, string? tool, string caller, KyberWeaveConfig config, HookContext context)
    {
        if (tool is null || !IsShellTool(tool) || !ArchitectShellGuard.IsShellGuarded(caller))
        {
            return null;
        }

        // A missing tool_input is not an exception here: the guard reads it as a call with no command and denies it.
        JsonElement toolInput = payload.TryGetProperty("tool_input", out JsonElement shellInput) ? shellInput : default;
        ShellGuardResult shell = ArchitectShellGuard.Check(
            tool, toolInput, RepoRootOf(payload, context.RepoRoot), ReadGuard.ProtectedDirectories(config));
        context.Log.WriteLine(OneLine(
            $"{ArchitectShellGuard.RuleId}: {tool} call by {caller} " +
            (shell.Allowed ? "allowed" : $"denied: {shell.Reason}")));
        return shell.Allowed
            ? string.Empty
            : RenderPreDeny(shell.Reason ?? $"Denied by the shell guard ({ArchitectShellGuard.RuleId}).");
    }

    private static (string Root, IReadOnlyList<string> Roots) GuardRoots(JsonElement payload, HookContext context) =>
        context.RunContext is { } run
            ? (run.Worktree, run.Worktrees)
            : (RepoRootOf(payload, context.RepoRoot), []);

    private static string RepoRootOf(JsonElement payload, string processDirectory)
    {
        string? cwd = GetString(payload, "cwd");
        if (!string.IsNullOrWhiteSpace(cwd))
        {
            return cwd;
        }

        return processDirectory;
    }

    private static JsonElement RequireToolInput(JsonElement payload)
    {
        if (payload.TryGetProperty("tool_input", out JsonElement toolInput)
            && toolInput.ValueKind == JsonValueKind.Object)
        {
            return toolInput;
        }

        throw new InvalidOperationException(
            "Malformed Claude hook event: the tool event carries no tool_input object.");
    }

    private static string PromptOf(JsonElement payload) =>
        payload.TryGetProperty("tool_input", out JsonElement toolInput)
        && toolInput.ValueKind == JsonValueKind.Object
            ? GetString(toolInput, "prompt") ?? string.Empty
            : string.Empty;

    private static string? SubagentTypeOf(JsonElement payload) =>
        payload.TryGetProperty("tool_input", out JsonElement toolInput)
        && toolInput.ValueKind == JsonValueKind.Object
            ? GetString(toolInput, "subagent_type")
            : null;

    private static string? GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out JsonElement value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>The tool a dispatching agent stops a background agent with.</summary>
    private const string StopTool = "TaskStop";

    private static bool IsStopTool(string? tool) => string.Equals(tool, StopTool, StringComparison.Ordinal);

    private static bool IsDispatchTool(string? tool) =>
        string.Equals(tool, "Agent", StringComparison.Ordinal)
        || string.Equals(tool, "Task", StringComparison.Ordinal);

    // The claim phase of a sub-agent dispatch or hand-back event, or null for every other event and tool.
    private static string? DispatchPhase(string? eventName, string? tool)
    {
        // A background sub-agent returns through SubagentHandback, which is a PreToolUse event only.
        if (IsHandbackTool(tool))
        {
            return string.Equals(eventName, "PreToolUse", StringComparison.Ordinal) ? "handback" : null;
        }

        if (!IsDispatchTool(tool))
        {
            return null;
        }

        return eventName switch
        {
            "PreToolUse" => "pre",
            "PostToolUse" => "post",
            _ => null,
        };
    }

    private static bool IsReadTool(string? tool) =>
        string.Equals(tool, "Read", StringComparison.Ordinal)
        || string.Equals(tool, "Grep", StringComparison.Ordinal)
        || string.Equals(tool, "Glob", StringComparison.Ordinal)
        || IsShellTool(tool);

    private static bool IsHandbackTool(string? tool) =>
        string.Equals(tool, "SubagentHandback", StringComparison.Ordinal);

    private static bool IsShellTool(string? tool) =>
        string.Equals(tool, "Bash", StringComparison.Ordinal)
        || string.Equals(tool, "PowerShell", StringComparison.Ordinal);

    private static string RenderPreAllowNote(JsonElement toolInput, string prompt, bool inserted, string note)
    {
        JsonObject updated = JsonNode.Parse(toolInput.GetRawText()) as JsonObject
            ?? throw new InvalidOperationException(
                "Malformed Claude hook event: tool_input is not a JSON object.");
        updated["prompt"] = inserted ? prompt : HeaderBlock.Strip(prompt);
        return new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PreToolUse",
                ["permissionDecision"] = "allow",
                ["permissionDecisionReason"] = note,
                ["updatedInput"] = updated,
            },
            ["systemMessage"] = note,
        }.ToJsonString();
    }

    private static string RenderPreDeny(string reason) =>
        new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PreToolUse",
                ["permissionDecision"] = "deny",
                ["permissionDecisionReason"] = reason,
            },
        }.ToJsonString();

    private static string RenderPreAllowStrip(JsonElement toolInput, string prompt) =>
        RenderPreAllow(JsonNode.Parse(toolInput.GetRawText()) as JsonObject
            ?? throw new InvalidOperationException(
                "Malformed Claude hook event: tool_input is not a JSON object."),
            node => node["prompt"] = HeaderBlock.Strip(prompt));

    /// <summary>The allow that writes the prompt in place of the dispatch's identity line, every other field kept.</summary>
    private static string RenderPreAllowPrompt(JsonElement toolInput, string prompt) =>
        RenderPreAllow(JsonNode.Parse(toolInput.GetRawText()) as JsonObject
            ?? throw new InvalidOperationException(
                "Malformed Claude hook event: tool_input is not a JSON object."),
            node => node["prompt"] = prompt);

    /// <summary>
    /// Renders the allow that writes the delivered model. The write is one <c>updatedInput</c> that keeps
    /// every field of the tool input, with the header stripped from the prompt. A token the harness does
    /// not accept, or a write that fails, leaves the model out and logs why: the dispatch still runs.
    /// </summary>
    private string RenderPreAllowModel(JsonObject updated, string token, bool? modelWritten, HookContext context)
    {
        if (modelWritten is null)
        {
            _ = WriteModel(updated, token, context);
        }

        return RenderPreAllow(updated, _ => { });
    }

    /// <summary>The model write made during the decision, when the engine asked for it.</summary>
    private sealed class PendingModelWrite
    {
        /// <summary>The tool input the model is written into, built on first use.</summary>
        public JsonObject? Input { get; set; }

        /// <summary>Whether the write held; null when the engine never asked for one.</summary>
        public bool? Written { get; set; }
    }

    /// <summary>The tool input as a JSON object, with the header stripped from the prompt.</summary>
    private static JsonObject ModelInputOf(JsonElement toolInput, string prompt) =>
        ModelInputOf(null, toolInput, prompt, inserted: false);

    /// <summary>
    /// The tool input the model is written into: the input built while the decision asked for the model, or a
    /// copy of the dispatch. The prompt is the inserted one when the hook built it, else the header-stripped dispatch.
    /// </summary>
    private static JsonObject ModelInputOf(JsonObject? input, JsonElement toolInput, string prompt, bool inserted)
    {
        JsonObject updated = input
            ?? JsonNode.Parse(toolInput.GetRawText()) as JsonObject
            ?? throw new InvalidOperationException(
                "Malformed Claude hook event: tool_input is not a JSON object.");
        updated["prompt"] = inserted ? prompt : HeaderBlock.Strip(prompt);
        return updated;
    }

    /// <summary>
    /// Writes the alias for a model token into the tool input. Returns false when the token is not written
    /// or the write fails, and logs why either way; the dispatch then runs without the model.
    /// </summary>
    private bool WriteModel(JsonObject updated, string token, HookContext context)
    {
        try
        {
            string? alias = AliasFor(token, context);
            if (alias is null)
            {
                return false;
            }

            if (ModelWriteFault is { } fault)
            {
                throw fault;
            }

            // The line is written before the model is set, so a line that fails leaves the tool input without the model.
            context.Log.WriteLine($"model: {OneLine(alias)}; delivered: true");
            updated["model"] = alias;
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
        {
            // Any other failure of the write or its log line ends here: the dispatch runs without the model.
            LogWriteFailure(context, ex);
            return false;
        }
    }

    /// <summary>Logs a failed model write. When the log sink fails too there is nowhere to record the reason; the dispatch is still allowed.</summary>
    private static void LogWriteFailure(HookContext context, Exception ex)
    {
        try
        {
            context.Log.WriteLine($"model-write-failed: {OneLine($"{ex.GetType().Name}: {ex.Message}")}; delivered: false");
        }
        // slopwatch-ignore: SW003 failed model-write log still returns false to allow the dispatch
        catch (Exception logFault) when (logFault is not OperationCanceledException)
        {
            // The log itself has failed, so the reason cannot be written. The return-false path still runs.
        }
    }

    /// <summary>
    /// The harness alias a model token writes as, by the rule the resolver also applies. Logs the derivation
    /// or the refusal.
    /// </summary>
    private string? AliasFor(string token, HookContext context)
    {
        IReadOnlySet<string> accepted = ModelOverride.AcceptedAliases ?? new HashSet<string>(StringComparer.Ordinal);
        string? alias = ModelTokenAliases.AliasFor(token, accepted);
        if (alias is null)
        {
            context.Log.WriteLine($"model.reason: token-not-accepted ({OneLine(token)}); delivered: false");
        }
        else if (!string.Equals(alias, token, StringComparison.Ordinal))
        {
            context.Log.WriteLine($"model.reason: alias-derived ({OneLine(token)} -> {OneLine(alias)})");
        }

        return alias;
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ");

    private static string RenderPreAllowRaw(string rewrittenInputJson, string? insertedPrompt)
    {
        JsonNode rewritten;
        try
        {
            rewritten = JsonNode.Parse(rewrittenInputJson)
                ?? throw new InvalidOperationException("Rewritten input parsed to null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"Hook engine returned invalid rewritten input JSON: {ex.Message}", ex);
        }

        return RenderPreAllow(rewritten, node =>
        {
            if (insertedPrompt is not null)
            {
                node["prompt"] = insertedPrompt;
            }
        });
    }

    private static string RenderPreAllow(JsonNode updatedInput, Action<JsonObject> mutate)
    {
        if (updatedInput is JsonObject updated)
        {
            mutate(updated);
        }
        else
        {
            throw new InvalidOperationException(
                "Hook engine rewritten input must be a JSON object.");
        }

        return new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PreToolUse",
                ["permissionDecision"] = "allow",
                ["updatedInput"] = updated,
            },
        }.ToJsonString();
    }

    private static string RenderPostBlock(string reason) =>
        new JsonObject
        {
            ["decision"] = "block",
            ["reason"] = reason,
        }.ToJsonString();

    /// <summary>
    /// Delivers a non-allow post-dispatch outcome inside the hand-back: <c>allow</c>
    /// with the complete input, the envelope or note appended to <c>message</c>
    /// after one blank line. <c>updatedInput</c> replaces the entire input, so every
    /// unchanged field is copied and only <c>message</c> is rewritten.
    /// </summary>
    private static string RenderHandbackAllow(JsonElement toolInput, string message, string note)
    {
        JsonObject updated = JsonNode.Parse(toolInput.GetRawText()) as JsonObject
            ?? throw new InvalidOperationException(
                "Malformed Claude hook event: tool_input is not a JSON object.");
        updated["message"] = message + "\n\n" + note;
        return new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PreToolUse",
                ["permissionDecision"] = "allow",
                ["updatedInput"] = updated,
            },
        }.ToJsonString();
    }

    private static string RenderPostAnnotation(string note) =>
        new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PostToolUse",
                ["additionalContext"] = note,
            },
        }.ToJsonString();
}
