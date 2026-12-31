using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Arbiter.Hooks.Adapters;

/// <summary>
/// The Factory hook dialect ([F11] of the task packet): <c>PreToolUse</c> on
/// <c>Task</c> for dispatch gating, with the target from
/// <c>tool_input.subagent_type</c> and the prompt from
/// <c>tool_input.prompt</c>, <c>PostToolUse</c> on the same tool for foreground
/// return events, and <c>SubagentStop</c> for background returns.
/// </summary>
/// <remarks>
/// The dispatch tool matches exactly (<c>tool_name == "Task"</c>), so task-list
/// tools whose names merely start with <c>Task</c> do not gate. An event with no
/// sub-agent target — a non-<c>Task</c> tool, or a <c>Task</c> input with no
/// <c>subagent_type</c> — passes through untouched before configuration loads
/// (design §1.7): empty stdout on exit 0, which is Factory's documented proceed
/// (exit code 0 is success). A plain allow writes nothing for the same reason:
/// an explicit <c>permissionDecision: "allow"</c> would auto-approve the call.
/// Factory outputs the Claude Code format, so a deny writes
/// <c>hookSpecificOutput.permissionDecision: "deny"</c> with
/// <c>permissionDecisionReason</c>, a strip writes <c>"allow"</c> with the
/// complete <c>updatedInput</c> (every <c>tool_input</c> field copied, only
/// <c>prompt</c> rewritten), and post-dispatch outcomes ride
/// <c>hookSpecificOutput.additionalContext</c> — Factory documents
/// <c>decision: "block"</c> for that phase too, but the block's reason reaches
/// the conductor only as context after the tool has already run, so every
/// non-allow outcome is delivered the same way. Factory documents no call id,
/// so the adapter fabricates none: return pairing uses <c>pair-digest</c> at
/// the ledger layer, with the documented <c>session_id</c> riding along. The
/// hook is project-wide with no caller identity, so the rendered
/// <c>--caller</c> is honoured when present and the caller is otherwise
/// unidentified; plan reads stay advisory and header stripping rides the
/// dispatch allow path (design §12). <c>Task</c> runs in the background by default,
/// so its <c>PostToolUse</c> fires at launch with no report: that event records
/// nothing, and the return is recorded on <c>SubagentStop</c>, which carries the
/// report but names the task only by its description.
/// </remarks>
public sealed class FactoryHookAdapter : HarnessHookAdapter
{
    /// <summary>The harness token this adapter serves.</summary>
    public const string Token = HarnessRegistry.FactoryToken;

    private const string DispatchTool = "Task";

    private readonly IHookDecisionEngine _engine;
    private readonly IFactoryTranscriptSource _transcripts;

    /// <summary>Creates an adapter over the hook decision engine and the transcript reader a background return is found through.</summary>
    public FactoryHookAdapter(IHookDecisionEngine engine, IFactoryTranscriptSource transcripts)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(transcripts);
        _engine = engine;
        _transcripts = transcripts;
    }

    /// <inheritdoc/>
    public override string HarnessToken => Token;

    /// <inheritdoc/>
    public override bool IsPassThrough(JsonElement payload, string? renderedCaller)
    {
        _ = renderedCaller;
        string? eventName = HookEventFields.GetString(payload, "hook_event_name");
        string? tool = HookEventFields.GetString(payload, "tool_name");

        if (string.Equals(eventName, "PostToolUse", StringComparison.Ordinal))
        {
            return !IsDispatchTool(tool);
        }

        if (string.Equals(eventName, "SubagentStop", StringComparison.Ordinal))
        {
            // A field of the wrong type is malformed, not absent: Handle fails it closed.
            return IsAbsentOrBlank(payload, "task_name") || IsAbsentOrBlank(payload, "transcript_path");
        }

        if (!string.Equals(eventName, "PreToolUse", StringComparison.Ordinal))
        {
            // Unknown or missing event names are malformed, not pass-through: Handle
            // fails them closed.
            return false;
        }

        if (!IsDispatchTool(tool))
        {
            return true;
        }

        // An event with no sub-agent target passes through untouched before
        // configuration loads (design §1.7).
        return string.IsNullOrWhiteSpace(HookEventFields.ToolInputString(payload, "subagent_type"));
    }

    /// <inheritdoc/>
    public override string? RenderPromptInsertion(JsonElement payload, string? renderedCaller, HookContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = renderedCaller;

        if (!string.Equals(HookEventFields.GetString(payload, "hook_event_name"), "PreToolUse", StringComparison.Ordinal)
            || !IsDispatchTool(HookEventFields.GetString(payload, "tool_name")))
        {
            return null;
        }

        JsonElement toolInput = HookToolInput.Require(payload, "Factory");
        string prompt = HookEventFields.GetString(toolInput, "prompt") ?? string.Empty;
        DispatchInsertion insertion = DispatchPromptInsertion.Expand(prompt, context, HookEventFields.GetString(toolInput, "subagent_type"));
        return insertion.Kind switch
        {
            DispatchInsertionKind.Inserted => HookDecisionDocuments.PreToolUseAllow(UpdatedInput(toolInput, insertion.Text)),
            DispatchInsertionKind.Stopped => HookDecisionDocuments.PreToolUsePermissionDeny(insertion.StopReason),
            _ => null,
        };
    }

    /// <inheritdoc/>
    public override async Task<string> HandleAsync(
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

        string? eventName = HookEventFields.GetString(payload, "hook_event_name");
        string? tool = HookEventFields.GetString(payload, "tool_name");
        string caller = string.IsNullOrWhiteSpace(renderedCaller) ? "unidentified" : renderedCaller;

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

        if (string.Equals(eventName, "SubagentStop", StringComparison.Ordinal))
        {
            return await HandleSubagentStopAsync(payload, caller, config, context, cancellationToken)
                .ConfigureAwait(false);
        }

        throw new InvalidOperationException(
            $"Malformed Factory hook event: unknown hook_event_name '{eventName ?? "<missing>"}'.");
    }

    private async Task<string> HandlePreAsync(
        JsonElement payload,
        string? tool,
        string caller,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken)
    {
        if (!IsDispatchTool(tool))
        {
            return string.Empty;
        }

        JsonElement toolInput = HookToolInput.Require(payload, "Factory");
        string? target = HookEventFields.GetString(toolInput, "subagent_type");
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new InvalidOperationException(
                "Malformed Factory hook event: Task input carries no subagent_type.");
        }

        string prompt = HookEventFields.GetString(toolInput, "prompt")
            ?? throw new InvalidOperationException(
                "Malformed Factory hook event: Task input carries no prompt.");
        HookOutcome outcome = await _engine.DecidePreAsync(
            DispatchOf(payload, caller, target, prompt), config, context, cancellationToken: cancellationToken).ConfigureAwait(false);

        // The rule's denial is the decision: a prompt that also could not be built must not hide it.
        if (outcome.Kind == HookOutcomeKind.Deny)
        {
            return HookDecisionDocuments.PreToolUsePermissionDeny(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason."));
        }

        // The rules judge the short dispatch first; the prompt is inserted only for a dispatch they allowed.
        DispatchInsertion insertion = DispatchPromptInsertion.Expand(prompt, context, target);
        if (insertion.Kind == DispatchInsertionKind.Stopped)
        {
            return HookDecisionDocuments.PreToolUsePermissionDeny(insertion.StopReason);
        }

        bool inserted = insertion.Kind == DispatchInsertionKind.Inserted;
        return outcome.Kind switch
        {
            HookOutcomeKind.PassThrough => inserted
                ? HookDecisionDocuments.PreToolUseAllow(UpdatedInput(toolInput, insertion.Text))
                : string.Empty,
            HookOutcomeKind.Allow => inserted
                ? HookDecisionDocuments.PreToolUseAllow(UpdatedInput(toolInput, insertion.Text))
                : ReadGuard.IsImplementationSpecialist(target)
                    ? HookDecisionDocuments.PreToolUseAllow(UpdatedInput(toolInput, HeaderBlock.Strip(prompt)))
                    : string.Empty,
            HookOutcomeKind.AllowWithRewrite => HookDecisionDocuments.PreToolUseAllow(HookToolInput.FromRewrite(
                outcome.RewrittenInputJson ?? throw new InvalidOperationException(
                    "Hook engine returned allow-with-rewrite without rewritten input."),
                inserted ? insertion.Text : null,
                "prompt")),
            HookOutcomeKind.AllowWithNote => HookDecisionDocuments.PreToolUseAllowNote(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine allowed with a note but wrote none."),
                inserted ? UpdatedInput(toolInput, insertion.Text) : null),
            HookOutcomeKind.Deny => HookDecisionDocuments.PreToolUsePermissionDeny(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason.")),
            _ => throw new InvalidOperationException(
                $"Hook engine returned post-dispatch outcome '{outcome.Kind}' for a pre-dispatch event."),
        };
    }

    private async Task<string> HandlePostAsync(
        JsonElement payload,
        string? tool,
        string caller,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken)
    {
        if (!IsDispatchTool(tool))
        {
            return string.Empty;
        }

        if (!payload.TryGetProperty("tool_response", out JsonElement response))
        {
            throw new InvalidOperationException(
                "Malformed Factory hook event: PostToolUse on Task carries no tool_response.");
        }

        // A background launch carries no report. Recording it as the return would close
        // the dispatch with nothing in it, and the real return arrives on SubagentStop.
        if (FactoryTranscript.IsBackgroundLaunch(response))
        {
            return string.Empty;
        }

        string toolOutput = response.ValueKind == JsonValueKind.String
            ? response.GetString() ?? string.Empty
            : response.GetRawText();

        string? target = null;
        string prompt = string.Empty;
        if (payload.TryGetProperty("tool_input", out JsonElement toolInput)
            && toolInput.ValueKind == JsonValueKind.Object)
        {
            target = HookEventFields.GetString(toolInput, "subagent_type");
            // The return classifies to its dispatch's trigger family, so the
            // original prompt rides along best effort; without it the engine
            // classifies from caller and target alone.
            prompt = HookEventFields.GetString(toolInput, "prompt") ?? string.Empty;
        }

        HookOutcome outcome = await _engine.DecidePostAsync(
            DispatchOf(payload, caller, target, prompt), toolOutput, config, context, cancellationToken).ConfigureAwait(false);
        return outcome.Kind switch
        {
            HookOutcomeKind.PassThrough => string.Empty,
            HookOutcomeKind.Allow => string.Empty,
            HookOutcomeKind.Deny => HookDecisionDocuments.PostToolUseContext(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason.")),
            HookOutcomeKind.PostBlock => HookDecisionDocuments.PostToolUseContext(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine blocked without a reason.")),
            HookOutcomeKind.PostAnnotation => HookDecisionDocuments.PostToolUseContext(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine annotated without a note.")),
            HookOutcomeKind.AllowWithNote => HookDecisionDocuments.PostToolUseContext(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine allowed with a note but wrote none.")),
            _ => throw new InvalidOperationException(
                $"Hook engine returned pre-dispatch outcome '{outcome.Kind}' for a post-dispatch event."),
        };
    }

    /// <summary>
    /// Records a background task's return. Writes nothing: the event ends a sub-agent, so
    /// its output has no conductor context to reach, and the engine logs any non-allow.
    /// </summary>
    private async Task<string> HandleSubagentStopAsync(
        JsonElement payload,
        string caller,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken)
    {
        string? description = HookEventFields.GetString(payload, "task_name");
        string? transcriptPath = HookEventFields.GetString(payload, "transcript_path");
        if (description is null || transcriptPath is null)
        {
            throw new InvalidOperationException(
                "Malformed Factory hook event: SubagentStop's task_name and transcript_path must be strings.");
        }

        FactoryBackgroundDispatch? dispatch = FactoryTranscript.FindBackgroundDispatch(_transcripts, transcriptPath, description);
        if (dispatch is null)
        {
            // The description names no dispatch on its own; the transcript's Task call names the agent it ran.
            await RecoverLostReturnAsync(
                payload,
                FactoryTranscript.DispatchTargets(_transcripts, transcriptPath, description),
                context,
                cancellationToken).ConfigureAwait(false);
            return string.Empty;
        }

        // The transcript keeps the prompt as written, while a specialist ran it stripped.
        string prompt = ReadGuard.IsImplementationSpecialist(dispatch.Target)
            ? HeaderBlock.Strip(dispatch.Prompt)
            : dispatch.Prompt;
        string? result = HookEventFields.GetString(payload, "task_result");
        string output = string.IsNullOrWhiteSpace(result) ? HookEventFields.GetString(payload, "task_error") ?? string.Empty : result;
        _ = await _engine.DecidePostAsync(
            DispatchOf(payload, caller, dispatch.Target, prompt), output, config, context, cancellationToken)
            .ConfigureAwait(false);

        // A return the rules could not pair leaves the dispatch looking in flight; the stop event itself is the
        // evidence that the agent's work is over, so close the one dispatch it left open.
        await RecoverLostReturnAsync(payload, [dispatch.Target], context, cancellationToken).ConfigureAwait(false);
        return string.Empty;
    }

    /// <summary>Closes the one dispatch the stopped agent left open when its return hook never reached the ledger.</summary>
    private async Task RecoverLostReturnAsync(
        JsonElement payload,
        IReadOnlyList<string> agents,
        HookContext context,
        CancellationToken cancellationToken)
    {
        if (_engine is not ILostReturnRecovery recovery)
        {
            return;
        }

        await recovery.RecoverLostReturnAsync(
            Token,
            HookEventFields.GetString(payload, "session_id"),
            agents,
            context,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static bool IsAbsentOrBlank(JsonElement element, string name) =>
        !element.TryGetProperty(name, out JsonElement value)
        || value.ValueKind == JsonValueKind.Null
        || (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()));

    // Factory documents no call id ([F11]): null keeps pairing on
    // pair-digest at the ledger layer, with session_id for scoping.
    private static HookDispatch DispatchOf(JsonElement payload, string caller, string? target, string prompt) =>
        new(Token, caller, target, prompt, ToolCallId: null, HookEventFields.GetString(payload, "session_id"));

    private static JsonObject UpdatedInput(JsonElement toolInput, string prompt) =>
        HookToolInput.With(toolInput, "Factory", "prompt", prompt);

    private static bool IsDispatchTool(string? tool) =>
        string.Equals(tool, DispatchTool, StringComparison.Ordinal);
}
