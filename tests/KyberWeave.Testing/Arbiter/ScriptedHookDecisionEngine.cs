using KyberWeave.Arbiter.Hooks;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// The fake <see cref="IHookDecisionEngine"/>: it answers both phases with what the test scripted, allowing by
/// default, and records what the adapter asked it.
/// </summary>
internal sealed class ScriptedHookDecisionEngine : IHookDecisionEngine
{
    /// <summary>Gets or sets the answer to a pre-dispatch event.</summary>
    public HookOutcome PreResult { get; set; } = new(HookOutcomeKind.Allow);

    /// <summary>Gets or sets the answer to a post-dispatch event.</summary>
    public HookOutcome PostResult { get; set; } = new(HookOutcomeKind.Allow);

    /// <summary>Gets or sets whether a pre-dispatch event throws after it is recorded.</summary>
    public bool ThrowOnPre { get; set; }

    /// <summary>Gets or sets whether a post-dispatch event throws after it is recorded.</summary>
    public bool ThrowOnPost { get; set; }

    /// <summary>Gets how many pre-dispatch events were decided.</summary>
    public int PreCalls { get; private set; }

    /// <summary>Gets how many post-dispatch events were decided.</summary>
    public int PostCalls { get; private set; }

    /// <summary>Gets the caller of the last pre-dispatch event.</summary>
    public string? SeenPreCaller { get; private set; }

    /// <summary>Gets the target of the last pre-dispatch event.</summary>
    public string? SeenPreTarget { get; private set; }

    /// <summary>Gets the prompt of the last pre-dispatch event.</summary>
    public string? SeenPrePrompt { get; private set; }

    /// <summary>Gets the caller of the last post-dispatch event.</summary>
    public string? SeenPostCaller { get; private set; }

    /// <summary>Gets the target of the last post-dispatch event.</summary>
    public string? SeenPostTarget { get; private set; }

    /// <summary>Gets the tool output of the last post-dispatch event.</summary>
    public string? SeenPostOutput { get; private set; }

    /// <inheritdoc/>
    public Task<HookOutcome> DecidePreDispatchAsync(
        string caller,
        string? target,
        string prompt,
        KyberWeaveConfig config,
        CancellationToken cancellationToken = default)
    {
        PreCalls++;
        SeenPreCaller = caller;
        SeenPreTarget = target;
        SeenPrePrompt = prompt;
        return ThrowOnPre ? throw new InvalidOperationException("provider is down") : Task.FromResult(PreResult);
    }

    /// <inheritdoc/>
    public Task<HookOutcome> DecidePostDispatchAsync(
        string caller,
        string? target,
        string toolOutput,
        KyberWeaveConfig config,
        CancellationToken cancellationToken = default)
    {
        PostCalls++;
        SeenPostCaller = caller;
        SeenPostTarget = target;
        SeenPostOutput = toolOutput;
        return ThrowOnPost ? throw new InvalidOperationException("provider is down") : Task.FromResult(PostResult);
    }
}
