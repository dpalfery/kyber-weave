using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Harnesses.Cursor;
using KyberDash.Data.Harnesses.Devin;
using KyberDash.Data.Harnesses.Kilo;
using KyberDash.Data.Harnesses.Warp;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KyberDash.Data.Tests.Collector;

/// <summary>
/// Pins that the SQL a harness database is read with is fixed when it is compiled: every query type carries its
/// text in an attribute, binds what the text names, and reads only columns the readers declare or the table of a
/// Cursor workspace, which no reader declares.
/// </summary>
public sealed partial class HarnessQueryContractTests : IDisposable
{
    private readonly TempDirectory directory = new();

    private static readonly ISqliteConversationSource[] Readers =
    [
        new CursorSqliteConversationSource(),
        new DevinSqliteConversationSource(),
        new KiloSqliteConversationSource(),
        new WarpSqliteConversationSource(),
    ];

    /// <summary>Every query type of the product.</summary>
    public static TheoryData<Type> Queries =>
        [.. typeof(IHarnessQuery).Assembly.GetTypes().Where(static type => !type.IsInterface && typeof(IHarnessQuery).IsAssignableFrom(type))];

    /// <summary>Deletes the scratch directory.</summary>
    public void Dispose() => directory.Dispose();

    [Theory]
    [MemberData(nameof(Queries))]
    public void AQuery_PreparesAndBindsExactlyWhatItsSqlNames(Type type)
    {
        object query = RuntimeHelpers.GetUninitializedObject(type);
        Dictionary<string, object?> expected = [];
        foreach (PropertyInfo property in type.GetProperties().Where(static property => property.CanWrite))
        {
            string name = "$" + JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            bool isList = property.PropertyType == typeof(IReadOnlyCollection<string>);
            property.SetValue(query, isList ? new[] { name, "it's" } : name);
            expected.Add(name, isList ? JsonSerializer.Serialize(new[] { name, "it's" }) : name);
        }

        using SqliteCommand command = new();
        ((IHarnessQuery)query).Bind(command.Parameters);
        Dictionary<string, object?> bound = command.Parameters.Cast<SqliteParameter>().ToDictionary(static parameter => parameter.ParameterName, static parameter => parameter.Value);
        string sql = HarnessQueryText.Of((IHarnessQuery)query);

        Assert.True(type.IsSealed);
        Assert.Equal(expected, bound);
        Assert.Equal(expected.Keys.ToHashSet(), Parameters().Matches(sql).Select(static match => match.Value).ToHashSet());
        Assert.All(command.Parameters.Cast<SqliteParameter>(), static parameter => Assert.Equal(SqliteType.Text, parameter.SqliteType));
        Assert.DoesNotMatch(@"(?i)json_each\s*\((?!\$)", sql);

        // SQLite refuses a query that names a table or column the database does not have.
        using IHarnessSqliteDatabase database = OpenEmptyHarnessDatabase();
        Assert.Null(Record.Exception(() => database.Query((IHarnessQuery)query).ToList()));
    }

    /// <summary>An id comes from a file the product does not own, so refusing one would end the read of that file.</summary>
    [Theory]
    [MemberData(nameof(Queries))]
    public void AQuery_BindsAnEmptyValueAsItIs(Type type)
    {
        object query = RuntimeHelpers.GetUninitializedObject(type);
        Dictionary<string, object?> expected = [];
        foreach (PropertyInfo property in type.GetProperties().Where(static property => property.CanWrite))
        {
            bool isList = property.PropertyType == typeof(IReadOnlyCollection<string>);
            property.SetValue(query, isList ? new[] { string.Empty } : string.Empty);
            expected.Add("$" + JsonNamingPolicy.CamelCase.ConvertName(property.Name), isList ? "[\"\"]" : string.Empty);
        }

        using SqliteCommand command = new();
        ((IHarnessQuery)query).Bind(command.Parameters);

        Assert.Equal(expected, command.Parameters.Cast<SqliteParameter>().ToDictionary(static parameter => parameter.ParameterName, static parameter => parameter.Value));
    }

    [Fact]
    public void QueryNames_AreUnique()
    {
        List<string> names = [.. Queries.Select(static row => ((IHarnessQuery)RuntimeHelpers.GetUninitializedObject(row.Data)).Name)];

        Assert.Equal(names.Distinct(StringComparer.Ordinal), names);
        Assert.DoesNotContain(names, string.IsNullOrWhiteSpace);
    }

    [Fact]
    public void AQueryWithoutFixedSql_IsRefused() =>
        Assert.Throws<InvalidOperationException>(() => HarnessQueryText.Of(new QueryWithoutSql()));

    /// <summary>
    /// Makes the tables from the columns each reader requires, and the table of a Cursor workspace, so a query of any
    /// other column does not run.
    /// </summary>
    private IHarnessSqliteDatabase OpenEmptyHarnessDatabase()
    {
        IEnumerable<string> tables = Readers
            .SelectMany(static reader => reader.RequiredColumns)
            .Append(new KeyValuePair<string, IReadOnlyList<string>>("ItemTable", ["key", "value"]))
            .Select(static table => $"CREATE TABLE {table.Key} ({string.Join(", ", table.Value)});");
        string path = SqliteFixtureDatabase.Create(directory.Combine("empty.db"), string.Concat(tables), []);
        return new MicrosoftDataSqliteHarnessSource(new HarnessSqliteLimits(), directory.Combine("cache")).Open(path);
    }

    /// <summary>A parameter, but not the root of a JSON path such as <c>$.id</c>.</summary>
    [GeneratedRegex(@"\$[a-zA-Z]\w*")]
    private static partial Regex Parameters();

    private sealed record QueryWithoutSql : IHarnessQuery
    {
        public string Name => "without-sql";

        public void Bind(SqliteParameterCollection parameters)
        {
        }
    }
}
