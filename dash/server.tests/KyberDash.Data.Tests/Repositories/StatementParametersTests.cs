using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories.Statements;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>Verifies how the recording databases write a statement's values into its SQL.</summary>
public sealed class StatementParametersTests
{
    [Fact]
    public void Render_KeepsParametersApartWhenOneNameStartsWithAnother() =>
        Assert.Equal(
            "SELECT <one>, <many>, $other",
            StatementParameters.Render(new OverlappingNames(), static value => $"<{value}>"));

    [StoreSql("SELECT $session, $sessionKeys, $other")]
    private sealed record OverlappingNames : IStoreStatement
    {
        public void Bind(SqliteParameterCollection parameters)
        {
            parameters.AddWithValue("$session", "one");
            parameters.AddWithValue("$sessionKeys", "many");
        }
    }
}
