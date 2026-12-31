using KyberDash.Core.Repositories;
using KyberDash.Domain.Schema;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>
/// Creates tables of the schema catalog that do not exist yet. Table names cannot be parameters, so it takes
/// catalog definitions, never text, and <see cref="SchemaDdlGenerator"/> writes its SQL.
/// </summary>
internal sealed class CreateTablesStatement : IStoreStatement
{
    private CreateTablesStatement(string sql) => Sql = sql;

    /// <summary>The generated DDL.</summary>
    public string Sql { get; }

    /// <summary>Creates every table of the catalog.</summary>
    /// <returns>The statement.</returns>
    public static CreateTablesStatement ForCatalog() => new(SchemaDdlGenerator.GenerateSchemaDdl());

    /// <summary>Creates one table.</summary>
    /// <param name="table">Definition the catalog holds.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException">The catalog does not hold <paramref name="table"/>.</exception>
    public static CreateTablesStatement For(TableDefinition table) =>
        new(SchemaDdlGenerator.GenerateTableDdl(StoredTableStatement.RequireCatalogTable(table)));
}
