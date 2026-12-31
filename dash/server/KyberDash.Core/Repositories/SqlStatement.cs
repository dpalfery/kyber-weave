using Microsoft.Data.Sqlite;

namespace KyberDash.Core.Repositories;

/// <summary>
/// A statement whose SQL is text. It serves only the store classes that do not have a statement type per
/// query yet; new code declares an <see cref="IStoreStatement"/> whose SQL is fixed.
/// </summary>
/// <param name="Sql">SQL text whose values are supplied as <c>$name</c> parameters.</param>
/// <param name="Parameters">Parameter values keyed by their <c>$name</c> marker.</param>
public record SqlStatement(string Sql, IReadOnlyDictionary<string, object?> Parameters) : IStoreStatement
{
    /// <summary>SQL text whose values are supplied as <c>$name</c> parameters.</summary>
    public string Sql { get; init; } = Sql ?? throw new ArgumentNullException(nameof(Sql));

    /// <summary>Parameter values keyed by their <c>$name</c> marker.</summary>
    public IReadOnlyDictionary<string, object?> Parameters { get; init; } = Parameters ?? throw new ArgumentNullException(nameof(Parameters));

    /// <summary>Creates a statement that binds no parameters.</summary>
    /// <param name="sql">SQL text to execute.</param>
    public static SqlStatement Of(string sql) => new(sql, new Dictionary<string, object?>(StringComparer.Ordinal));

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        foreach (KeyValuePair<string, object?> parameter in Parameters)
        {
            parameters.AddWithValue(parameter.Key, parameter.Value ?? DBNull.Value);
        }
    }
}
