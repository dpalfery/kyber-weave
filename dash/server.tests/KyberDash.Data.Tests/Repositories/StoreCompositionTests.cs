using System.Reflection;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Repositories;
using KyberDash.Data.Repositories.Statements;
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
        { typeof(RecordWriter), typeof(IRelationalStoreWriter) },
        { typeof(RequestContentStore), typeof(IRequestContentStore) },
        { typeof(OperationalStore), typeof(IOperationalStore) },
        { typeof(SessionSectionReader), typeof(ISessionSectionReader) },
        { typeof(StoredFieldsReader), typeof(IStoredFieldsReader) },
        { typeof(SessionRecordReader), typeof(ISessionRecordReader) },
        { typeof(SessionRecordReader), typeof(ISessionRecordBatches) },
        { typeof(ProjectionStore), typeof(IProjectionStore) },
        { typeof(SessionProjectionReader), typeof(ISessionProjectionReads) },
        { typeof(SessionToolReader), typeof(ISessionToolReader) },
        { typeof(RecordDetailReader), typeof(IRecordDetailReader) },
        { typeof(SessionFigureReader), typeof(ISessionFigureReader) },
        { typeof(RelationalStoreReader), typeof(IRelationalStoreReader) },
    };

    [Theory]
    [MemberData(nameof(Components))]
    public void ComponentImplementsItsContractWithoutInheritingFromAnotherClass(Type component, Type contract)
    {
        Assert.True(contract.IsAssignableFrom(component));
        Assert.True(component.IsSealed);
        Assert.Equal(typeof(object), component.BaseType);
    }

    /// <summary>The stateless classes the components share.</summary>
    public static TheoryData<Type> Helpers => new()
    {
        typeof(StoreErrorCodes),
        typeof(SqlText),
        typeof(StoredVocabulary),
        typeof(RecordColumnSql),
        typeof(StoreWriteMarker),
        typeof(RecordContentSql),
        typeof(RecordToolSql),
        typeof(IngestProblemSql),
        typeof(ModelCallSql),
        typeof(OperationalWriteSql),
        typeof(ProjectionWriteSql),
        typeof(SessionFigureMath),
        typeof(ToolFigureMath),
        typeof(StoredTimestamp),
        typeof(RelationalStoreVersions),
        typeof(StoreStatementText),
        typeof(StoreValue),
        typeof(RecordStatements),
        typeof(SessionSql),
        typeof(SessionSectionSql),
        typeof(SkillLoadSql),
        typeof(SessionProjectionSql),
        typeof(SessionTreeSql),
        typeof(RunSql),
        typeof(FindingSql),
        typeof(PredictionSql),
        typeof(RefreshRunSql),
        typeof(SourceCheckpointSql),
        typeof(StoredProblemSql),
        typeof(QuarantinedSpanSql),
        typeof(MetricPointSql),
    };

    [Theory]
    [MemberData(nameof(Helpers))]
    public void HelperKeepsNoStateAndTakesNoDatabase(Type helper)
    {
        const BindingFlags Declared = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        Assert.True(helper.IsAbstract && helper.IsSealed);
        Assert.All(helper.GetFields(Declared), static field => Assert.True(field.IsLiteral || field.IsInitOnly, field.Name));
        Assert.DoesNotContain(helper.GetFields(Declared), static field => field.FieldType == typeof(IStoreDatabase));
        Assert.DoesNotContain(
            helper.GetMethods(Declared).SelectMany(static method => method.GetParameters()),
            static parameter => parameter.ParameterType == typeof(IStoreDatabase));
    }

    [Fact]
    public void NoStoreClassInheritsFromAnotherProductClass()
    {
        Assembly product = typeof(StoreLifecycle).Assembly;
        Type[] storeClasses =
        [
            .. product.GetTypes().Where(static type =>
                type.IsClass && type.Namespace?.StartsWith(typeof(StoreLifecycle).Namespace!, StringComparison.Ordinal) is true),
        ];

        Assert.Contains(typeof(RecordWriter), storeClasses);
        Assert.Contains(storeClasses, static type => type.IsNested);
        Assert.DoesNotContain(
            storeClasses,
            static type => type.BaseType?.Assembly.GetName().Name?.StartsWith("KyberDash.", StringComparison.Ordinal) is true);
    }

    [Fact]
    public void StoreRunsEveryStatementThroughTheInjectedDatabase()
    {
        string databasePath = Path.Combine("composition", "canon.db");
        FakeRelationalStoreFileSystem files = new();
        ScriptedStoreDatabase database = new(databasePath, files);
        TestStore store = new(database, files);
        store.EnsureInitialized();
        database.ClearRecordedSql();

        store.DeleteSource("source-1");
        _ = store.GetWriteMarker();

        Assert.Equal(2, database.ExecutedSql.Count);
        Assert.Contains("DELETE FROM source", database.ExecutedSql[0], StringComparison.Ordinal);
        Assert.Contains("store_write_marker", database.ExecutedSql[1], StringComparison.Ordinal);
    }
}
