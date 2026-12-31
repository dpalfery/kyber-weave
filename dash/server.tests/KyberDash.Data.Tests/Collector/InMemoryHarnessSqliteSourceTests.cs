using KyberDash.Data.Collector.Sources;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KyberDash.Data.Tests.Collector;

/// <summary>Pins the in-memory fake every non-adapter SQLite reader test builds on.</summary>
public class InMemoryHarnessSqliteSourceTests
{
    private const string DbPath = "/fake/state.db";

    [Fact]
    public void Query_ReturnsCannedRowsForTheQueryNameInInsertionOrder()
    {
        InMemoryHarnessSqliteSource source = new();
        source.AddDatabase(DbPath)
            .AddRow("sessions", new Dictionary<string, object?> { ["id"] = "a" })
            .AddRow("sessions", new Dictionary<string, object?> { ["id"] = "b" })
            .AddRow("messages", new Dictionary<string, object?> { ["id"] = "m" });

        using IHarnessSqliteDatabase database = source.Open(DbPath);
        List<IReadOnlyDictionary<string, object?>> rows = [.. database.Query(new CannedQuery("sessions"))];

        Assert.Equal(["a", "b"], rows.Select(row => (string?)row["id"]));
    }

    [Fact]
    public void Query_UnknownName_YieldsNoRows()
    {
        InMemoryHarnessSqliteSource source = new();
        source.AddDatabase(DbPath);

        using IHarnessSqliteDatabase database = source.Open(DbPath);

        Assert.Empty(database.Query(new CannedQuery("absent")));
    }

    [Fact]
    public void Query_RecordsTheQueryForAssertions()
    {
        CannedQuery asked = new("sessions");
        InMemoryHarnessSqliteSource source = new();
        source.AddDatabase(DbPath);

        using (IHarnessSqliteDatabase database = source.Open(DbPath))
        {
            _ = database.Query(asked).ToList();
        }

        Assert.Same(asked, Assert.Single(source.ExecutedQueries(DbPath)));
    }

    [Fact]
    public void GetColumns_ReturnsConfiguredColumnsAndEmptyForUnknownTable()
    {
        InMemoryHarnessSqliteSource source = new();
        source.AddDatabase(DbPath).AddTable("sessions", "id", "title");

        using IHarnessSqliteDatabase database = source.Open(DbPath);

        Assert.Equal(new HashSet<string> { "id", "title" }, database.GetColumns("sessions"));
        Assert.Empty(database.GetColumns("nope"));
    }

    [Fact]
    public void Open_PathConfiguredToFail_ThrowsIoExceptionNamingTheUnreadableCode()
    {
        InMemoryHarnessSqliteSource source = new();
        source.AddDatabase(DbPath);
        source.FailOpen(DbPath);

        IOException error = Assert.Throws<IOException>(() => source.Open(DbPath));

        Assert.Contains(SqliteSourceOpenPolicy.SourceUnreadableCode, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Open_PathNeverConfigured_ThrowsIoException()
    {
        InMemoryHarnessSqliteSource source = new();

        Assert.Throws<IOException>(() => source.Open("/fake/other.db"));
    }

    /// <summary>A query the fake answers by its name alone.</summary>
    private sealed record CannedQuery(string Name) : IHarnessQuery
    {
        public void Bind(SqliteParameterCollection parameters)
        {
        }
    }
}
