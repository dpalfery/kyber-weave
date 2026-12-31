using System.Text.Json;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Arbiter.Hooks.Adapters;

/// <summary>
/// The answers a harness adapter gives when its harness has nothing special to say. An adapter derives from
/// this and overrides what its harness does differently.
/// </summary>
public abstract class HarnessHookAdapter : IHarnessHookAdapter
{
    /// <inheritdoc />
    public abstract string HarnessToken { get; }

    /// <inheritdoc />
    public virtual bool ObservesReturns => true;

    /// <inheritdoc />
    public virtual ModelOverrideCapability ModelOverride => ModelOverrideCapability.Unsupported;

    /// <inheritdoc />
    public virtual string? DisabledAllowDocument => null;

    /// <inheritdoc />
    public abstract bool IsPassThrough(JsonElement payload, string? renderedCaller);

    /// <inheritdoc />
    public virtual string? RepoRootOf(JsonElement payload) => null;

    /// <inheritdoc />
    public virtual string? AnswerWithoutConfig(JsonElement payload, string? renderedCaller) => null;

    /// <inheritdoc />
    public virtual string? AllowDocument(JsonElement payload) => DisabledAllowDocument;

    /// <inheritdoc />
    public virtual HookCoverageQuery? CoverageQuery(JsonElement payload) => null;

    /// <inheritdoc />
    public virtual DispatchClaimKey? ClaimKey(JsonElement payload) => null;

    /// <inheritdoc />
    public virtual string? RenderPromptInsertion(JsonElement payload, string? renderedCaller, HookContext context) => null;

    /// <inheritdoc />
    public abstract Task<string> HandleAsync(
        JsonElement payload,
        string rawJson,
        string? renderedCaller,
        KyberWeaveConfig config,
        HookContext context,
        CancellationToken cancellationToken = default);
}
