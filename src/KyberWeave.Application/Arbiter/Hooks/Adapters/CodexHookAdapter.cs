using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Arbiter.Hooks.Adapters;

/// <summary>
/// The Codex hook dialect ([F7] of the task packet): <c>PreToolUse</c> on
/// <c>spawn_agent</c> (also matched as <c>Agent</c>) for dispatch gating, with
/// the target from <c>tool_input.agent_type</c> and the prompt from
/// <c>tool_input.message</c>, and <c>PostToolUse</c> on the same tool for
/// return events paired by <c>tool_use_id</c>.
/// </summary>
/// <remarks>
/// The dispatch matcher is <c>^(Agent|(.*[._:/])?spawn_agent)$</c>, so a
/// namespaced <c>spawn_agent</c> still gates while unrelated tools pass through
/// before configuration loads. An event with no sub-agent target passes through
/// untouched. <c>updatedInput</c> is valid only with <c>allow</c> and replaces
/// the entire arguments object, so the strip path copies every
/// <c>tool_input</c> field and only rewrites <c>message</c>. A post-dispatch
/// outcome is always delivered as <c>hookSpecificOutput.additionalContext</c>:
/// <c>decision: block</c> would replace the sub-agent's result. The hook is
/// project-wide with no caller identity, so the rendered <c>--caller</c> is
/// honoured when present and the caller is otherwise unidentified; plan reads
/// stay advisory and header stripping rides the dispatch allow path.
/// </remarks>
public sealed partial class CodexHookAdapter : HarnessHookAdapter
{
    /// <summary>The harness token this adapter serves.</summary>
    public const string Token = HarnessRegistry.CodexToken;

    private readonly IHookDecisionEngine _engine;

    /// <summary>Creates an adapter over the hook decision engine.</summary>
    public CodexHookAdapter(IHookDecisionEngine engine)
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

        if (string.Equals(eventName, "PostToolUse", StringComparison.Ordinal))
        {
            return !IsDispatchTool(tool);
        }

        if (!string.Equals(eventName, "PreToolUse", StringComparison.Ordinal))
        {
            // Unknown or missing event names are malformed, not pass-through: Handle
            // fails them closed.
            return false;
        }

        if (IsDispatchTool(tool))
        {
            return string.IsNullOrWhiteSpace(HookEventFields.ToolInputString(payload, "agent_type"));
        }

        return true;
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

        throw new InvalidOperationException(
            $"Malformed Codex hook event: unknown hook_event_name '{eventName ?? "<missing>"}'.");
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

        JsonElement toolInput = HookToolInput.Require(payload, "Codex");
        string message = HookEventFields.GetString(toolInput, "message") ?? string.Empty;
        DispatchInsertion insertion = DispatchPromptInsertion.Expand(message, context, HookEventFields.GetString(toolInput, "agent_type"));
        return insertion.Kind switch
        {
            DispatchInsertionKind.Inserted => HookDecisionDocuments.PreToolUseAllow(UpdatedInput(toolInput, insertion.Text)),
            DispatchInsertionKind.Stopped => HookDecisionDocuments.PreToolUsePermissionDeny(insertion.StopReason),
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

        JsonElement toolInput = HookToolInput.Require(payload, "Codex");
        string? target = HookEventFields.GetString(toolInput, "agent_type");
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new InvalidOperationException(
                "Malformed Codex hook event: spawn_agent input carries no agent_type.");
        }

        string message = HookEventFields.GetString(toolInput, "message")
            ?? throw new InvalidOperationException(
                "Malformed Codex hook event: spawn_agent input carries no message.");
        HookOutcome outcome = await _engine.DecidePreAsync(
            DispatchOf(payload, caller, target, message), config, context, cancellationToken: cancellationToken).ConfigureAwait(false);

        // The rules judge the short dispatch first; the prompt is inserted only for a dispatch they allowed.
        DispatchInsertion insertion = DispatchPromptInsertion.Expand(message, context, target);
        if (outcome.Kind == HookOutcomeKind.Deny)
        {
            return HookDecisionDocuments.PreToolUsePermissionDeny(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason."));
        }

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
                    ? HookDecisionDocuments.PreToolUseAllow(UpdatedInput(toolInput, HeaderBlock.Strip(message)))
                    : string.Empty,
            HookOutcomeKind.AllowWithRewrite => HookDecisionDocuments.PreToolUseAllow(HookToolInput.FromRewrite(
                outcome.RewrittenInputJson ?? throw new InvalidOperationException(
                    "Hook engine returned allow-with-rewrite without rewritten input."),
                inserted ? insertion.Text : null,
                "message")),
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

        if (!payload.TryGetProperty("tool_response", out JsonElement response)
            || response.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException(
                "Malformed Codex hook event: PostToolUse on spawn_agent carries no tool_response.");
        }

        string? target = null;
        string message = string.Empty;
        if (payload.TryGetProperty("tool_input", out JsonElement toolInput)
            && toolInput.ValueKind == JsonValueKind.Object)
        {
            target = HookEventFields.GetString(toolInput, "agent_type");
            // The return classifies to its dispatch's trigger family, so the
            // original message rides along best effort; without it the engine
            // classifies from caller and target alone.
            message = HookEventFields.GetString(toolInput, "message") ?? string.Empty;
        }

        HookOutcome outcome = await _engine.DecidePostAsync(
            DispatchOf(payload, caller, target, message), response.GetRawText(), config, context, cancellationToken)
            .ConfigureAwait(false);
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

    private static HookDispatch DispatchOf(JsonElement payload, string caller, string? target, string prompt) =>
        new(Token, caller, target, prompt, HookEventFields.GetString(payload, "tool_use_id"), HookEventFields.GetString(payload, "session_id"));

    private static JsonObject UpdatedInput(JsonElement toolInput, string message) =>
        HookToolInput.With(toolInput, "Codex", "message", message);

    private static bool IsDispatchTool(string? tool) =>
        !string.IsNullOrEmpty(tool) && DispatchRegex().IsMatch(tool);

    [GeneratedRegex(
        @"^(Agent|(.*[._:/])?spawn_agent)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex DispatchRegex();
}
