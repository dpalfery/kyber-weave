using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain.Schema;
using Microsoft.Data.Sqlite;
using SQLitePCL;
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

    /// <summary>
    /// The files in <c>KyberDash.Data/Repositories</c> that still hand SQL text to the database. A file leaves this
    /// list when it is moved.
    /// </summary>
    private static readonly string[] FilesWithTextSql =
    [
        "OperationalStore.cs",
        "ProjectionStore.cs",
        "ProjectionWriteSql.cs",
        "RecordContentSql.cs",
        "RecordDetailReader.cs",
        "RecordWriter.cs",
        "RequestContentStore.cs",
        "SessionRecordReader.cs",
        "SessionSectionReader.cs",
        "SessionSpans.cs",
        "SessionToolReader.cs",
        "StoreWriteMarker.cs",
    ];

    /// <summary>The files that define the text path and go away with it.</summary>
    private static readonly string[] FilesOfTheTextPath =
    [
        "KyberDash.Core/Repositories/SqlStatement.cs",
        "KyberDash.Data/Repositories/SqlText.cs",
        "KyberDash.Data/Repositories/Statements/StoreStatementText.cs",
        "KyberDash.Data/Repositories/TextSql/TextSqlQueries.cs",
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
        (IStoreStatement statement, Dictionary<string, object?> expected) = WithSampleValues(type);
        using SqliteConnection connection = OpenEmptyStore();
        using SqliteCommand command = Command(connection, statement);

        command.Prepare();

        Assert.True(type.IsSealed);
        Assert.Equal(ParametersSqliteReads(connection, command.CommandText), command.Parameters.Cast<SqliteParameter>().Select(static parameter => parameter.ParameterName).ToHashSet());
        Assert.Equal(expected, StatementParameters.Of(statement).ToDictionary());
        Assert.All(command.Parameters.Cast<SqliteParameter>(), static parameter => Assert.Equal(ColumnTypeOf(parameter.Value), parameter.SqliteType));
        Assert.DoesNotMatch(@"(?i)json_each\s*\((?!\$)", command.CommandText);
    }

    [Theory]
    [MemberData(nameof(FixedStatements))]
    public void AListOfKeys_RefusesAnEmptyKeyAndIsCopied(Type type) =>
        Assert.All(type.GetProperties().Where(static property => property.PropertyType == typeof(IReadOnlyCollection<string>)), property =>
        {
            object statement = RuntimeHelpers.GetUninitializedObject(type);
            List<string> keys = ["sess-1"];
            property.SetValue(statement, keys);
            keys.Add(string.Empty);

            Assert.Equal(["sess-1"], (IReadOnlyCollection<string>?)property.GetValue(statement));
            Assert.IsType<ArgumentException>(Assert.Throws<TargetInvocationException>(() => property.SetValue(statement, keys)).InnerException);
        });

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
        Assert.Throws<ArgumentNullException>(() => StoredTableStatement.Columns(listed, null!, "sess-1"));
        Assert.Throws<ArgumentNullException>(() => StoredTableStatement.Count(null!, "sess-1"));
    }

    [Fact]
    public void ANumberOutOfRange_IsRefused()
    {
        TableDefinition table = RelationalSchemaCatalog.GetTable("session");

        Assert.Throws<ArgumentOutOfRangeException>(() => StoredTableStatement.Page(table, "sess-1", limit: 0, offset: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => StoredTableStatement.Page(table, "sess-1", limit: -1, offset: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => StoredTableStatement.Page(table, "sess-1", limit: 1, offset: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new StampVersions { SchemaVersion = 0, DetectorVersion = 1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new StampVersions { SchemaVersion = 1, DetectorVersion = -1 });
    }

    [Fact]
    public void AnEmptyKey_IsRefusedAndAQuoteIsKept()
    {
        const string quoted = "x' OR '1'='1";

        Assert.Throws<ArgumentException>(() => StoredTableStatement.Count(RelationalSchemaCatalog.GetTable("session"), string.Empty));
        Assert.Equal([quoted], new ProjectedSessionIds { SessionKeys = [quoted] }.SessionKeys);
    }

    [Fact]
    public void OnlyTheListedFilesHandSqlTextToTheDatabase() =>
        Assert.Equal(
            FilesWithTextSql.Select(static file => "KyberDash.Data/Repositories/" + file).Concat(FilesOfTheTextPath).Order(StringComparer.Ordinal),
            ProductFilesMatching(TextSql()));

    [Fact]
    public void OnlyTheListedFilesSetCommandText() =>
        Assert.Equal(
            [
                "KyberDash.Core/Repositories/SqliteProvider.cs",
                "KyberDash.Data/Collector/MicrosoftDataSqliteHarnessSource.cs",
                "KyberDash.Data/Repositories/SqliteStoreDatabase.cs",
            ],
            ProductFilesMatching(SetsCommandText()));

    [Theory]
    [InlineData("command.CommandText = sql;")]
    [InlineData("command.CommandText += sql;")]
    [InlineData("new SqliteCommand { CommandText = sql }")]
    [InlineData("new SqliteCommand(sql, connection)")]
    [InlineData("new Microsoft.Data.Sqlite.SqliteCommand(sql)")]
    [InlineData("using SqliteCommand command = new(sql, connection);")]
    public void EveryWayToSetCommandText_IsFound(string code) => Assert.Matches(SetsCommandText(), code);

    [GeneratedRegex(@"\b(SqlStatement|SqlBatch|TextSql\w*)\b")]
    private static partial Regex TextSql();

    [GeneratedRegex(@"\bCommandText\s*(?:\+|\?\?)?=[^=]|\bnew\s+(?:[\w.:]+\.)?SqliteCommand\(\s*[^)\s]|\bSqliteCommand\s+\w+\s*=\s*new\(\s*[^)\s]")]
    private static partial Regex SetsCommandText();

    /// <summary>
    /// The statement types the store can run, nested ones included. <see cref="StoreStatementText"/> refuses a type of
    /// any other product assembly, because the attribute is internal to the data assembly.
    /// </summary>
    private static IEnumerable<Type> StatementTypes() =>
        ((Assembly[])[typeof(IStoreStatement).Assembly, typeof(StoreLifecycle).Assembly])
            .SelectMany(static assembly => assembly.GetTypes())
            .Where(static type => !type.IsInterface && typeof(IStoreStatement).IsAssignableFrom(type));

    /// <summary>
    /// Makes a statement whose properties all have different values, with what it must bind for them: each
    /// property binds the parameter of its own name.
    /// </summary>
    private static (IStoreStatement Statement, Dictionary<string, object?> Expected) WithSampleValues(Type type)
    {
        object statement = RuntimeHelpers.GetUninitializedObject(type);
        Dictionary<string, object?> expected = [];
        int number = 1;
        foreach (PropertyInfo property in type.GetProperties().Where(static property => property.CanWrite))
        {
            (object value, object bound) = SampleOf(property.PropertyType, ++number);
            property.SetValue(statement, value);
            expected.Add("$" + JsonNamingPolicy.CamelCase.ConvertName(property.Name), bound);
        }

        return ((IStoreStatement)statement, expected);
    }

    /// <summary>Makes a value of a property type, and the value a parameter holds for it.</summary>
    private static (object Value, object Bound) SampleOf(Type type, int number)
    {
        if (type == typeof(IReadOnlyCollection<string>))
        {
            return ((string[])[$"first-{number}", $"second-{number}"], $"[\"first-{number}\",\"second-{number}\"]");
        }

        object value = type == typeof(string)
            ? $"sample-{number}"
            : Convert.ChangeType(number, Nullable.GetUnderlyingType(type) ?? type, CultureInfo.InvariantCulture);
        return (value, value);
    }

    private static SqliteType ColumnTypeOf(object? value) => value switch
    {
        string => SqliteType.Text,
        double => SqliteType.Real,
        _ => SqliteType.Integer,
    };

    /// <summary>
    /// Asks SQLite which parameters a text has. Unlike a search of the text, it does not count a name inside a
    /// string or a comment.
    /// </summary>
    private static HashSet<string> ParametersSqliteReads(SqliteConnection connection, string sql)
    {
        HashSet<string> names = [];
        for (string rest = sql; !string.IsNullOrWhiteSpace(rest);)
        {
            Assert.Equal(raw.SQLITE_OK, raw.sqlite3_prepare_v2(connection.Handle, rest, out sqlite3_stmt statement, out rest));
            using (statement)
            {
                names.UnionWith(Enumerable.Range(1, raw.sqlite3_bind_parameter_count(statement)).Select(index => raw.sqlite3_bind_parameter_name(statement, index).utf8_to_string()));
            }
        }

        return names;
    }

    /// <summary>
    /// Opens a store with the current tables, and the version table of a store older than them, which one
    /// statement reads.
    /// </summary>
    private static SqliteConnection OpenEmptyStore()
    {
        SqliteProvider.EnsureInitialized();
        SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        foreach (IStoreStatement create in (IStoreStatement[])[CreateTablesStatement.ForCatalog(), new CreateOldVersionTable()])
        {
            using SqliteCommand command = Command(connection, create);
            command.ExecuteNonQuery();
        }

        return connection;
    }

    // slopwatch-ignore: SW002 CA2100 suppressed because the text is a statement's constant or the generated schema
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test prepares the store's own statements.")]
    private static SqliteCommand Command(SqliteConnection connection, IStoreStatement statement)
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = StoreStatementText.Of(statement);
        statement.Bind(command.Parameters);
        return command;
    }

    /// <summary>Lists the product files a pattern matches, by their path under <c>dash/server</c>.</summary>
    private static IEnumerable<string> ProductFilesMatching(Regex pattern)
    {
        string root = FindServerRoot();
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(static file => !file.Split(Path.DirectorySeparatorChar).Any(static part => part is "obj" or "bin"))
            .Where(file => pattern.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal);
    }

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

    [StoreSql("CREATE TABLE metadata (key TEXT, value TEXT);")]
    private sealed record CreateOldVersionTable : IStoreStatement;
}
