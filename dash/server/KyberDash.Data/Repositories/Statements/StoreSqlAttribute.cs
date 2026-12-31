namespace KyberDash.Data.Repositories.Statements;

/// <summary>
/// Holds the SQL of a store statement. An attribute argument is a compile-time constant, so text made at run
/// time cannot become part of it.
/// </summary>
/// <param name="sql">SQL text whose values are supplied as <c>$name</c> parameters.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class StoreSqlAttribute(string sql) : Attribute
{
    /// <summary>SQL text whose values are supplied as <c>$name</c> parameters.</summary>
    public string Sql { get; } = sql;
}
