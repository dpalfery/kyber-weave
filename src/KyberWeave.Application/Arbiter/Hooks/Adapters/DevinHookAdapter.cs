using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Arbiter.Hooks.Adapters;

/// <summary>
/// The Devin hook dialect ([F12] of the task packet): <c>PreToolUse</c> on
/// <c>run_subagent</c> for dispatch gating, with the target from
/// <c>tool_input.profile</c> — the vendor documents only that the tool "takes
/// a profile" — and the prompt from <c>tool_input.prompt</c>, and
/// <c>PostToolUse</c> on the same tool reading <c>tool_response.output</c> as
/// the return.
/// </summary>
/// <remarks>
/// The dispatch tool matches exactly (<c>tool_name == "run_subagent"</c>), so
/// similarly named tools do not gate. A dispatch whose profile or prompt is
/// absent is not malformed: the vendor documents only "a profile", so an
/// argument cannot be relied on to exist. Such a dispatch is treated as
/// unmarked — it is still classified, so the ledger records it and
/// <c>audit</c> reports it, and the missing field is logged to stderr — which
/// is why <see cref="IsPassThrough"/> classifies every <c>run_subagent</c>
/// event, unlike the adapters whose missing target passes through before
/// configuration loads. Devin outputs the Claude Code format, but it documents
/// no <c>permissionDecision</c> ([F12]): a deny writes the top-level
/// <c>{"decision":"block","reason":…}</c>, and a strip writes only
/// <c>hookSpecificOutput.updatedInput</c> with the prompt, because Devin merges
/// that object into the arguments — the profile and every other original field
/// survive without being re-sent. PostToolUse documents no output field at
/// all, so every post-dispatch outcome writes nothing; the dropped decision is
/// logged so it is not silent, and a malformed return still classifies with an
/// empty output rather than failing closed, because there is no channel the
/// failure could close. Devin documents no call id, so the adapter fabricates
/// none: return pairing uses <c>pair-digest</c> at the ledger layer, with the
/// documented <c>session_id</c> riding along. The hook is project-wide with no
/// caller identity, so the rendered <c>--caller</c> is honoured when present
/// and the caller is otherwise unidentified; plan reads stay advisory and
/// header stripping rides the dispatch allow path (design §12).
/// </remarks>
public sealed class DevinHookAdapter : HarnessHookAdapter
{
    /// <summary>The harness token this adapter serves.</summary>
    public const string Token = HarnessRegistry.DevinToken;

    private const string DispatchTool = "run_subagent";

    private readonly IHookDecisionEngine _engine;

    /// <summary>Creates an adapter over the hook decision engine.</summary>
    public DevinHookAdapter(IHookDecisionEngine engine)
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

        // Every run_subagent event is classified, including one whose profile or
        // prompt is absent: it is treated as unmarked, so the ledger records it
        // and audit reports it (design §1.7's pass-through is for events with no
        // sub-agent target, not for a target Devin failed to name).
        return !IsDispatchTool(tool);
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

        JsonElement toolInput = HookToolInput.Require(payload, "Devin");
        string prompt = HookEventFields.GetString(toolInput, "prompt") ?? string.Empty;
        DispatchInsertion insertion = DispatchPromptInsertion.Expand(prompt, context, HookEventFields.GetString(toolInput, "profile"));
        return insertion.Kind switch
        {
            DispatchInsertionKind.Inserted => RenderMergePrompt(insertion.Text),
            DispatchInsertionKind.Stopped => RenderPreDeny(insertion.StopReason),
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

        throw new InvalidOperationException(
            $"Malformed Devin hook event: unknown hook_event_name '{eventName ?? "<missing>"}'.");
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

        JsonElement toolInput = HookToolInput.Require(payload, "Devin");
        string? target = HookEventFields.GetString(toolInput, "profile");
        bool hasPrompt = toolInput.TryGetProperty("prompt", out JsonElement promptElement)
            && promptElement.ValueKind == JsonValueKind.String;
        string prompt = hasPrompt ? promptElement.GetString() ?? string.Empty : string.Empty;

        // The vendor documents only that run_subagent "takes a profile" ([F12]):
        // an absent field means the dispatch cannot be marked, so it is treated
        // as unmarked — logged here, classified below, and reported by audit —
        // rather than failed as malformed.
        if (target is null || !hasPrompt)
        {
            await context.Log.WriteLineAsync(
                "Devin run_subagent dispatch without "
                + (target is null ? "profile" : "prompt")
                + "; treated as unmarked and recorded for audit.").ConfigureAwait(false);
        }

        HookOutcome outcome = await _engine.DecidePreAsync(
            DispatchOf(payload, caller, target, prompt), config, context, cancellationToken: cancellationToken).ConfigureAwait(false);

        // The rule's denial is the decision: a prompt that also could not be built must not hide it.
        if (outcome.Kind == HookOutcomeKind.Deny)
        {
            return RenderPreDeny(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason."));
        }

        // The rules judge the short dispatch first; the prompt is inserted only for a dispatch they allowed.
        DispatchInsertion insertion = DispatchPromptInsertion.Expand(prompt, context, target);
        if (insertion.Kind == DispatchInsertionKind.Stopped)
        {
            return RenderPreDeny(insertion.StopReason);
        }

        bool inserted = insertion.Kind == DispatchInsertionKind.Inserted;
        return outcome.Kind switch
        {
            HookOutcomeKind.PassThrough => inserted
                ? RenderMergePrompt(insertion.Text)
                : string.Empty,

            // The strip exists for Req 25.1 header stripping, so it applies only
            // when a prompt was sent: a promptless dispatch carries no headers,
            // and merging an empty prompt would add a field Devin never sent.
            HookOutcomeKind.Allow => inserted
                ? RenderMergePrompt(insertion.Text)
                : ReadGuard.IsImplementationSpecialist(target) && hasPrompt
                    ? RenderMergePrompt(HeaderBlock.Strip(prompt))
                    : string.Empty,
            HookOutcomeKind.AllowWithRewrite => RenderMergePrompt(inserted
                ? insertion.Text
                : RewrittenPromptOf(outcome.RewrittenInputJson
                    ?? throw new InvalidOperationException(
                        "Hook engine returned allow-with-rewrite without rewritten input."))),
            HookOutcomeKind.Deny => RenderPreDeny(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason.")),
            HookOutcomeKind.AllowWithNote => RenderPreAllowNote(
                inserted ? insertion.Text : null,
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine allowed with a note but wrote none.")),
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

        // A malformed return still classifies with an empty output: PostToolUse
        // documents no output field ([F12]), so there is no channel a fail could
        // close, while the classification is what pairs the return in the ledger.
        string toolOutput = payload.TryGetProperty("tool_response", out JsonElement response)
            && response.ValueKind == JsonValueKind.Object
            && response.TryGetProperty("output", out JsonElement output)
            && output.ValueKind == JsonValueKind.String
                ? output.GetString() ?? string.Empty
                : string.Empty;

        string? target = null;
        string prompt = string.Empty;
        if (payload.TryGetProperty("tool_input", out JsonElement toolInput)
            && toolInput.ValueKind == JsonValueKind.Object)
        {
            target = HookEventFields.GetString(toolInput, "profile");
            // The return classifies to its dispatch's trigger family, so the
            // original prompt rides along best effort; without it the engine
            // classifies from caller and target alone.
            prompt = HookEventFields.GetString(toolInput, "prompt") ?? string.Empty;
        }

        HookOutcome outcome = await _engine.DecidePostAsync(
            DispatchOf(payload, caller, target, prompt), toolOutput, config, context, cancellationToken)
            .ConfigureAwait(false);
        switch (outcome.Kind)
        {
            case HookOutcomeKind.PassThrough:
            case HookOutcomeKind.Allow:
                break;
            case HookOutcomeKind.AllowWithNote:
                await context.Log.WriteLineAsync(
                    outcome.Reason ?? throw new InvalidOperationException(
                        "Hook engine allowed with a note but wrote none.")).ConfigureAwait(false);
                break;
            default:
                await context.Log.WriteLineAsync(
                    $"Arbiter post-dispatch decision ({outcome.Kind}) for "
                    + $"'{target ?? "<none>"}' not delivered: Devin documents no PostToolUse output field.")
                    .ConfigureAwait(false);
                break;
        }

        return string.Empty;
    }

    private static string RewrittenPromptOf(string rewrittenInputJson) =>
        HookToolInput.FromRewrite(rewrittenInputJson, insertedPrompt: null, "prompt")
            .TryGetPropertyValue("prompt", out JsonNode? prompt)
        && prompt is JsonValue value
        && value.TryGetValue<string>(out string? text)
            ? text
            : throw new InvalidOperationException(
                "Hook engine rewritten input carries no prompt to merge.");

    // Devin documents no call id ([F12]): null keeps pairing on
    // pair-digest at the ledger layer, with session_id for scoping.
    private static HookDispatch DispatchOf(JsonElement payload, string caller, string? target, string prompt) =>
        new(Token, caller, target, prompt, ToolCallId: null, HookEventFields.GetString(payload, "session_id"));

    private static bool IsDispatchTool(string? tool) =>
        string.Equals(tool, DispatchTool, StringComparison.Ordinal);

    // [F12]: the top-level decision block is the only deny shape Devin
    // documents; permissionDecision is not documented for it.
    private static string RenderPreDeny(string reason) => HookDecisionDocuments.Block(reason);

    private static string RenderPreAllowNote(string? insertedPrompt, string note)
    {
        JsonObject output = new()
        {
            ["decision"] = "allow",
            ["reason"] = note,
        };
        if (insertedPrompt is not null)
        {
            output["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PreToolUse",
                ["updatedInput"] = new JsonObject { ["prompt"] = insertedPrompt },
            };
        }

        return output.ToJsonString();
    }

    /// <summary>The merge that writes <paramref name="prompt"/> into the tool call, every other field left as Devin has it.</summary>
    private static string RenderMergePrompt(string prompt) =>
        new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PreToolUse",

                // Only the prompt is sent: Devin merges updatedInput into the
                // arguments, so the profile and every other original field
                // survive without being re-sent.
                ["updatedInput"] = new JsonObject
                {
                    ["prompt"] = prompt,
                },
            },
        }.ToJsonString();
}
