using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Core.Resilience;
using KyberDash.Data.Repositories;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>
/// Health and integrity diagnostics for the relational store
/// (<c>kyberdash doctor</c>, <c>kyberdash kyber vacuum</c>).
/// </summary>
/// <remarks>
/// <para>
/// The report surfaces <see cref="DoctorDiagnosticsReport.LastRebuild"/> so an operator whose
/// history vanished sees that the store rebuilt itself from an older schema — and which history
/// classes did not survive — instead of diagnosing an empty store from scratch.
/// </para>
/// <para>
/// The circuit-breaker state is reported verbatim rather than translated into a boolean health
/// verdict: an operator diagnosing a store whose breaker is half-open needs to see that word, and an
/// <c>isolated</c> breaker is a deliberate maintenance state, not a failure this service can judge.
/// </para>
/// <para>
/// <c>RunVacuum</c> delegates to <see cref="IStoreMaintenance.Vacuum"/>, which checkpoints the
/// write-ahead log and rebuilds the file to reclaim the pages freed by deleted records. A store
/// that is in memory or a substitute has nothing to compact, so the command leaves it untouched
/// and reports that vacuum does not apply rather than a compaction that never ran. Such a store also
/// reports an empty database path.
/// </para>
/// </remarks>
public class DoctorService : IDoctorService
{
    private readonly IRelationalStoreReader reader;
    private readonly ICircuitBreaker circuitBreaker;
    private readonly IStoreMaintenance? maintenance;

    /// <summary>
    /// Initializes a new <see cref="DoctorService"/>.
    /// </summary>
    /// <param name="reader">Relational reader counting the store's records, sessions, and harnesses.</param>
    /// <param name="circuitBreaker">Circuit breaker guarding store calls.</param>
    /// <param name="maintenance">The store's file, or <see langword="null"/> when the store has none to report on or compact.</param>
    public DoctorService(IRelationalStoreReader reader, ICircuitBreaker circuitBreaker, IStoreMaintenance? maintenance = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(circuitBreaker);

        this.reader = reader;
        this.circuitBreaker = circuitBreaker;
        this.maintenance = maintenance;
    }

    /// <inheritdoc />
    public DoctorDiagnosticsReport RunDiagnostics() =>
        new(
            DatabasePath: maintenance?.DatabasePath ?? string.Empty,
            Records: reader.CountRecords(),
            Sessions: reader.Sessions().Count,
            ObservedHarnesses: reader.Harnesses(),
            CircuitBreakerState: DescribeState(circuitBreaker.State),
            LastRebuild: maintenance?.LastRebuildInfo is { } rebuild
                ? new StoreRebuildSummary(
                    rebuild.DatabasePath,
                    rebuild.OldSchemaVersion,
                    rebuild.NewSchemaVersion,
                    rebuild.SettingsResetToDefaults,
                    rebuild.UnrecoverableHistoryClasses,
                    rebuild.ReingestTriggered)
                : null);

    /// <inheritdoc />
    public bool RunVacuum()
    {
        if (maintenance is null)
        {
            return false;
        }

        maintenance.Vacuum();
        return true;
    }

    /// <summary>Renders a breaker state as the lowercase wire string reported in diagnostics.</summary>
    /// <param name="state">Circuit breaker state.</param>
    /// <returns>The wire string (<c>closed</c>, <c>open</c>, <c>half-open</c>, or <c>isolated</c>).</returns>
    public static string DescribeState(DashCircuitState state) =>
        state switch
        {
            DashCircuitState.Open => "open",
            DashCircuitState.HalfOpen => "half-open",
            DashCircuitState.Isolated => "isolated",
            _ => "closed",
        };
}
