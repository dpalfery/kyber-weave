using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Arbiter.Hooks.Adapters;

/// <summary>
/// The Cursor hook dialect ([F6] of the task packet): <c>preToolUse</c> on
/// <c>Task</c> for dispatch gating, with the target from the undocumented
/// <c>tool_input.subagent_type</c> and the prompt from
/// <c>tool_input.prompt</c>, and <c>postToolUse</c> on the same tool for
/// return events paired by <c>tool_use_id</c>.
/// </summary>
/// <remarks>
/// The dispatch tool matches exactly (<c>tool_name == "Task"</c>), so task-list
/// tools whose names merely start with <c>Task</c> do not gate. A
/// <c>Task</c> event with no <c>subagent_type</c> is still classified: the
/// target fact is absent and the rules answer <c>undecidable</c>. Cursor hooks
/// fail open by default, so entries set <c>failClosed: true</c> and a missing
/// output blocks: every classified invocation therefore writes JSON, where the
/// sibling dialects write nothing on a plain pass. A non-<c>Task</c> event
/// passes through untouched before configuration loads; the rendered hook entry
/// matches on <c>Task</c>, so such payloads only arrive through
/// misconfiguration. <c>updated_input</c> rides on <c>allow</c> only and
/// replaces the input, so the strip path copies every <c>tool_input</c> field
/// and only rewrites <c>prompt</c>. The hook is project-wide with no caller
/// identity, so the rendered <c>--caller</c> is honoured when present and the
/// caller is otherwise unidentified; plan reads stay advisory and header
/// stripping rides the dispatch allow path.
/// </remarks>
public sealed class CursorHookAdapter : HarnessHookAdapter
{
    /// <summary>The harness token this adapter serves.</summary>
    public const string Token = HarnessRegistry.CursorToken;

    private readonly IHookDecisionEngine _engine;

    /// <summary>Creates an adapter over the hook decision engine.</summary>
    public CursorHookAdapter(IHookDecisionEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
    }

    /// <inheritdoc/>
    public override string HarnessToken => Token;

    /// <inheritdoc/>
    public override bool IsPassThrough(JsonElement payload, string? renderedCaller)
    {
        _ = renderedCaller;
        string? eventName = HookEventFields.GetString(payload, "hook_event_name");
        string? tool = HookEventFields.GetString(payload, "tool_name");

        if (IsPostEvent(eventName))
        {
            return !IsDispatchTool(tool);
        }

        if (!IsPreEvent(eventName))
        {
            // Unknown or missing event names are malformed, not pass-through: Handle
            // fails them closed.
            return false;
        }

        // A Task dispatch is always classified, even with no subagent_type: the
        // target fact stays absent and the rules answer undecidable.
        return !IsDispatchTool(tool);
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

        if (IsPreEvent(eventName))
        {
            return await HandlePreAsync(payload, tool, caller, config, context, cancellationToken)
                .ConfigureAwait(false);
        }

        if (IsPostEvent(eventName))
        {
            return await HandlePostAsync(payload, tool, caller, config, context, cancellationToken)
                .ConfigureAwait(false);
        }

        throw new InvalidOperationException(
            $"Malformed Cursor hook event: unknown hook_event_name '{eventName ?? "<missing>"}'.");
    }

    /// <inheritdoc/>
    public override string? RenderPromptInsertion(JsonElement payload, string? renderedCaller, HookContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = renderedCaller;

        if (!IsPreEvent(HookEventFields.GetString(payload, "hook_event_name"))
            || !IsDispatchTool(HookEventFields.GetString(payload, "tool_name")))
        {
            return null;
        }

        JsonElement toolInput = HookToolInput.Require(payload, "Cursor");
        string prompt = HookEventFields.GetString(toolInput, "prompt") ?? string.Empty;
        DispatchInsertion insertion = DispatchPromptInsertion.Expand(prompt, context, HookEventFields.GetString(toolInput, "subagent_type"));
        return insertion.Kind switch
        {
            DispatchInsertionKind.Inserted => RenderPreAllowWithInput(UpdatedInput(toolInput, insertion.Text)),
            DispatchInsertionKind.Stopped => RenderPreDenyFor(insertion.Reason),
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
        if (!IsDispatchTool(tool))
        {
            return string.Empty;
        }

        JsonElement toolInput = HookToolInput.Require(payload, "Cursor");
        string? target = HookEventFields.GetString(toolInput, "subagent_type");
        string prompt = HookEventFields.GetString(toolInput, "prompt")
            ?? throw new InvalidOperationException(
                "Malformed Cursor hook event: Task input carries no prompt.");
        HookOutcome outcome = await _engine.DecidePreAsync(
            DispatchOf(payload, caller, target, prompt), config, context, cancellationToken: cancellationToken).ConfigureAwait(false);

        // The rules judge the short dispatch first; the prompt is inserted only for a dispatch they allowed.
        DispatchInsertion insertion = DispatchPromptInsertion.Expand(prompt, context, target);
        if (outcome.Kind == HookOutcomeKind.Deny)
        {
            return RenderPreDenyFor(outcome.Reason);
        }

        if (insertion.Kind == DispatchInsertionKind.Stopped)
        {
            return RenderPreDenyFor(insertion.Reason);
        }

        bool inserted = insertion.Kind == DispatchInsertionKind.Inserted;
        return outcome.Kind switch
        {
            HookOutcomeKind.PassThrough => inserted
                ? RenderPreAllowWithInput(UpdatedInput(toolInput, insertion.Text))
                : RenderPreAllow(),
            HookOutcomeKind.Allow => inserted
                ? RenderPreAllowWithInput(UpdatedInput(toolInput, insertion.Text))
                : ReadGuard.IsImplementationSpecialist(target)
                    ? RenderPreAllowWithInput(UpdatedInput(toolInput, HeaderBlock.Strip(prompt)))
                    : RenderPreAllow(),
            HookOutcomeKind.AllowWithRewrite => RenderPreAllowWithInput(HookToolInput.FromRewrite(
                outcome.RewrittenInputJson ?? throw new InvalidOperationException(
                    "Hook engine returned allow-with-rewrite without rewritten input."),
                inserted ? insertion.Text : null,
                "prompt")),
            HookOutcomeKind.AllowWithNote => RenderPreAllowNote(
                toolInput,
                inserted ? insertion.Text : null,
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine allowed with a note but wrote none.")),
            HookOutcomeKind.Deny => RenderPreDenyFor(outcome.Reason),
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

        if (!payload.TryGetProperty("tool_output", out JsonElement output))
        {
            throw new InvalidOperationException(
                "Malformed Cursor hook event: postToolUse on Task carries no tool_output.");
        }

        // An explicit null is present but not a result. Reading it through GetRawText()
        // below handed the engine the four-letter string "null", so the post-dispatch scan
        // judged an absent output by its own spelling. Fail closed, as for a missing key.
        if (output.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            throw new InvalidOperationException(
                "Malformed Cursor hook event: postToolUse on Task carries a null tool_output.");
        }

        string toolOutput = output.ValueKind == JsonValueKind.String
            ? output.GetString() ?? string.Empty
            : output.GetRawText();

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
            DispatchOf(payload, caller, target, prompt), toolOutput, config, context, cancellationToken)
            .ConfigureAwait(false);
        return outcome.Kind switch
        {
            HookOutcomeKind.PassThrough => RenderPostAllow(),
            HookOutcomeKind.Allow => RenderPostAllow(),
            HookOutcomeKind.Deny => RenderPostAnnotation(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason.")),
            HookOutcomeKind.PostBlock => RenderPostAnnotation(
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
    }

    private static HookDispatch DispatchOf(JsonElement payload, string caller, string? target, string prompt) =>
        new(Token, caller, target, prompt, HookEventFields.GetString(payload, "tool_use_id"), SessionOf(payload));

    private static string? SessionOf(JsonElement payload) =>
        HookEventFields.GetString(payload, "session_id") ?? HookEventFields.GetString(payload, "conversation_id");

    private static bool IsDispatchTool(string? tool) =>
        string.Equals(tool, "Task", StringComparison.Ordinal);

    private static bool IsPreEvent(string? eventName) =>
        string.Equals(eventName, "preToolUse", StringComparison.OrdinalIgnoreCase);

    private static bool IsPostEvent(string? eventName) =>
        string.Equals(eventName, "postToolUse", StringComparison.OrdinalIgnoreCase);

    private static string FirstLine(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int newline = text.IndexOf('\n', StringComparison.Ordinal);
        string first = newline < 0 ? text : text.Substring(0, newline);
        return first.TrimEnd('\r');
    }

    private static string RenderPreDenyFor(string? reason)
    {
        if (reason is null)
        {
            throw new InvalidOperationException(
                "Hook engine denied without a reason.");
        }

        return RenderPreDeny(reason, FirstLine(reason));
    }

    private static string RenderPreAllowNote(JsonElement toolInput, string? insertedPrompt, string note)
    {
        JsonObject output = new()
        {
            ["permission"] = "allow",
            ["agent_message"] = note,
            ["user_message"] = FirstLine(note),
        };
        if (insertedPrompt is not null)
        {
            output["updated_input"] = UpdatedInput(toolInput, insertedPrompt);
        }

        return output.ToJsonString();
    }

    private static JsonObject UpdatedInput(JsonElement toolInput, string prompt) =>
        HookToolInput.With(toolInput, "Cursor", "prompt", prompt);

    private static string RenderPreDeny(string agentMessage, string userMessage) =>
        new JsonObject
        {
            ["permission"] = "deny",
            ["agent_message"] = agentMessage,
            ["user_message"] = userMessage,
        }.ToJsonString();

    private static string RenderPreAllow() =>
        new JsonObject
        {
            ["permission"] = "allow",
        }.ToJsonString();

    private static string RenderPreAllowWithInput(JsonObject updatedInput) =>
        new JsonObject
        {
            ["permission"] = "allow",
            ["updated_input"] = updatedInput,
        }.ToJsonString();

    private static string RenderPostAnnotation(string note) =>
        new JsonObject
        {
            ["additional_context"] = note,
        }.ToJsonString();

    private static string RenderPostAllow() =>
        new JsonObject().ToJsonString();
}
