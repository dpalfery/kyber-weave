using KyberWeave.Core.Configuration;

namespace KyberWeave.Arbiter.Hooks;

/// <summary>One sub-agent dispatch as a harness's hook event names it.</summary>
/// <param name="Harness">The harness token.</param>
/// <param name="Caller">The dispatching agent.</param>
/// <param name="Target">The dispatched agent, or null when the event names none.</param>
/// <param name="Prompt">The dispatch prompt.</param>
/// <param name="ToolCallId">The harness's call id, or null when it documents none.</param>
/// <param name="SessionId">The harness's session id, or null.</param>
internal sealed record HookDispatch(
    string Harness,
    string Caller,
    string? Target,
    string Prompt,
    string? ToolCallId,
    string? SessionId);

/// <summary>Asks the decision engine about a dispatch, with the event's context when the engine reads it.</summary>
internal static class HookDispatchDecisions
{
    /// <summary>Judges the dispatch before it runs.</summary>
    /// <param name="engine">The decision engine.</param>
    /// <param name="dispatch">The dispatch.</param>
    /// <param name="config">The host configuration.</param>
    /// <param name="context">The hook invocation.</param>
    /// <param name="dispatchModel">The model the dispatch asks for, or null.</param>
    /// <param name="deliveredPrompt">The prompt the worker will run when the hook replaced it, or null.</param>
    /// <param name="cancellationToken">Cancels the decision.</param>
    internal static Task<HookOutcome> DecidePreAsync(
        this IHookDecisionEngine engine,
        HookDispatch dispatch,
        KyberWeaveConfig config,
        HookContext context,
        string? dispatchModel = null,
        string? deliveredPrompt = null,
        CancellationToken cancellationToken = default) =>
        engine is IContextualHookDecisionEngine contextual
            ? contextual.DecidePreDispatchAsync(
                dispatch.Harness, dispatch.Caller, dispatch.Target, dispatch.Prompt, config, context,
                dispatch.ToolCallId, dispatch.SessionId, dispatchModel, deliveredPrompt, cancellationToken)
            : engine.DecidePreDispatchAsync(
                dispatch.Caller, dispatch.Target, dispatch.Prompt, config, cancellationToken);

    /// <summary>Judges the dispatch's return.</summary>
    /// <param name="engine">The decision engine.</param>
    /// <param name="dispatch">The dispatch that returned.</param>
    /// <param name="toolOutput">The return text.</param>
    /// <param name="config">The host configuration.</param>
    /// <param name="context">The hook invocation.</param>
    /// <param name="cancellationToken">Cancels the decision.</param>
    internal static Task<HookOutcome> DecidePostAsync(
        this IHookDecisionEngine engine,
        HookDispatch dispatch,
        string toolOutput,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken) =>
        engine is IContextualHookDecisionEngine contextual
            ? contextual.DecidePostDispatchAsync(
                dispatch.Harness, dispatch.Caller, dispatch.Target, dispatch.Prompt, toolOutput, config, context,
                dispatch.ToolCallId, dispatch.SessionId, cancellationToken)
            : engine.DecidePostDispatchAsync(
                dispatch.Caller, dispatch.Target, toolOutput, config, cancellationToken);
}
