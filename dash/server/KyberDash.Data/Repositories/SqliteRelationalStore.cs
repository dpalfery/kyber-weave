using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Core.Resilience;
using KyberDash.Data.Collector;
using KyberDash.Domain;
using KyberDash.Domain.Schema;

namespace KyberDash.Data.Repositories;

/// <summary>
/// SQLite-backed implementation of <see cref="IRelationalStoreWriter"/> and the write half of
/// <see cref="IProjectionStore"/>, executing DDL initialization and transactional parameterized
/// SQL statement batches through the base repository.
/// </summary>
public partial class SqliteRelationalStore : SqliteRelationalStoreWriteBase, IRelationalStoreWriter, IRequestContentStore, IProjectionStore, IStoreMaintenance
{
    private readonly StoreLifecycle lifecycle;
    private readonly OperationalStore operational;
    private readonly RecordWriter recordWriter;
    private readonly RequestContentStore requestContent;

    /// <summary>Current normalized relational schema version stamped in <c>store_state</c>.</summary>
    public const int SchemaVersion = RelationalStoreVersions.SchemaVersion;

    /// <summary>Current detector generation stamped in <c>store_state</c>.</summary>
    public const int DetectorVersion = RelationalStoreVersions.DetectorVersion;

    /// <summary>Maximum retained WAL journal size in bytes after checkpoint (32 MiB).</summary>
    public const int WalSizeLimitBytes = SqliteStoreDatabase.WalSizeLimitBytes;

    /// <summary>
    /// Initializes or opens the relational SQLite store at <paramref name="databasePath"/> with
    /// explicit filesystem, rebuild callback, and diagnostic logging seams.
    /// </summary>
    /// <param name="databasePath">Path to the SQLite database file, created when absent.</param>
    /// <param name="circuitBreaker">Circuit breaker guarding every <c>sqlite3</c> invocation.</param>
    /// <param name="fileSystem">Filesystem seam.</param>
    /// <param name="onRebuiltFromOlderSchema">Optional callback invoked after an older schema is rebuilt.</param>
    /// <param name="log">Optional diagnostic logger; defaults to <c>Console.Error.WriteLine</c> when <see langword="null"/>.</param>
    public SqliteRelationalStore(
        string databasePath,
        ICircuitBreaker circuitBreaker,
        IRelationalStoreFileSystem fileSystem,
        Action? onRebuiltFromOlderSchema = null,
        Action<string>? log = null)
        : this(
            new SqliteStoreDatabase(databasePath, circuitBreaker, fileSystem),
            fileSystem,
            onRebuiltFromOlderSchema,
            log)
    {
        EnsureInitialized();
    }

    /// <summary>
    /// Opens or initializes the relational store resolved from <paramref name="options"/> with
    /// explicit filesystem, rebuild callback, and diagnostic logging seams.
    /// </summary>
    /// <param name="options">Composition options supplying an optional explicit database path.</param>
    /// <param name="circuitBreaker">Circuit breaker guarding every <c>sqlite3</c> invocation.</param>
    /// <param name="fileSystem">Filesystem seam.</param>
    /// <param name="onRebuiltFromOlderSchema">Optional callback invoked after an older schema is rebuilt.</param>
    /// <param name="log">Optional diagnostic logger; defaults to <c>Console.Error.WriteLine</c> when <see langword="null"/>.</param>
    public SqliteRelationalStore(
        DashOptions options,
        ICircuitBreaker circuitBreaker,
        IRelationalStoreFileSystem fileSystem,
        Action? onRebuiltFromOlderSchema = null,
        Action<string>? log = null)
        : this(ResolveDatabasePath(options), circuitBreaker, fileSystem, onRebuiltFromOlderSchema, log)
    {
    }

    /// <summary>
    /// Creates the store over <paramref name="database"/> without opening it; the first write or
    /// <see cref="EnsureInitialized"/> does that.
    /// </summary>
    /// <param name="database">Database every read and write runs against.</param>
    /// <param name="fileSystem">Filesystem seam.</param>
    /// <param name="onRebuiltFromOlderSchema">Optional callback invoked after an older schema is rebuilt.</param>
    /// <param name="log">Optional diagnostic logger; defaults to <c>Console.Error.WriteLine</c> when <see langword="null"/>.</param>
    internal SqliteRelationalStore(
        IStoreDatabase database,
        IRelationalStoreFileSystem fileSystem,
        Action? onRebuiltFromOlderSchema = null,
        Action<string>? log = null)
        : this(new StoreLifecycle(database, fileSystem, onRebuiltFromOlderSchema, log))
    {
    }

    /// <summary>Creates the store over a lifecycle that owns opening it and writing to it.</summary>
    /// <param name="lifecycle">Lifecycle of the store.</param>
    internal SqliteRelationalStore(StoreLifecycle lifecycle)
        : base(lifecycle)
    {
        this.lifecycle = lifecycle;
        operational = new OperationalStore(lifecycle.Database, lifecycle);
        recordWriter = new RecordWriter(lifecycle);
        requestContent = new RequestContentStore(lifecycle.Database, lifecycle);
    }

    /// <summary>
    /// Ensures WAL pragmas, schema DDL from <see cref="SchemaDdlGenerator.GenerateSchemaDdl"/>,
    /// and the <c>store_state</c> version stamp are applied idempotently.
    /// </summary>
    public void EnsureInitialized() => lifecycle.EnsureInitialized();

    /// <inheritdoc />
    public IReadOnlyList<StoredModelCallCandidate> ModelCallCandidates(
        string? traceId,
        string? sessionKey,
        DateTimeOffset startedFrom,
        DateTimeOffset startedTo) =>
        requestContent.ModelCallCandidates(traceId, sessionKey, startedFrom, startedTo);

    /// <inheritdoc />
    public bool ReplaceRequestContent(
        string recordId,
        IReadOnlyList<CollectedContentPart> parts,
        IReadOnlyList<CollectedToolDefinition> toolDefinitions) =>
        requestContent.ReplaceRequestContent(recordId, parts, toolDefinitions);

    /// <inheritdoc />
    public void WriteBatch(CollectedBatch batch) =>
        recordWriter.WriteBatch(batch);

    /// <inheritdoc />
    public void ReplaceSource(CollectedBatch batch) =>
        recordWriter.ReplaceSource(batch);

    /// <inheritdoc />
    public void DeleteSource(string sourceId) =>
        recordWriter.DeleteSource(sourceId);

    /// <inheritdoc />
    public void ClearEstimatedRecordTokens(string harnessId, string sourceLocator, EstimatedRecordTokens estimated) =>
        recordWriter.ClearEstimatedRecordTokens(harnessId, sourceLocator, estimated);

    /// <inheritdoc />
    public void WriteProblem(CollectedProblem problem) =>
        recordWriter.WriteProblem(problem);

    /// <inheritdoc />
    public void DeleteProblem(string problemKey) =>
        recordWriter.DeleteProblem(problemKey);

    /// <inheritdoc />
    public void ReplaceSessionProjection(StoredSessionProjection projection) =>
        projectionStore.ReplaceSessionProjection(projection);

    /// <inheritdoc />
    public void ReplaceSessionProjections(IEnumerable<StoredSessionProjection> projections) =>
        projectionStore.ReplaceSessionProjections(projections);

    /// <inheritdoc />
    public void DeleteSessionProjection(string sessionId) =>
        projectionStore.DeleteSessionProjection(sessionId);

    /// <inheritdoc />
    public void ReplaceSessionTurns(string sessionId, IEnumerable<StoredSessionTurn> turns) =>
        projectionStore.ReplaceSessionTurns(sessionId, turns);

    /// <inheritdoc />
    public void ReplaceRuns(IEnumerable<StoredRun> runs) =>
        projectionStore.ReplaceRuns(runs);

    /// <inheritdoc />
    public void DeleteRun(string runId) =>
        projectionStore.DeleteRun(runId);

    /// <inheritdoc />
    public void ReplaceExecutions(IEnumerable<StoredExecution> executions) =>
        projectionStore.ReplaceExecutions(executions);

    /// <inheritdoc />
    public void DeleteExecutionsForRun(string runId) =>
        projectionStore.DeleteExecutionsForRun(runId);

    /// <inheritdoc />
    public void ReplaceHarnessRollups(IEnumerable<StoredHarnessRollup> rollups) =>
        projectionStore.ReplaceHarnessRollups(rollups);

    /// <inheritdoc />
    public void DeleteHarnessRollup(string harnessId) =>
        projectionStore.DeleteHarnessRollup(harnessId);

    /// <inheritdoc />
    public void ReplaceFindings(IEnumerable<StoredFinding> findings) =>
        projectionStore.ReplaceFindings(findings);

    /// <inheritdoc />
    public void DeleteFindingsForSession(string sessionId) =>
        projectionStore.DeleteFindingsForSession(sessionId);

    /// <inheritdoc />
    public void ReplacePrediction(StoredPrediction prediction) =>
        projectionStore.ReplacePrediction(prediction);

    /// <inheritdoc />
    public void DeletePrediction(string predictionId) =>
        projectionStore.DeletePrediction(predictionId);
}

/// <summary>
/// Write-side SQL construction and transactional helpers shared by <see cref="SqliteRelationalStore"/>.
/// </summary>
public abstract class SqliteRelationalStoreWriteBase : SqliteRelationalStoreReaderBase
{
    /// <inheritdoc />
    public const string ConstraintViolatedCode = StoreErrorCodes.ConstraintViolatedCode;

    /// <inheritdoc />
    public const string JsonTextRefusedCode = StoreErrorCodes.JsonTextRefusedCode;

    /// <summary>Initializes the write-side helpers over <paramref name="lifecycle"/>.</summary>
    /// <param name="lifecycle">Lifecycle of the store.</param>
    private protected SqliteRelationalStoreWriteBase(StoreLifecycle lifecycle)
        : base(lifecycle)
    {
    }

    private protected static string ResolveDatabasePath(DashOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return CanonDbPath.Resolve(options.DatabasePath, null, null);
    }

    private protected static void AppendWriteMarkerAdvance(SqlBatch batch, SortedSet<string>? dirtyKeys) =>
        StoreWriteMarker.AppendWriteMarkerAdvance(batch, dirtyKeys);

    private protected static string GuardedText(string tableName, string columnName, string? value) =>
        SqlText.GuardedText(tableName, columnName, value);

    private protected static string GuardedNonEmptyText(string tableName, string columnName, string? value) =>
        SqlText.GuardedNonEmptyText(tableName, columnName, value);

    private protected static double RequireFiniteReal(string tableName, string columnName, double value) =>
        SqlText.RequireFiniteReal(tableName, columnName, value);

    private protected static void RequireMatchedPair(
        bool hasFirst,
        bool hasSecond,
        string tableName,
        string firstColumn,
        string secondColumn) =>
        SqlText.RequireMatchedPair(hasFirst, hasSecond, tableName, firstColumn, secondColumn);

    private protected static void AppendOptionalTextChild(
        SqlBatch batch,
        string tableName,
        string keyColumn,
        string keyValue,
        string valueColumn,
        string? value) =>
        SqlText.AppendOptionalTextChild(batch, tableName, keyColumn, keyValue, valueColumn, value);

    private protected static void AppendOptionalLongChild(
        SqlBatch batch,
        string tableName,
        string keyColumn,
        string keyValue,
        string valueColumn,
        long? value) =>
        SqlText.AppendOptionalLongChild(batch, tableName, keyColumn, keyValue, valueColumn, value);

    private protected static void AppendContentParts(SqlBatch batch, string spanId, IReadOnlyList<CollectedContentPart>? parts) =>
        RecordContentSql.AppendContentParts(batch, spanId, parts);

    private protected static void AppendToolDefinitions(SqlBatch batch, string spanId, IReadOnlyList<CollectedToolDefinition>? definitions) =>
        RecordContentSql.AppendToolDefinitions(batch, spanId, definitions);

    private protected static void AppendOptionalNonEmptyTextChild(
        SqlBatch batch,
        string tableName,
        string keyColumn,
        string keyValue,
        string valueColumn,
        string? value) =>
        SqlText.AppendOptionalNonEmptyTextChild(batch, tableName, keyColumn, keyValue, valueColumn, value);

    private protected static string FormatSourceKind(SourceKind kind) =>
        StoredVocabulary.FormatSourceKind(kind);

    private protected static string FormatRecordOp(RecordOp op) =>
        StoredVocabulary.FormatRecordOp(op);

    private protected static string FormatRecordKind(RecordKind kind) =>
        StoredVocabulary.FormatRecordKind(kind);

    private protected static string FormatRecordStatus(RecordStatus status) =>
        StoredVocabulary.FormatRecordStatus(status);

    private protected static string FormatTokenClass(TokenClass tokenClass) =>
        StoredVocabulary.FormatTokenClass(tokenClass);

    private protected static string FormatContentBucket(ContentBucket bucket) =>
        StoredVocabulary.FormatContentBucket(bucket);
}
