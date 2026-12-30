using KyberDash.Core.Resilience;

namespace KyberDash.Data.Repositories;

/// <summary>Builds the database the store lives in, so that wiring can be tested without opening a file.</summary>
/// <param name="databasePath">Database file path.</param>
/// <param name="circuitBreaker">Circuit breaker guarding the database.</param>
/// <param name="fileSystem">Filesystem seam.</param>
internal delegate IStoreDatabase StoreDatabaseFactory(
    string databasePath,
    ICircuitBreaker circuitBreaker,
    IRelationalStoreFileSystem fileSystem);
