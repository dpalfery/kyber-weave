using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>Reads what a store statement binds, for the databases that record statements.</summary>
internal static class StatementParameters
{
    /// <summary>Returns the statement's values by parameter name, longest name first.</summary>
    /// <param name="statement">Statement to bind.</param>
    /// <returns>Name and value of each parameter; a SQL NULL is <see langword="null"/>.</returns>
    public static IReadOnlyList<(string Name, object? Value)> Of(IStoreStatement statement)
    {
        SqliteProvider.EnsureInitialized();
        using SqliteCommand command = new();
        statement.Bind(command.Parameters);
        return
        [
            .. command.Parameters.Cast<SqliteParameter>()
                .OrderByDescending(static parameter => parameter.ParameterName.Length)
                .Select(static parameter => (parameter.ParameterName, parameter.Value is DBNull ? null : parameter.Value)),
        ];
    }
}
