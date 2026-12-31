using KyberDash.Core.Repositories;

namespace KyberDash.Data.Repositories;

/// <summary>Runs the store's writes, one at a time, against an open store.</summary>
internal interface IStoreTransactions
{
    /// <summary>Runs the statements as one write: all of them take effect, or none.</summary>
    /// <param name="statements">Statements to run in order.</param>
    /// <returns>How many rows the statements changed. It holds only when each is an INSERT, UPDATE or DELETE.</returns>
    int Execute(IReadOnlyList<IStoreStatement> statements);
}
