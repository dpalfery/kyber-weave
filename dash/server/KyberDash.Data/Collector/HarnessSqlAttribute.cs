namespace KyberDash.Data.Collector.Sources;

/// <summary>
/// Holds the SQL of a harness query. An attribute argument is a compile-time constant, so text made at run
/// time cannot become part of it.
/// </summary>
/// <param name="sql">SELECT text whose values are supplied as <c>$name</c> parameters.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class HarnessSqlAttribute(string sql) : Attribute
{
    /// <summary>SELECT text whose values are supplied as <c>$name</c> parameters.</summary>
    public string Sql { get; } = sql;
}
