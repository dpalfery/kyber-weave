using KyberDash.Contracts.Repositories;
using KyberDash.Data.Repositories.Statements;

namespace KyberDash.Data.Repositories;

/// <summary>Reads which models ran without a context size from the tool.</summary>
internal sealed class ModelUsageReader : IModelUsageReader
{
    private readonly IStoreDatabase database;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    public ModelUsageReader(IStoreDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        this.database = database;
    }

    /// <inheritdoc />
    public IReadOnlyList<UnsizedModelUse> ListUnsizedModelUse() =>
        database.QueryRows(
            new UnsizedModelUses(),
            static reader => new UnsizedModelUse(
                reader.GetString(reader.GetOrdinal("harness_id")),
                reader.GetString(reader.GetOrdinal("model_id")),
                reader.GetString(reader.GetOrdinal("session_key"))));
}
