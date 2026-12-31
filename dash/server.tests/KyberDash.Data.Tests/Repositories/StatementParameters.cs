using System.Text.RegularExpressions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories.Statements;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>Reads what a store statement binds, for the databases that record statements.</summary>
internal static partial class StatementParameters
{
    /// <summary>Returns the statement's values by parameter name.</summary>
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
                .Select(static parameter => (parameter.ParameterName, parameter.Value is DBNull ? null : parameter.Value)),
        ];
    }

    /// <summary>Returns the statement's SQL with each bound parameter written as a literal.</summary>
    /// <param name="statement">Statement to render.</param>
    /// <param name="renderLiteral">Writes one value as a SQL literal.</param>
    /// <returns>The SQL, in one pass so that <c>$session</c> leaves <c>$sessionKeys</c> alone.</returns>
    public static string Render(IStoreStatement statement, Func<object?, string> renderLiteral)
    {
        Dictionary<string, object?> values = Of(statement).ToDictionary(StringComparer.Ordinal);
        return ParameterMarker().Replace(
            StoreStatementText.Of(statement),
            marker => values.TryGetValue(marker.Value, out object? value) ? renderLiteral(value) : marker.Value);
    }

    [GeneratedRegex(@"\$[A-Za-z_]\w*")]
    private static partial Regex ParameterMarker();
}
