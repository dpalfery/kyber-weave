using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Arbiter;
using KyberWeave.Domain.Arbiter;

namespace KyberWeave.Tests.Fakes;

/// <summary>The one fake for <see cref="IArbiterUserSettings"/>: returns the repository provider unchanged, so no home directory is read.</summary>
/// <remarks>A test that models an override assigns <see cref="Override"/> to the provider the merge produces.</remarks>
internal sealed class FakeArbiterUserSettings : IArbiterUserSettings
{
    /// <summary>The provider the override produces; null leaves the repository provider unchanged.</summary>
    public Func<ArbiterProviderConfig, string, ArbiterProviderConfig>? Override { get; init; }

    /// <summary>
    /// Overrides the inferred <see cref="ArbiterUserProviderResolution.EndpointOverridden"/> flag;
    /// when null, inferred: the override named the endpoint when it changed it, and still does when asked again
    /// about a provider it was already merged into, as the real file does. Set it when the first provider asked about
    /// already has the endpoint the override names, which cannot be inferred.
    /// </summary>
    public bool? EndpointOverridden { get; init; }

    private readonly HashSet<(string Home, string Endpoint)> _named = [];

    /// <summary>The home directories the factory asked about, in order.</summary>
    public List<string> Asked { get; } = [];

    /// <inheritdoc />
    public ArbiterProviderConfig ApplyTo(ArbiterProviderConfig repository, string homeDirectory) =>
        Resolve(repository, homeDirectory).Provider;

    /// <inheritdoc />
    public ArbiterUserProviderResolution Resolve(ArbiterProviderConfig repository, string homeDirectory)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(homeDirectory);
        Asked.Add(homeDirectory);
        if (Override is null)
        {
            return new ArbiterUserProviderResolution(repository, EndpointOverridden ?? false);
        }

        ArbiterProviderConfig merged = Override(repository, homeDirectory);
        if (!ArbiterUserSettings.EndpointsEqual(merged.Endpoint, repository.Endpoint))
        {
            _ = _named.Add((homeDirectory, merged.Endpoint.Trim()));
        }

        bool endpointOverridden = EndpointOverridden ?? _named.Contains((homeDirectory, merged.Endpoint.Trim()));
        return new ArbiterUserProviderResolution(merged, endpointOverridden);
    }
}
