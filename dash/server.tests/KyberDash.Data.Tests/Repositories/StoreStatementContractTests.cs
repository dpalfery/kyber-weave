using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain.Schema;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// Pins that the store's SQL is fixed when it is compiled: every statement type carries its text in an
/// attribute, prepares against the schema and binds what the text names, and only listed files still use text.
/// </summary>
public sealed partial class StoreStatementContractTests
{
    /// <summary>The types that are allowed to make their own SQL, because it names tables or is not moved yet.</summary>
    private static readonly Type[] TypesWithoutFixedSql =
    [
        typeof(CreateTablesStatement),
        typeof(SqlStatement),
        typeof(StoredTableStatement),
    ];

    /// <summary>The files that still hand SQL text to the database. A file leaves this list when it is moved.</summary>
    private static readonly string[] FilesWithTextSql =
    [
        "OperationalStore.cs",
        "ProjectionStore.cs",
        "ProjectionWriteSql.cs",
        "RecordContentSql.cs",
        "RecordWriter.cs",
        "RequestContentStore.cs",
        "StoreWriteMarker.cs",
    ];

    /// <summary>The files that define the text path and go away with it.</summary>
    private static readonly string[] FilesOfTheTextPath =
    [
        "SqlStatement.cs",
        "SqlText.cs",
        "StoreStatementText.cs",
        "TextSqlQueries.cs",
    ];

    /// <summary>Every statement type with fixed SQL.</summary>
    public static TheoryData<Type> FixedStatements => [.. StatementTypes().Except(TypesWithoutFixedSql)];

    [Fact]
    public void OnlyTheListedTypesMakeTheirOwnSql() =>
        Assert.Equal(
            TypesWithoutFixedSql.OrderBy(static type => type.Name, StringComparer.Ordinal),
            StatementTypes()
                .Where(static type => type.GetCustomAttribute<StoreSqlAttribute>() is null)
                .OrderBy(static type => type.Name, StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(FixedStatements))]
    public void AFixedStatement_PreparesAndBindsExactlyWhatItsSqlNames(Type type)
    {
        IStoreStatement statement = WithSampleValues(type);
        using SqliteConnection connection = OpenEmptyStore();
        using SqliteCommand command = Command(connection, StoreStatementText.Of(statement));
        statement.Bind(command.Parameters);

        command.Prepare();

        Assert.True(type.IsSealed);
        Assert.Equal(
            ParameterMarker().Matches(command.CommandText).Select(static match => match.Value).Distinct().Order(StringComparer.Ordinal),
            command.Parameters.Cast<SqliteParameter>().Select(static parameter => parameter.ParameterName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AStatementWithoutFixedSql_IsRefused() =>
        Assert.Throws<InvalidOperationException>(() => StoreStatementText.Of(new StatementWithoutSql()));

    [Fact]
    public void ATableTheCatalogDoesNotHold_IsRefused()
    {
        TableDefinition listed = RelationalSchemaCatalog.GetTable("session");
        TableDefinition renamed = listed with { Name = "session; DROP TABLE session" };
        TableDefinition copied = listed with { };
        ColumnDefinition foreignColumn = RelationalSchemaCatalog.GetTable("source_checkpoint").Columns[0];

        Assert.All((TableDefinition[])[renamed, copied], static table =>
        {
            Assert.Throws<ArgumentException>(() => StoredTableStatement.CanRead(table));
            Assert.Throws<ArgumentException>(() => StoredTableStatement.Count(table, "sess-1"));
            Assert.Throws<ArgumentException>(() => StoredTableStatement.Columns(table, table.Columns, "sess-1"));
            Assert.Throws<ArgumentException>(() => StoredTableStatement.Page(table, "sess-1", 1, 0));
            Assert.Throws<ArgumentException>(() => CreateTablesStatement.For(table));
        });
        Assert.Throws<ArgumentException>(() => StoredTableStatement.Columns(listed, [foreignColumn], "sess-1"));
        Assert.Throws<ArgumentException>(() => StoredTableStatement.Columns(listed, [], "sess-1"));
    }

    [Fact]
    public void AnEmptyKey_IsRefusedAndAQuoteIsKept()
    {
        const string quoted = "x' OR '1'='1";

        Assert.Throws<ArgumentException>(() => new ProjectedSessionIds { SessionKeys = ["sess-1", string.Empty] });
        Assert.Throws<ArgumentException>(() => StoredTableStatement.Count(RelationalSchemaCatalog.GetTable("session"), string.Empty));
        Assert.Equal([quoted], new ProjectedSessionIds { SessionKeys = [quoted] }.SessionKeys);
    }

    [Fact]
    public void AScopeOrPageThatIsNotValid_IsRefused()
    {
        Assert.Null(RecordScope.Of(spanId: null, sessionKey: null));
        Assert.Throws<ArgumentException>(() => RecordScope.Of(string.Empty, sessionKey: null));
        Assert.Throws<ArgumentException>(() => RecordScope.Of("span-1", string.Empty));
        Assert.Throws<ArgumentException>(() => RecordScope.Sessions(["sess-1", string.Empty]));
        Assert.Throws<ArgumentException>(() => RecordScope.Span(string.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PageWindow(page: 0, limit: 25));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PageWindow(page: 1, limit: 0));
    }

    [Fact]
    public void APageBeyondTheIntegerRange_KeepsItsOffset()
    {
        using SqliteCommand command = new();
        new PageWindow(int.MaxValue, limit: 200).Bind(command.Parameters);

        Assert.Equal((int.MaxValue - 1L) * 200, command.Parameters["$offset"].Value);
    }

    [Fact]
    public void OnlyTheListedFilesHandSqlTextToTheDatabase() =>
        Assert.Equal(
            FilesWithTextSql.Concat(FilesOfTheTextPath).Order(StringComparer.Ordinal),
            ProductFilesMatching(TextSql()));

    [Fact]
    public void OnlyTheListedFilesSetCommandText() =>
        Assert.Equal(
            ["MicrosoftDataSqliteHarnessSource.cs", "SqliteProvider.cs", "SqliteStoreDatabase.cs"],
            ProductFilesMatching(SetsCommandText()));

    [GeneratedRegex(@"\$[A-Za-z_]\w*")]
    private static partial Regex ParameterMarker();

    [GeneratedRegex(@"\b(SqlStatement|SqlBatch|TextSql\w*)\b")]
    private static partial Regex TextSql();

    [GeneratedRegex(@"\bCommandText\s*=[^=]|new SqliteCommand\(\s*[^)\s]")]
    private static partial Regex SetsCommandText();

    private static IEnumerable<Type> StatementTypes() =>
        ((Assembly[])[typeof(IStoreStatement).Assembly, typeof(StoreLifecycle).Assembly])
            .SelectMany(static assembly => assembly.GetTypes())
            .Where(static type => type.IsClass && typeof(IStoreStatement).IsAssignableFrom(type));

    /// <summary>Makes a statement and sets each property to a valid value of its type.</summary>
    private static IStoreStatement WithSampleValues(Type type)
    {
        object statement = RuntimeHelpers.GetUninitializedObject(type);
        foreach (PropertyInfo property in type.GetProperties().Where(static property => property.CanWrite))
        {
            property.SetValue(statement, SampleOf(property.PropertyType));
        }

        return (IStoreStatement)statement;
    }

    private static object SampleOf(Type type) =>
        type == typeof(string) ? "sample"
        : type == typeof(IReadOnlyCollection<string>) ? new[] { "sample" }
        : type == typeof(RecordScope) ? RecordScope.Sessions(["sample"])
        : type == typeof(PageWindow) ? new PageWindow(page: 2, limit: 25)
        : Convert.ChangeType(1, Nullable.GetUnderlyingType(type) ?? type, CultureInfo.InvariantCulture);

    /// <summary>
    /// Opens a store with the current tables, and the version table of a store older than them, which one
    /// statement reads.
    /// </summary>
    private static SqliteConnection OpenEmptyStore()
    {
        SqliteProvider.EnsureInitialized();
        SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using SqliteCommand create = Command(
            connection,
            SchemaDdlGenerator.GenerateSchemaDdl() + "CREATE TABLE metadata (key TEXT, value TEXT);");
        create.ExecuteNonQuery();
        return connection;
    }

    // slopwatch-ignore: SW002 CA2100 suppressed because the text is a statement's constant or the generated schema
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test prepares the store's own statements.")]
    private static SqliteCommand Command(SqliteConnection connection, string sql)
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return command;
    }

    private static IEnumerable<string> ProductFilesMatching(Regex pattern) =>
        Directory.EnumerateFiles(FindServerRoot(), "*.cs", SearchOption.AllDirectories)
            .Where(static file => !file.Split(Path.DirectorySeparatorChar).Any(static part => part is "obj" or "bin"))
            .Where(file => pattern.IsMatch(File.ReadAllText(file)))
            .Select(static file => Path.GetFileName(file))
            .Order(StringComparer.Ordinal);

    private static string FindServerRoot()
    {
        for (string? current = AppContext.BaseDirectory; current is not null; current = Path.GetDirectoryName(current))
        {
            string server = Path.Combine(current, "dash", "server");
            if (Directory.Exists(Path.Combine(server, "KyberDash.Data")))
            {
                return server;
            }
        }

        throw new InvalidOperationException("Could not locate the repository root from the test binary directory.");
    }

    private sealed record StatementWithoutSql : IStoreStatement;
}
