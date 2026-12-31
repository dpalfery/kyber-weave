using Microsoft.Data.Sqlite;

namespace KyberDash.Core.Repositories;

/// <summary>
/// One statement the store runs. Its SQL is a constant in the <c>StoreSql</c> attribute of its type, and its
/// values are typed properties bound as parameters.
/// </summary>
public interface IStoreStatement
{
    /// <summary>Binds the statement's values. A statement without values keeps this default.</summary>
    /// <param name="parameters">Parameters of the command that runs the statement.</param>
    void Bind(SqliteParameterCollection parameters)
    {
    }
}
