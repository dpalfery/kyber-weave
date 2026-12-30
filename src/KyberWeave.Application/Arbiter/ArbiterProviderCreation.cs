using KyberWeave.Core.Arbiter.Providers;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Contracts.Services;

namespace KyberWeave.Core.Arbiter;

/// <summary>The provider a dry run asks, with the resolver it asks for its key.</summary>
/// <param name="Provider">The provider; ownership transfers to the caller.</param>
/// <param name="KeyResolver">The resolver the provider asks for its key.</param>
public sealed record ArbiterProviderCreation(
    IArbiterProvider Provider,
    Func<Uri, CancellationToken, Task<string?>> KeyResolver) : IArbiterProviderCreation;
