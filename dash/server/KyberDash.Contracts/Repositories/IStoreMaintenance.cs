using KyberDash.Domain;

namespace KyberDash.Contracts.Repositories;

/// <summary>What an operator tool needs to know about, and do to, the store's file.</summary>
public interface IStoreMaintenance
{
    /// <summary>Full path to the SQLite database file.</summary>
    string DatabasePath { get; }

    /// <summary>Details of the most recent older-schema rebuild, or <see langword="null"/> when none occurred.</summary>
    StoreRebuildInfo? LastRebuildInfo { get; }

    /// <summary>Atomically claims and clears the pending post-rebuild re-import flag.</summary>
    /// <returns><see langword="true"/> when a re-import was pending; otherwise <see langword="false"/>.</returns>
    bool TryTakePendingRebuildReingest();

    /// <summary>Compacts the store's file, returning the pages deleted records left behind.</summary>
    void Vacuum();
}
