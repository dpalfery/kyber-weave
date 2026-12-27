using KyberDash.Application.Tests.Fakes;
using KyberDash.Data.Repositories;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>Pins that the store is built from separate components that share state only by injection.</summary>
public sealed class StoreCompositionTests
{
    /// <summary>Each component and the contract it answers for.</summary>
    public static TheoryData<Type, Type> Components => new()
    {
        { typeof(SqliteStoreDatabase), typeof(IStoreDatabase) },
        { typeof(StoreLifecycle), typeof(IStoreTransactions) },
        { typeof(StoreLifecycle), typeof(IStoreMaintenance) },
    };

    [Theory]
    [MemberData(nameof(Components))]
    public void ComponentImplementsItsContractWithoutInheritingFromAnotherClass(Type component, Type contract)
    {
        Assert.True(contract.IsAssignableFrom(component));
        Assert.True(component.IsSealed);
        Assert.Equal(typeof(object), component.BaseType);
    }

    [Fact]
    public void StoreRunsEveryStatementThroughTheInjectedDatabase()
    {
        string databasePath = Path.Combine(Path.GetTempPath(), "kyberdash-composition-" + Guid.NewGuid().ToString("N"), "canon.db");
        FakeRelationalStoreFileSystem files = new();
        ScriptedStoreDatabase database = new(databasePath, files);
        SqliteRelationalStore store = new(database, files);
        store.EnsureInitialized();
        database.ClearRecordedSql();

        store.DeleteSource("source-1");
        _ = store.GetWriteMarker();

        Assert.Equal(2, database.ExecutedSql.Count);
        Assert.Contains("DELETE FROM source", database.ExecutedSql[0], StringComparison.Ordinal);
        Assert.Contains("store_write_marker", database.ExecutedSql[1], StringComparison.Ordinal);
        Assert.False(File.Exists(databasePath));
    }
}
