namespace KyberDash.Data.Collector.Sources;

/// <summary>
/// Consumer-facing contract for the registry of local and OTLP harness source readers.
/// </summary>
/// <remarks>
/// The registry assembles its readers internally; consumers resolve, inspect, and discover through
/// this interface so they never depend on the concrete <see cref="HarnessSourceRegistry"/>.
/// </remarks>
public interface IHarnessSourceRegistry
{
    /// <summary>Resolves registration metadata for <paramref name="harnessId"/> after alias folding, or <see langword="null"/> when unknown or excluded.</summary>
    HarnessSourceRegistration? Resolve(string harnessId);

    /// <summary>Returns the evidenced <see cref="IHarnessSourceReader"/> for <paramref name="harnessId"/>, or <see langword="null"/> when excluded, unevidenced, or unknown.</summary>
    IHarnessSourceReader? GetReader(string harnessId);

    /// <summary>Harness ids whose local files this registry can read, in discovery order.</summary>
    IReadOnlyList<string> LocalHarnessIds { get; }

    /// <summary>Discovers all evidenced local source units and any <c>zcode</c> unevidenced database diagnostics under <paramref name="context"/>.</summary>
    SourceDiscoveryResult DiscoverAll(SourceDiscoveryContext context);

    /// <summary>Discovers source units or unevidenced diagnostics for a single <paramref name="harnessId"/> under <paramref name="context"/>.</summary>
    SourceDiscoveryResult DiscoverForHarness(string harnessId, SourceDiscoveryContext context);

    /// <summary>Returns <see langword="true"/> when <paramref name="harnessId"/> belongs to the BL-3 excluded set.</summary>
    bool IsExcluded(string harnessId);

    /// <summary>Returns <see langword="true"/> when <paramref name="harnessId"/> is registered as OTLP-only.</summary>
    bool IsOtlpOnly(string harnessId);
}
