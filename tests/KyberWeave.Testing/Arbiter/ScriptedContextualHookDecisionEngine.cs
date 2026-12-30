using KyberWeave.Arbiter.Hooks;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// The fake <see cref="IContextualHookDecisionEngine"/>: it answers with what the test scripted, allowing by
/// default, and records only the contextual calls. A call without the harness context is answered but not recorded,
/// so a test that reads a recorded value also proves the adapter passed the context.
/// </summary>
internal sealed class ScriptedContextualHookDecisionEngine : IContextualHookDecisionEngine
{
    /// <summary>Gets or sets the answer to a pre-dispatch event.</summary>
    public HookOutcome PreResult { get; set; } = new(HookOutcomeKind.Allow);

    /// <summary>Gets or sets the answer to a post-dispatch event.</summary>
    public HookOutcome PostResult { get; set; } = new(HookOutcomeKind.Allow);

    /// <summary>Gets how many contextual post-dispatch events were decided.</summary>
    public int PostCalls { get; private set; }

    /// <summary>Gets the harness of the last contextual pre-dispatch event.</summary>
    public string? SeenPreHarness { get; private set; }

    /// <summary>Gets the target of the last contextual pre-dispatch event.</summary>
    public string? SeenPreTarget { get; private set; }

    /// <summary>Gets the prompt of the last contextual pre-dispatch event.</summary>
    public string? SeenPrePrompt { get; private set; }

    /// <summary>Gets the tool-call id of the last contextual pre-dispatch event.</summary>
    public string? SeenPreToolCallId { get; private set; }

    /// <summary>Gets the session id of the last contextual pre-dispatch event.</summary>
    public string? SeenPreSessionId { get; private set; }

    /// <summary>Gets the target of the last contextual post-dispatch event.</summary>
    public string? SeenPostTarget { get; private set; }

    /// <summary>Gets the prompt of the last contextual post-dispatch event.</summary>
    public string? SeenPostPrompt { get; private set; }

    /// <summary>Gets the tool output of the last contextual post-dispatch event.</summary>
    public string? SeenPostOutput { get; private set; }

    /// <summary>Gets the tool-call id of the last contextual post-dispatch event.</summary>
    public string? SeenPostToolCallId { get; private set; }

    /// <summary>Gets the session id of the last contextual post-dispatch event.</summary>
    public string? SeenPostSessionId { get; private set; }

    /// <inheritdoc/>
    public Task<HookOutcome> DecidePreDispatchAsync(
        string caller,
        string? target,
        string prompt,
        KyberWeaveConfig config,
        CancellationToken cancellationToken = default) => Task.FromResult(PreResult);

    /// <inheritdoc/>
    public Task<HookOutcome> DecidePostDispatchAsync(
        string caller,
        string? target,
        string toolOutput,
        KyberWeaveConfig config,
        CancellationToken cancellationToken = default) => Task.FromResult(PostResult);

    /// <inheritdoc/>
    public Task<HookOutcome> DecidePreDispatchAsync(
        string harness,
        string caller,
        string? target,
        string prompt,
        KyberWeaveConfig config,
        HookContext context,
        string? toolCallId,
        string? sessionId,
        string? dispatchModel,
        string? deliveredPrompt,
        CancellationToken cancellationToken = default)
    {
        SeenPreHarness = harness;
        SeenPreTarget = target;
        SeenPrePrompt = prompt;
        SeenPreToolCallId = toolCallId;
        SeenPreSessionId = sessionId;
        return Task.FromResult(PreResult);
    }

    /// <inheritdoc/>
    public Task<HookOutcome> DecidePostDispatchAsync(
        string harness,
        string caller,
        string? target,
        string prompt,
        string toolOutput,
        KyberWeaveConfig config,
        HookContext context,
        string? toolCallId = null,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        PostCalls++;
        SeenPostTarget = target;
        SeenPostPrompt = prompt;
        SeenPostOutput = toolOutput;
        SeenPostToolCallId = toolCallId;
        SeenPostSessionId = sessionId;
        return Task.FromResult(PostResult);
    }

    /// <inheritdoc />
    public Task<HookOutcome> DecidePreDispatchAsync(
        string harness,
        string caller,
        string? target,
        string prompt,
        KyberWeaveConfig config,
        HookContext context,
        string? toolCallId = null,
        string? sessionId = null,
        CancellationToken cancellationToken = default) =>
        DecidePreDispatchAsync(
            harness,
            caller,
            target,
            prompt,
            config,
            context,
            toolCallId,
            sessionId,
            dispatchModel: null,
            deliveredPrompt: null,
            cancellationToken);

    /// <inheritdoc />
    public Task<HookOutcome> DecidePreDispatchAsync(
        string harness,
        string caller,
        string? target,
        string prompt,
        KyberWeaveConfig config,
        HookContext context,
        string? toolCallId,
        string? sessionId,
        string? dispatchModel = null,
        CancellationToken cancellationToken = default) =>
        DecidePreDispatchAsync(
            harness,
            caller,
            target,
            prompt,
            config,
            context,
            toolCallId,
            sessionId,
            dispatchModel,
            deliveredPrompt: null,
            cancellationToken);
}
