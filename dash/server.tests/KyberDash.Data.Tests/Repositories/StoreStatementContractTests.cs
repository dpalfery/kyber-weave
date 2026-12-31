using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain;
using KyberDash.Domain.Schema;
using Microsoft.Data.Sqlite;
using SQLitePCL;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// Pins that the store's SQL is fixed when it is compiled: every statement type carries its text in an
/// attribute, prepares against the schema and binds what the text names, and only the listed files name the types that
/// carry text or set the text of a command.
/// </summary>
public sealed partial class StoreStatementContractTests
{
    /// <summary>The types that are allowed to make their own SQL, because it names tables or is the text path itself.</summary>
    private static readonly Type[] TypesWithoutFixedSql =
    [
        typeof(CreateTablesStatement),
        typeof(SqlStatement),
        typeof(StoredTableStatement),
    ];

    /// <summary>The files that still name the text path, which the last step deletes.</summary>
    private static readonly string[] FilesOfTheTextPath =
    [
        "KyberDash.Core/Repositories/SqlStatement.cs",
        "KyberDash.Data/Repositories/Statements/StoreStatementText.cs",
        "KyberDash.Data/Repositories/TextSql/TextSqlQueries.cs",
    ];

    /// <summary>
    /// The word the store keeps for each value of a closed set. It is written out here, so a changed word in the
    /// product does not change what the tests expect.
    /// </summary>
    private static readonly Dictionary<Enum, string> StoredWords = new()
    {
        [SourceKind.File] = "file",
        [SourceKind.Otlp] = "otlp",
        [RecordOp.LlmInvoke] = "llm.invoke",
        [RecordOp.ToolInvoke] = "tool.invoke",
        [RecordOp.AgentInvoke] = "agent.invoke",
        [RecordOp.Unspecified] = "unspecified",
        [RecordKind.Unspecified] = "unspecified",
        [RecordKind.Internal] = "internal",
        [RecordKind.Server] = "server",
        [RecordKind.Client] = "client",
        [RecordKind.Producer] = "producer",
        [RecordKind.Consumer] = "consumer",
        [RecordStatus.Unset] = "unset",
        [RecordStatus.Ok] = "ok",
        [RecordStatus.Error] = "error",
        [RecordStatus.Unspecified] = "unspecified",
        [TokenClass.Input] = "input",
        [TokenClass.CacheRead] = "cache_read",
        [TokenClass.CacheWrite] = "cache_write",
        [TokenClass.Output] = "output",
        [TokenClass.Reasoning] = "reasoning",
        [TokenClass.Total] = "total",
        [ContentBucket.SystemPrompt] = "system_prompt",
        [ContentBucket.ToolDefinitions] = "tool_definitions",
        [ContentBucket.ToolDefinition] = "tool_definition",
        [ContentBucket.InstructionContext] = "instruction_context",
        [ContentBucket.ConversationHistory] = "conversation_history",
        [ContentBucket.ToolResultContent] = "tool_result_content",
        [ContentBucket.UserPrompt] = "user_prompt",
        [ContentBucket.UserMessage] = "user_message",
        [ContentBucket.Reasoning] = "reasoning",
        [ReportedTotalDirection.Input] = "input",
        [ReportedTotalDirection.Output] = "output",
        [ProblemSeverity.Error] = "error",
        [ProblemSeverity.Warning] = "warning",
    };

    /// <summary>Every statement type with fixed SQL.</summary>
    public static TheoryData<Type> FixedStatements => [.. StatementTypes().Except(TypesWithoutFixedSql)];

    /// <summary>The statement types with fixed SQL that have a value the caller may leave out.</summary>
    public static TheoryData<Type> StatementsWithAnOptionalValue =>
        [.. StatementTypes().Except(TypesWithoutFixedSql).Where(static type => WritableProperties(type).Any(static property => ValuesLeftOut(property).Length > 0))];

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
    [MemberData(nameof(StatementsWithAnOptionalValue))]
    public void AValueThatIsLeftOut_BindsNull(Type type)
    {
        Dictionary<string, SqliteType> columnTypes = ColumnTypesOf(WithSampleValues(type).Statement);
        Assert.All(WritableProperties(type).SelectMany(ValuesLeftOut, static (property, leftOut) => (property, leftOut)), sample =>
        {
            (IStoreStatement statement, Dictionary<string, object?> expected) = WithSampleValues(type);
            sample.property.SetValue(statement, sample.leftOut.Value);
            expected[sample.leftOut.NullParameter] = null;

            Assert.Equal(expected, StatementParameters.Of(statement).ToDictionary());
            Assert.Equal(columnTypes, ColumnTypesOf(statement));
        });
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

    [Theory]
    [MemberData(nameof(FixedStatements))]
    public void AValueOfAClosedSet_BindsItsStoredWordAndAnyOtherIsRefused(Type type)
    {
        foreach (PropertyInfo property in type.GetProperties().Where(static property => property.CanWrite))
        {
            Type set = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (!set.IsEnum)
            {
                continue;
            }

            IStoreStatement statement = WithSampleValues(type).Statement;
            foreach (Enum value in Enum.GetValues(set))
            {
                property.SetValue(statement, value);
                Assert.Equal(StoredWords[value], StatementParameters.Of(statement).ToDictionary()[ParameterOf(property)]);
            }

            Exception? refused = Assert.Throws<TargetInvocationException>(() => property.SetValue(statement, Enum.ToObject(set, 999))).InnerException;
            Assert.Equal("STORE_CONSTRAINT_VIOLATED", Assert.IsType<DashValidationException>(refused).Code);
        }
    }

    [Theory]
    [MemberData(nameof(FixedStatements))]
    public void AText_IsAKeyThatNamesSomethingOrRefusesAJsonDocument(Type type) =>
        Assert.All(WritableProperties(type).Where(static property => property.PropertyType == typeof(string)), property =>
        {
            object statement = RuntimeHelpers.GetUninitializedObject(type);
            if (!StoresAValue().IsMatch(StoreStatementText.Of((IStoreStatement)statement))
                && RefusalOf(statement, property, string.Empty) is ArgumentException)
            {
                return;
            }

            Assert.Equal("STORE_JSON_TEXT_REFUSED", Assert.IsType<DashValidationException>(RefusalOf(statement, property, "{}")).Code);
        });

    [Theory]
    [InlineData("INSERT INTO session (session_id) VALUES ($id)")]
    [InlineData("    insert or ignore into session (session_id) VALUES ($id)")]
    [InlineData("-- keeps the first\nREPLACE INTO session (session_id) VALUES ($id)")]
    [InlineData("WITH ids AS (SELECT $id AS id) INSERT INTO session (session_id) SELECT id FROM ids")]
    [InlineData("UPDATE session_title SET title = $title WHERE session_id = $id")]
    public void EveryWayToStoreAValue_IsFound(string sql) => Assert.Matches(StoresAValue(), sql);

    [Theory]
    [InlineData("SELECT updated_at_utc FROM session WHERE session_id = $id")]
    [InlineData("DELETE FROM session WHERE session_id = $id")]
    public void AStatementThatStoresNoValue_IsNotFound(string sql) => Assert.DoesNotMatch(StoresAValue(), sql);

    /// <summary>A new property that may not be empty has to be added here, so it cannot lose its check later.</summary>
    [Fact]
    public void AStoredKeyOrTime_RefusesAnEmptyText() =>
        Assert.Equal(
            [
                $"{nameof(DeleteMetricPointCount)}.{nameof(DeleteMetricPointCount.PointKey)}",
                $"{nameof(DeleteMetricPointSource)}.{nameof(DeleteMetricPointSource.PointKey)}",
                $"{nameof(DeleteMetricPointStartTime)}.{nameof(DeleteMetricPointStartTime.PointKey)}",
                $"{nameof(DeleteMetricPointSum)}.{nameof(DeleteMetricPointSum.PointKey)}",
                $"{nameof(DeleteMetricPointTemporality)}.{nameof(DeleteMetricPointTemporality.PointKey)}",
                $"{nameof(DeleteMetricPointTime)}.{nameof(DeleteMetricPointTime.PointKey)}",
                $"{nameof(DeleteMetricPointTimestamp)}.{nameof(DeleteMetricPointTimestamp.PointKey)}",
                $"{nameof(DeleteMetricPointUnit)}.{nameof(DeleteMetricPointUnit.PointKey)}",
                $"{nameof(DeleteMetricPointValue)}.{nameof(DeleteMetricPointValue.PointKey)}",
                $"{nameof(DeleteQuarantinedSpan)}.{nameof(DeleteQuarantinedSpan.SpanId)}",
                $"{nameof(DeleteRecordProvenance)}.{nameof(DeleteRecordProvenance.SpanId)}",
                $"{nameof(DeleteRefreshRun)}.{nameof(DeleteRefreshRun.RefreshRunId)}",
                $"{nameof(DeleteSourceCheckpoint)}.{nameof(DeleteSourceCheckpoint.HarnessId)}",
                $"{nameof(DeleteSourceCheckpoint)}.{nameof(DeleteSourceCheckpoint.SourceKey)}",
                $"{nameof(DeleteTokenCache)}.{nameof(DeleteTokenCache.Hash)}",
                $"{nameof(InsertDirtySession)}.{nameof(InsertDirtySession.SessionId)}",
                $"{nameof(InsertExecutionBounds)}.{nameof(InsertExecutionBounds.EndedAtUtc)}",
                $"{nameof(InsertExecutionBounds)}.{nameof(InsertExecutionBounds.StartedAtUtc)}",
                $"{nameof(InsertIngestLog)}.{nameof(InsertIngestLog.Source)}",
                $"{nameof(InsertIngestLog)}.{nameof(InsertIngestLog.TimestampUtc)}",
                $"{nameof(InsertIngestProblemTimestamp)}.{nameof(InsertIngestProblemTimestamp.TimestampUtc)}",
                $"{nameof(InsertMetricPointCount)}.{nameof(InsertMetricPointCount.PointKey)}",
                $"{nameof(InsertMetricPointSource)}.{nameof(InsertMetricPointSource.PointKey)}",
                $"{nameof(InsertMetricPointSource)}.{nameof(InsertMetricPointSource.Source)}",
                $"{nameof(InsertMetricPointStartTime)}.{nameof(InsertMetricPointStartTime.PointKey)}",
                $"{nameof(InsertMetricPointStartTime)}.{nameof(InsertMetricPointStartTime.StartTimeUnixNano)}",
                $"{nameof(InsertMetricPointSum)}.{nameof(InsertMetricPointSum.PointKey)}",
                $"{nameof(InsertMetricPointTemporality)}.{nameof(InsertMetricPointTemporality.PointKey)}",
                $"{nameof(InsertMetricPointTime)}.{nameof(InsertMetricPointTime.PointKey)}",
                $"{nameof(InsertMetricPointTime)}.{nameof(InsertMetricPointTime.TimeUnixNano)}",
                $"{nameof(InsertMetricPointTimestamp)}.{nameof(InsertMetricPointTimestamp.PointKey)}",
                $"{nameof(InsertMetricPointTimestamp)}.{nameof(InsertMetricPointTimestamp.TimestampUtc)}",
                $"{nameof(InsertMetricPointUnit)}.{nameof(InsertMetricPointUnit.PointKey)}",
                $"{nameof(InsertMetricPointUnit)}.{nameof(InsertMetricPointUnit.Unit)}",
                $"{nameof(InsertMetricPointValue)}.{nameof(InsertMetricPointValue.PointKey)}",
                $"{nameof(InsertModelCatalogEntry)}.{nameof(InsertModelCatalogEntry.CanonicalModelId)}",
                $"{nameof(InsertModelCatalogEntry)}.{nameof(InsertModelCatalogEntry.DocumentationUrl)}",
                $"{nameof(InsertModelCatalogEntry)}.{nameof(InsertModelCatalogEntry.LookupId)}",
                $"{nameof(InsertModelCatalogEntry)}.{nameof(InsertModelCatalogEntry.RetrievedAtUtc)}",
                $"{nameof(InsertModelCatalogEntry)}.{nameof(InsertModelCatalogEntry.Vendor)}",
                $"{nameof(InsertModelCatalogSourceRevision)}.{nameof(InsertModelCatalogSourceRevision.LookupId)}",
                $"{nameof(InsertModelCatalogSourceRevision)}.{nameof(InsertModelCatalogSourceRevision.SourceRevision)}",
                $"{nameof(InsertModelCatalogVendor)}.{nameof(InsertModelCatalogVendor.Status)}",
                $"{nameof(InsertModelCatalogVendor)}.{nameof(InsertModelCatalogVendor.Vendor)}",
                $"{nameof(InsertModelCatalogVendorError)}.{nameof(InsertModelCatalogVendorError.LastError)}",
                $"{nameof(InsertModelCatalogVendorError)}.{nameof(InsertModelCatalogVendorError.Vendor)}",
                $"{nameof(InsertModelCatalogVendorRefresh)}.{nameof(InsertModelCatalogVendorRefresh.LastRefreshAtUtc)}",
                $"{nameof(InsertModelCatalogVendorRefresh)}.{nameof(InsertModelCatalogVendorRefresh.Vendor)}",
                $"{nameof(InsertPrediction)}.{nameof(InsertPrediction.CreatedAtUtc)}",
                $"{nameof(InsertQuarantinedSpan)}.{nameof(InsertQuarantinedSpan.Reason)}",
                $"{nameof(InsertQuarantinedSpan)}.{nameof(InsertQuarantinedSpan.SpanId)}",
                $"{nameof(InsertQuarantinedSpanHarness)}.{nameof(InsertQuarantinedSpanHarness.HarnessId)}",
                $"{nameof(InsertQuarantinedSpanHarness)}.{nameof(InsertQuarantinedSpanHarness.SpanId)}",
                $"{nameof(InsertQuarantinedSpanName)}.{nameof(InsertQuarantinedSpanName.Name)}",
                $"{nameof(InsertQuarantinedSpanName)}.{nameof(InsertQuarantinedSpanName.SpanId)}",
                $"{nameof(InsertQuarantinedSpanNamespace)}.{nameof(InsertQuarantinedSpanNamespace.NamespaceName)}",
                $"{nameof(InsertQuarantinedSpanNamespace)}.{nameof(InsertQuarantinedSpanNamespace.SpanId)}",
                $"{nameof(InsertQuarantinedSpanSource)}.{nameof(InsertQuarantinedSpanSource.Source)}",
                $"{nameof(InsertQuarantinedSpanSource)}.{nameof(InsertQuarantinedSpanSource.SpanId)}",
                $"{nameof(InsertQuarantinedSpanTimestamp)}.{nameof(InsertQuarantinedSpanTimestamp.SpanId)}",
                $"{nameof(InsertQuarantinedSpanTimestamp)}.{nameof(InsertQuarantinedSpanTimestamp.TimestampUtc)}",
                $"{nameof(InsertRecordProvenance)}.{nameof(InsertRecordProvenance.HarnessId)}",
                $"{nameof(InsertRecordProvenance)}.{nameof(InsertRecordProvenance.ImportedAtUtc)}",
                $"{nameof(InsertRecordProvenance)}.{nameof(InsertRecordProvenance.SourceKey)}",
                $"{nameof(InsertRecordProvenance)}.{nameof(InsertRecordProvenance.SpanId)}",
                $"{nameof(InsertRecordProvenanceNativeRecord)}.{nameof(InsertRecordProvenanceNativeRecord.NativeRecordId)}",
                $"{nameof(InsertRecordProvenanceNativeRecord)}.{nameof(InsertRecordProvenanceNativeRecord.SpanId)}",
                $"{nameof(InsertRecordProvenanceNativeSession)}.{nameof(InsertRecordProvenanceNativeSession.NativeSessionId)}",
                $"{nameof(InsertRecordProvenanceNativeSession)}.{nameof(InsertRecordProvenanceNativeSession.SpanId)}",
                $"{nameof(InsertRecordSessionLink)}.{nameof(InsertRecordSessionLink.SessionKey)}",
                $"{nameof(InsertRefreshRun)}.{nameof(InsertRefreshRun.RefreshRunId)}",
                $"{nameof(InsertRefreshRun)}.{nameof(InsertRefreshRun.StartedAtUtc)}",
                $"{nameof(InsertRefreshRun)}.{nameof(InsertRefreshRun.Status)}",
                $"{nameof(InsertRefreshRun)}.{nameof(InsertRefreshRun.Trigger)}",
                $"{nameof(InsertRefreshRunCompletion)}.{nameof(InsertRefreshRunCompletion.CompletedAtUtc)}",
                $"{nameof(InsertRefreshRunCompletion)}.{nameof(InsertRefreshRunCompletion.RefreshRunId)}",
                $"{nameof(InsertRefreshRunHistoryWindow)}.{nameof(InsertRefreshRunHistoryWindow.RefreshRunId)}",
                $"{nameof(InsertRefreshRunSummary)}.{nameof(InsertRefreshRunSummary.RefreshRunId)}",
                $"{nameof(InsertRefreshRunSummary)}.{nameof(InsertRefreshRunSummary.Summary)}",
                $"{nameof(InsertRunBounds)}.{nameof(InsertRunBounds.EndedAtUtc)}",
                $"{nameof(InsertRunBounds)}.{nameof(InsertRunBounds.StartedAtUtc)}",
                $"{nameof(InsertSessionKeyAlias)}.{nameof(InsertSessionKeyAlias.AliasKey)}",
                $"{nameof(InsertSessionKeyAlias)}.{nameof(InsertSessionKeyAlias.SessionId)}",
                $"{nameof(InsertSessionProjection)}.{nameof(InsertSessionProjection.EndedAtUtc)}",
                $"{nameof(InsertSessionProjection)}.{nameof(InsertSessionProjection.StartedAtUtc)}",
                $"{nameof(InsertSourceCheckpoint)}.{nameof(InsertSourceCheckpoint.CoveredFromUtc)}",
                $"{nameof(InsertSourceCheckpoint)}.{nameof(InsertSourceCheckpoint.CoveredThroughUtc)}",
                $"{nameof(InsertSourceCheckpoint)}.{nameof(InsertSourceCheckpoint.Format)}",
                $"{nameof(InsertSourceCheckpoint)}.{nameof(InsertSourceCheckpoint.HarnessId)}",
                $"{nameof(InsertSourceCheckpoint)}.{nameof(InsertSourceCheckpoint.LastAttemptUtc)}",
                $"{nameof(InsertSourceCheckpoint)}.{nameof(InsertSourceCheckpoint.LastStatus)}",
                $"{nameof(InsertSourceCheckpoint)}.{nameof(InsertSourceCheckpoint.ParserContractVersion)}",
                $"{nameof(InsertSourceCheckpoint)}.{nameof(InsertSourceCheckpoint.ParserId)}",
                $"{nameof(InsertSourceCheckpoint)}.{nameof(InsertSourceCheckpoint.ProviderId)}",
                $"{nameof(InsertSourceCheckpoint)}.{nameof(InsertSourceCheckpoint.SourceKey)}",
                $"{nameof(InsertSourceCheckpointError)}.{nameof(InsertSourceCheckpointError.HarnessId)}",
                $"{nameof(InsertSourceCheckpointError)}.{nameof(InsertSourceCheckpointError.LastErrorCode)}",
                $"{nameof(InsertSourceCheckpointError)}.{nameof(InsertSourceCheckpointError.SourceKey)}",
                $"{nameof(InsertSourceCheckpointSuccess)}.{nameof(InsertSourceCheckpointSuccess.HarnessId)}",
                $"{nameof(InsertSourceCheckpointSuccess)}.{nameof(InsertSourceCheckpointSuccess.LastSuccessUtc)}",
                $"{nameof(InsertSourceCheckpointSuccess)}.{nameof(InsertSourceCheckpointSuccess.SourceKey)}",
                $"{nameof(InsertTokenCache)}.{nameof(InsertTokenCache.Hash)}",
                $"{nameof(InsertTokenCacheModel)}.{nameof(InsertTokenCacheModel.Hash)}",
                $"{nameof(InsertTokenCacheModel)}.{nameof(InsertTokenCacheModel.ModelId)}",
                $"{nameof(MarkSessionDirty)}.{nameof(MarkSessionDirty.SessionId)}",
                $"{nameof(ReplaceContentPurgeMark)}.{nameof(ReplaceContentPurgeMark.PurgedThroughUtc)}",
                $"{nameof(ReplaceLastClean)}.{nameof(ReplaceLastClean.LastCleanAtUtc)}",
                $"{nameof(ReplaceModelCatalogStatus)}.{nameof(ReplaceModelCatalogStatus.Status)}",
                $"{nameof(UpsertMetricPoint)}.{nameof(UpsertMetricPoint.Kind)}",
                $"{nameof(UpsertMetricPoint)}.{nameof(UpsertMetricPoint.Name)}",
                $"{nameof(UpsertMetricPoint)}.{nameof(UpsertMetricPoint.PointKey)}",
                $"{nameof(UpsertSession)}.{nameof(UpsertSession.SessionId)}",
            ],
            StatementTypes().Except(TypesWithoutFixedSql)
                .SelectMany(WritableProperties, static (type, property) => (type, property))
                .Where(static at => at.property.PropertyType == typeof(string)
                    && RefusalOf(RuntimeHelpers.GetUninitializedObject(at.type), at.property, string.Empty)
                        is DashValidationException { Code: "STORE_CONSTRAINT_VIOLATED" })
                .Select(static at => $"{at.type.Name}.{at.property.Name}")
                .Order(StringComparer.Ordinal));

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
        Assert.Throws<ArgumentOutOfRangeException>(() => new InsertFindingEvidenceLink
        {
            FindingId = "finding-1",
            Position = 0,
            SpanId = "span-1",
            TurnIndex = -1,
            Description = "Peak turn",
        });
        Assert.Throws<DashValidationException>(() => new InsertMetricPointCount { PointKey = "point-1", PointCount = -1 });
    }

    [Fact]
    public void AnEmptyKey_IsRefusedAndAQuoteIsKept()
    {
        const string quoted = "x' OR '1'='1";

        Assert.Throws<ArgumentException>(() => StoredTableStatement.Count(RelationalSchemaCatalog.GetTable("session"), string.Empty));
        Assert.Equal([quoted], new ProjectedSessionIds { SessionKeys = [quoted] }.SessionKeys);
    }

    [Fact]
    public void AnEmptyBucket_IsRefused()
    {
        RecordScope scope = RecordScope.Span("span-1");

        Assert.Throws<ArgumentException>(() => new RecordContentParts { Scope = scope, Bucket = string.Empty });
        Assert.Throws<ArgumentException>(() => new BudgetedContentParts { Scope = scope, Bucket = string.Empty, Budget = 1 });
        Assert.Throws<ArgumentException>(() => new CountContentPartsInBucket { Scope = scope, Bucket = string.Empty });
    }

    [Fact]
    public void ATextStatement_CopiesItsParameters()
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal) { ["$id"] = "first" };
        SqlStatement created = new("SELECT $id", parameters);
        SqlStatement changed = SqlStatement.Of("SELECT $id") with { Parameters = parameters };
        parameters["$id"] = "second";

        Assert.Equal("first", created.Parameters["$id"]);
        Assert.Equal("first", changed.Parameters["$id"]);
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
        Assert.Throws<ArgumentOutOfRangeException>(() => PageWindow.Of(limit: -1, offset: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PageWindow.Of(limit: 1, offset: -1));
    }

    [Theory]
    [InlineData(null, null, -1L, 0L)]
    [InlineData(0, null, 0L, 0L)]
    [InlineData(null, 7, -1L, 7L)]
    [InlineData(5, 7, 5L, 7L)]
    public void AWindowWithoutALimit_ReadsEveryRow(int? limit, int? offset, long boundLimit, long boundOffset)
    {
        using SqliteCommand command = new();
        PageWindow.Of(limit, offset).Bind(command.Parameters);

        Assert.Equal(boundLimit, command.Parameters["$limit"].Value);
        Assert.Equal(boundOffset, command.Parameters["$offset"].Value);
    }

    [Theory]
    [InlineData(0, 4747, "'operator_setting_refresh_cadence.minutes' must be between 1 and 1440")]
    [InlineData(1441, 4747, "'operator_setting_refresh_cadence.minutes' must be between 1 and 1440")]
    [InlineData(5, 65536, "'operator_setting_dashboard.port' must be between 1 and 65535")]
    public void ASettingOutOfRange_IsRefusedByItsStatement(int minutes, int port, string rule)
    {
        DashValidationException refused = Assert.Throws<DashValidationException>(() =>
            (new SaveRefreshCadenceSetting { Minutes = minutes }, new SaveDashboardSetting { Port = port }));

        Assert.Equal(StoreErrorCodes.ConstraintViolatedCode, refused.Code);
        Assert.Contains(rule, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APageBeyondTheIntegerRange_KeepsItsOffset()
    {
        using SqliteCommand command = new();
        new PageWindow(int.MaxValue, limit: 200).Bind(command.Parameters);

        Assert.Equal((int.MaxValue - 1L) * 200, command.Parameters["$offset"].Value);
    }

    [Fact]
    public void NoStoreFileHandsSqlTextToTheDatabase() =>
        Assert.Equal(
            FilesOfTheTextPath,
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

    /// <summary>
    /// Finds a position written as a number or as a sum. A position held in a variable looks like an ordinal, so it is
    /// not found. An indexer is found on <c>reader</c> and on a variable declared with a reader type, so not on a lambda
    /// parameter of another name without a type.
    /// </summary>
    [Fact]
    public void NoStoreFileReadsAColumnByPosition() => Assert.Empty(ProductFilesMatching(ReadsByPosition()));

    [Theory]
    [InlineData("reader.GetString(0)", true)]
    [InlineData("row.IsDBNull( 12 )", true)]
    [InlineData("reader.GetInt64(startIndex + 1)", true)]
    [InlineData("reader.GetFieldValue<long>(3)", true)]
    [InlineData("reader.GetValue(0)", true)]
    [InlineData("reader.GetString (0)", true)]
    [InlineData("reader.GetGuid(0)", true)]
    [InlineData("reader.GetBytes(2, 0, buffer, 0, 16)", true)]
    [InlineData("reader.GetChars(start + 2, 0, buffer, 0, 16)", true)]
    [InlineData("reader.GetFieldValueAsync<long>(0)", true)]
    [InlineData("reader.IsDBNullAsync(0)", true)]
    [InlineData("reader[0]", true)]
    [InlineData("reader[start + 2]", true)]
    [InlineData("SqliteDataReader row = command.ExecuteReader(); return row [0];", true)]
    [InlineData("static (DbDataReader cursor) => (long)cursor[start + 2]", true)]
    [InlineData("reader.GetString(reader.GetOrdinal(\"name\"))", false)]
    [InlineData("reader.IsDBNull(ordinal)", false)]
    [InlineData("element.GetString()", false)]
    [InlineData("Encoding.UTF8.GetBytes(line + end)", false)]
    [InlineData("RandomNumberGenerator.GetBytes(16)", false)]
    [InlineData("reader[\"name\"]", false)]
    [InlineData("SqliteDataReader row = command.ExecuteReader(); return rows[0];", false)]
    public void AReadByPosition_IsFound(string code, bool isByPosition) => Assert.Equal(isByPosition, ReadsByPosition().IsMatch(code));

    [Theory]
    [InlineData("command.CommandText = sql;")]
    [InlineData("command.CommandText += sql;")]
    [InlineData("new SqliteCommand { CommandText = sql }")]
    [InlineData("new SqliteCommand(sql, connection)")]
    [InlineData("new SqliteCommand (sql)")]
    [InlineData("new Microsoft.Data.Sqlite.SqliteCommand(sql)")]
    [InlineData("using SqliteCommand command = new(sql, connection);")]
    public void EveryWayToSetCommandText_IsFound(string code) => Assert.Matches(SetsCommandText(), code);

    /// <summary>A text that stores a value inserts it <c>INTO</c> a table or is an <c>UPDATE</c>, wherever the word stands.</summary>
    [GeneratedRegex(@"\b(?:INTO|UPDATE)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StoresAValue();

    [GeneratedRegex(@"\b(SqlStatement|SqlBatch|TextSql\w*)\b")]
    private static partial Regex TextSql();

    [GeneratedRegex(@"\bCommandText\s*(?:\+|\?\?)?=[^=]|\bnew\s+(?:[\w.:]+\.)?SqliteCommand\s*\(\s*[^)\s]|\bSqliteCommand\s+\w+\s*=\s*new\s*\(\s*[^)\s]")]
    private static partial Regex SetsCommandText();

    [GeneratedRegex(@"\.(?:Get(?:String|Int(?:16|32|64)|Double|Float|Decimal|Boolean|Byte|Char|Guid|Stream|TextReader|TimeSpan|DateTime|DateTimeOffset|Value|FieldValue(?:Async)?<[^>]+>)|IsDBNull(?:Async)?)\s*\(\s*(?:\d|\w+\s*\+)|\.Get(?:Bytes|Chars)\s*\(\s*(?:\d+|\w+\s*\+\s*\w+)\s*,|\breader\s*\[\s*(?:\d|\w+\s*\+)|\b(?:Sqlite|Db)DataReader\s+(\w+)\b[\s\S]*?\b\1\s*\[\s*(?:\d|\w+\s*\+)")]
    private static partial Regex ReadsByPosition();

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
    /// property binds the parameter of its own name, and a scope or page those of its clause.
    /// </summary>
    private static (IStoreStatement Statement, Dictionary<string, object?> Expected) WithSampleValues(Type type)
    {
        object statement = RuntimeHelpers.GetUninitializedObject(type);
        Dictionary<string, object?> expected = [];
        int number = 1;
        foreach (PropertyInfo property in WritableProperties(type))
        {
            (object value, (string Name, object Value)[] bound) = SampleOf(property, ++number);
            property.SetValue(statement, value);
            foreach ((string name, object boundValue) in bound)
            {
                expected.Add(name, boundValue);
            }
        }

        return ((IStoreStatement)statement, expected);
    }

    /// <summary>Makes a value of a property type, and the parameters it binds with their values.</summary>
    private static (object Value, (string Name, object Value)[] Bound) SampleOf(PropertyInfo property, int number)
    {
        string name = ParameterOf(property);
        string json = $"[\"first-{number}\",\"second-{number}\"]";
        Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (type == typeof(IReadOnlyCollection<string>))
        {
            return ((string[])[$"first-{number}", $"second-{number}"], [(name, json)]);
        }

        if (type == typeof(RecordScope))
        {
            return (RecordScope.Of("span-1", "sess-1")!, [("$spanId", "span-1"), ("$sessionKeys", "[\"sess-1\"]")]);
        }

        if (type == typeof(PageWindow))
        {
            return (new PageWindow(page: 3, limit: 25), [("$limit", 25L), ("$offset", 50L)]);
        }

        if (type == typeof(DateTimeOffset))
        {
            DateTimeOffset time = new(2026, 1, number, 2, 0, 0, TimeSpan.FromHours(2));
            return (time, [(name, $"2026-01-{number:00}T00:00:00.0000000+00:00")]);
        }

        if (type.IsEnum)
        {
            Enum second = (Enum)Enum.GetValues(type).GetValue(1)!;
            return (second, [(name, StoredWords[second])]);
        }

        object value = type == typeof(string) ? $"sample-{number}" : Convert.ChangeType(number, type, CultureInfo.InvariantCulture);
        return (value, [(name, value)]);
    }

    /// <summary>Sets a property and returns the error that refused the value, or <see langword="null"/> when it is taken.</summary>
    private static Exception? RefusalOf(object statement, PropertyInfo property, string value) =>
        Record.Exception(() => property.SetValue(statement, value))?.InnerException;

    private static string ParameterOf(PropertyInfo property) => "$" + JsonNamingPolicy.CamelCase.ConvertName(property.Name);

    /// <summary>
    /// Lists the values that leave out something a property may do without, each with the parameter that is then
    /// <c>NULL</c>: a scope without its sessions or its span, and no value for a property that allows none.
    /// </summary>
    private static (object? Value, string NullParameter)[] ValuesLeftOut(PropertyInfo property)
    {
        if (property.PropertyType == typeof(RecordScope))
        {
            return [(RecordScope.Span("span-1"), "$sessionKeys"), (RecordScope.Sessions(["sess-1"]), "$spanId")];
        }

        return new NullabilityInfoContext().Create(property).WriteState == NullabilityState.Nullable
            ? [(null, ParameterOf(property))]
            : [];
    }

    private static IEnumerable<PropertyInfo> WritableProperties(Type type) =>
        type.GetProperties().Where(static property => property.CanWrite);

    private static Dictionary<string, SqliteType> ColumnTypesOf(IStoreStatement statement)
    {
        using SqliteCommand command = new();
        statement.Bind(command.Parameters);
        return command.Parameters.Cast<SqliteParameter>().ToDictionary(static parameter => parameter.ParameterName, static parameter => parameter.SqliteType);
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
