using KyberWeave.Core.Arbiter;

namespace KyberWeave.Domain.Arbiter;

/// <summary>The merged Arbiter provider together with whether the per-user override supplied its endpoint.</summary>
/// <param name="Provider">The effective provider configuration after applying any override.</param>
/// <param name="EndpointOverridden">
/// <see langword="true"/> when the per-user override explicitly supplied <c>provider.endpoint</c>;
/// otherwise <see langword="false"/>.
/// </param>
public sealed record ArbiterUserProviderResolution(
    ArbiterProviderConfig Provider,
    bool EndpointOverridden)
{
    /// <summary>
    /// Gets the endpoint the per-user override named, or null when it named none. Its origin is the only one besides
    /// TypeSafe's that the environment key may serve, and it answers the same whether the override was applied to the
    /// repository's provider or to one it had already been merged into.
    /// </summary>
    public string? OverrideEndpoint => EndpointOverridden ? Provider.Endpoint : null;
}
