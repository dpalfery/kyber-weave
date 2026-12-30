namespace KyberDash.Core.Repositories;

/// <summary>A parameterized SQLite statement and the named parameters bound to it.</summary>
/// <param name="Sql">SQL text whose values are supplied as <c>$name</c> parameters.</param>
/// <param name="Parameters">Parameter values keyed by their <c>$name</c> marker.</param>
public record SqlStatement(string Sql, IReadOnlyDictionary<string, object?> Parameters)
{
    /// <summary>Creates a statement that binds no parameters.</summary>
    /// <param name="sql">SQL text to execute.</param>
    public static SqlStatement Of(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        return new SqlStatement(sql, new Dictionary<string, object?>(StringComparer.Ordinal));
    }
}
