using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>A system SQLite too old for the engine's queries is refused at startup, not on a later read.</summary>
public sealed class SqliteProviderTests
{
    [Fact]
    public void ALibraryWithoutWindowFunctionsIsRefused()
    {
        SqliteExecutionException refused = Assert.Throws<SqliteExecutionException>(
            () => SqliteProvider.RequireSupportedVersion(3_024_000));

        Assert.Contains("3.25 or newer; the system library is 3.24.", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFirstVersionWithWindowFunctionsIsAccepted()
    {
        Assert.Null(Record.Exception(() => SqliteProvider.RequireSupportedVersion(3_025_000)));
    }
}
