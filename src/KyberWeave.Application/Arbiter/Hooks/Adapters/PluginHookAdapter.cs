using System.Text.Json;
using System.Text.Json.Nodes;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Arbiter.Hooks.Adapters;

/// <summary>
/// One plugin harness's hook dialect (design section 1.7): the shim writes a
/// <c>kyber-arbiter.plugin-event/v1</c> envelope and reads back
/// <c>{decision: allow|block, reason, args}</c>. It blocks by throwing (OpenCode,
/// Kilo) or by returning <c>{block: true, reason}</c> (Pi), and applies a strip
/// by assigning <c>args</c>.
/// </summary>
/// <remarks>
/// The adapter is parameterised by harness token, dispatch tool, target argument
/// and prompt argument because every plugin harness renames the same shape:
/// OpenCode before 2.2 dispatches on <c>task</c> with the target at
/// <c>args.subagent_type</c>; OpenCode 2.2.5 dispatches on <c>subagent</c> with the target at
/// <c>args.agent</c>. Both carry the prompt at <c>args.prompt</c>. An event whose
/// tool is not the dispatch tool, or whose args name no target, is not a dispatch
/// and passes through before configuration loads. <c>args</c> is answered only
/// when the header block was stripped, as the complete arguments: the shim
/// assigns them over the call, so every original field must survive.
/// </remarks>
public sealed class PluginHookAdapter : HarnessHookAdapter
{
    private readonly string _harnessToken;
    private readonly IReadOnlyList<string> _dispatchTools;
    private readonly IReadOnlyList<string> _targetArguments;
    private readonly string _promptArgument;
    private readonly IHookDecisionEngine _engine;

    /// <summary>
    /// Creates an adapter for one plugin harness over the hook decision engine.
    /// </summary>
    public PluginHookAdapter(
        string harnessToken,
        string dispatchTool,
        string targetArgument,
        string promptArgument,
        IHookDecisionEngine engine)
        : this(harnessToken, [dispatchTool], [targetArgument], promptArgument, engine)
    {
    }

    /// <summary>
    /// Creates an adapter that accepts several dispatch shapes: a harness that renamed its
    /// dispatch tool or its target argument between versions lists the old and the new.
    /// </summary>
    public PluginHookAdapter(
        string harnessToken,
        IReadOnlyList<string> dispatchTools,
        IReadOnlyList<string> targetArguments,
        string promptArgument,
        IHookDecisionEngine engine)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessToken);
        ArgumentNullException.ThrowIfNull(dispatchTools);
        ArgumentNullException.ThrowIfNull(targetArguments);
        ArgumentException.ThrowIfNullOrWhiteSpace(promptArgument);
        ArgumentNullException.ThrowIfNull(engine);
        if (dispatchTools.Count == 0 || dispatchTools.Any(string.IsNullOrWhiteSpace)
            || targetArguments.Count == 0 || targetArguments.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("An adapter needs at least one non-blank dispatch tool and target argument.");
        }

        _harnessToken = harnessToken;
        _dispatchTools = dispatchTools;
        _targetArguments = targetArguments;
        _promptArgument = promptArgument;
        _engine = engine;
    }

    /// <inheritdoc/>
    public override string HarnessToken => _harnessToken;

    /// <inheritdoc/>
    public override bool IsPassThrough(JsonElement payload, string? renderedCaller)
    {
        _ = renderedCaller;

        PluginEnvelope envelope;
        try
        {
            envelope = PluginEnvelope.Parse(payload);
        }
        catch (InvalidOperationException)
        {
            // Malformed is classified, not pass-through: Handle fails it closed.
            return false;
        }

        if (!IsDispatchTool(envelope.Tool))
        {
            return true;
        }

        return string.IsNullOrWhiteSpace(TargetOf(envelope));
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

        PluginEnvelope envelope = PluginEnvelope.Parse(payload);
        if (!IsDispatchTool(envelope.Tool))
        {
            return string.Empty;
        }

        string? target = TargetOf(envelope);
        if (string.IsNullOrWhiteSpace(target))
        {
            return string.Empty;
        }

        string caller = string.IsNullOrWhiteSpace(renderedCaller) ? "unidentified" : renderedCaller;
        return envelope.Phase == PluginPhase.Before
            ? await HandleBeforeAsync(envelope, caller, target, config, context, cancellationToken).ConfigureAwait(false)
            : await HandleAfterAsync(envelope, caller, target, config, context, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public override string? RenderPromptInsertion(JsonElement payload, string? renderedCaller, HookContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = renderedCaller;

        PluginEnvelope envelope;
        try
        {
            envelope = PluginEnvelope.Parse(payload);
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        if (!IsDispatchTool(envelope.Tool)
            || envelope.Phase != PluginPhase.Before
            || string.IsNullOrWhiteSpace(TargetOf(envelope)))
        {
            return null;
        }

        string prompt = HookEventFields.GetString(envelope.Args, _promptArgument) ?? string.Empty;
        DispatchInsertion insertion = DispatchPromptInsertion.Expand(prompt, context, TargetOf(envelope));
        return insertion.Kind switch
        {
            DispatchInsertionKind.Inserted => RenderAllowWithArgs(UpdatedArgs(envelope.Args, _promptArgument, insertion.Text)),
            DispatchInsertionKind.Stopped => HookDecisionDocuments.Block(insertion.StopReason),
            _ => null,
        };
    }

    private async Task<string> HandleBeforeAsync(
        PluginEnvelope envelope,
        string caller,
        string target,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken)
    {
        string? prompt = HookEventFields.GetString(envelope.Args, _promptArgument);
        if (prompt is null)
        {
            throw new InvalidOperationException(
                $"Malformed plugin hook event: args carry no '{_promptArgument}'.");
        }

        HookOutcome outcome = await _engine.DecidePreAsync(
            DispatchOf(envelope, caller, target, prompt), config, context, cancellationToken: cancellationToken).ConfigureAwait(false);

        // The rules judge the short dispatch first; the prompt is inserted only for a dispatch they allowed.
        DispatchInsertion insertion = DispatchPromptInsertion.Expand(prompt, context, target);
        if (outcome.Kind == HookOutcomeKind.Deny)
        {
            return HookDecisionDocuments.Block(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason."));
        }

        if (insertion.Kind == DispatchInsertionKind.Stopped)
        {
            return HookDecisionDocuments.Block(insertion.StopReason);
        }

        bool inserted = insertion.Kind == DispatchInsertionKind.Inserted;
        return outcome.Kind switch
        {
            HookOutcomeKind.PassThrough => inserted
                ? RenderAllowWithArgs(UpdatedArgs(envelope.Args, _promptArgument, insertion.Text))
                : string.Empty,
            HookOutcomeKind.Allow => inserted
                ? RenderAllowWithArgs(UpdatedArgs(envelope.Args, _promptArgument, insertion.Text))
                : ReadGuard.IsImplementationSpecialist(target)
                    && !string.Equals(HeaderBlock.Strip(prompt), prompt, StringComparison.Ordinal)
                        ? RenderAllowWithArgs(UpdatedArgs(envelope.Args, _promptArgument, HeaderBlock.Strip(prompt)))
                        : RenderAllow(),
            HookOutcomeKind.AllowWithRewrite => RenderAllowWithArgs(HookToolInput.FromRewrite(
                outcome.RewrittenInputJson ?? throw new InvalidOperationException(
                    "Hook engine returned allow-with-rewrite without rewritten input."),
                inserted ? insertion.Text : null,
                _promptArgument)),
            HookOutcomeKind.AllowWithNote => RenderAllowNote(
                envelope.Args,
                _promptArgument,
                inserted ? insertion.Text : null,
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine allowed with a note but wrote none.")),
            HookOutcomeKind.Deny => HookDecisionDocuments.Block(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason.")),
            _ => throw new InvalidOperationException(
                $"Hook engine returned post-dispatch outcome '{outcome.Kind}' for a pre-dispatch event."),
        };
    }

    private async Task<string> HandleAfterAsync(
        PluginEnvelope envelope,
        string caller,
        string target,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken)
    {
        // Any non-allow outcome blocks with the envelope or note as reason: the shim
        // appends it to the tool's output. There is no annotation shape to preserve.
        string toolOutput = envelope.Result.ValueKind != JsonValueKind.Undefined
            ? envelope.Result.GetRawText()
            : envelope.Args.ValueKind == JsonValueKind.Object
                ? envelope.Args.GetRawText()
                : string.Empty;
        string prompt = HookEventFields.GetString(envelope.Args, _promptArgument) ?? string.Empty;
        HookOutcome outcome = await _engine.DecidePostAsync(
            DispatchOf(envelope, caller, target, prompt), toolOutput, config, context, cancellationToken).ConfigureAwait(false);
        return outcome.Kind switch
        {
            HookOutcomeKind.PassThrough => string.Empty,
            HookOutcomeKind.Allow => RenderAllow(),
            HookOutcomeKind.Deny => HookDecisionDocuments.Block(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine denied without a reason.")),
            HookOutcomeKind.PostBlock => HookDecisionDocuments.Block(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine blocked without a reason.")),
            HookOutcomeKind.PostAnnotation => HookDecisionDocuments.Block(
                outcome.Reason ?? throw new InvalidOperationException(
                    "Hook engine annotated without a note.")),
            HookOutcomeKind.AllowWithNote => LogNoteAndAllow(outcome, context),
            _ => throw new InvalidOperationException(
                $"Hook engine returned pre-dispatch outcome '{outcome.Kind}' for a post-dispatch event."),
        };
    }

    private HookDispatch DispatchOf(PluginEnvelope envelope, string caller, string? target, string prompt) =>
        new(_harnessToken, caller, target, prompt, envelope.CallId, envelope.Session);

    private bool IsDispatchTool(string? tool) =>
        _dispatchTools.Any(candidate => string.Equals(tool, candidate, StringComparison.OrdinalIgnoreCase));

    private string? TargetOf(PluginEnvelope envelope) =>
        _targetArguments.Select(name => HookEventFields.GetString(envelope.Args, name)).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static string RenderAllowNote(
        JsonElement args,
        string promptArgument,
        string? insertedPrompt,
        string note)
    {
        JsonObject output = new()
        {
            ["decision"] = "allow",
            ["note"] = note,
        };
        if (insertedPrompt is not null)
        {
            output["args"] = UpdatedArgs(args, promptArgument, insertedPrompt);
        }

        return output.ToJsonString();
    }

    private static string LogNoteAndAllow(HookOutcome outcome, HookContext context)
    {
        // The shim preserves no annotation shape: the note goes to the diagnostics
        // sink and the outcome allows.
        context.Log.WriteLine(
            outcome.Reason ?? throw new InvalidOperationException(
                "Hook engine allowed with a note but wrote none."));
        return RenderAllow();
    }

    private static string RenderAllow() =>
        new JsonObject
        {
            ["decision"] = "allow",
        }.ToJsonString();

    private static JsonObject UpdatedArgs(JsonElement args, string promptArgument, string prompt)
    {
        JsonObject updated = JsonNode.Parse(args.GetRawText()) as JsonObject
            ?? throw new InvalidOperationException(
                "Malformed plugin hook event: args is not a JSON object.");
        updated[promptArgument] = prompt;
        return updated;
    }

    private static string RenderAllowWithArgs(JsonObject args) =>
        new JsonObject
        {
            ["decision"] = "allow",
            ["args"] = args,
        }.ToJsonString();
}
