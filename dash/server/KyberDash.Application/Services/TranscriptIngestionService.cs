using System.Globalization;
using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Repositories;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>
/// Canonical span normalization and local transcript ingestion backed by
/// <see cref="IRelationalStoreWriter"/>, <see cref="IOperationalStore"/>, and
/// <see cref="HarnessSourceRegistry"/>.
/// </summary>
/// <remarks>
/// Every write path into normalized telemetry tables goes through this service: OTLP admission,
public class TranscriptIngestionService : ITranscriptIngestionService
{
    /// <summary>Diagnostic code emitted when a local source unit cannot be read or parsed.</summary>
    public const string SourceUnreadableCode = "SOURCE_UNREADABLE";

    /// <summary>Most records outside any session whose text one write deletes.</summary>
    private const int RecordsPerTextDeletion = 500;

    /// <summary>How often a deletion pass checks what is left when the store is written to meanwhile.</summary>
    private const int MaxLeftoverChecks = 3;

    private readonly IRelationalStoreWriter writer;
    private readonly IOperationalStore operationalStore;
    private readonly ITextRetentionStore textRetention;
    private readonly IHarnessSourceRegistry sourceRegistry;
    private readonly IReadOnlyDictionary<string, IHarnessMapper> mappersByHarness;
    private readonly IHarnessFileSystem fileSystem;
    private readonly string homeDirectory;
    private readonly string stateDirectory;
    private readonly TimeProvider time;
    private readonly ILoadedModelSizes? loadedModels;


    /// <summary>
    /// Initializes a relational <see cref="TranscriptIngestionService"/> persisting batches and
    /// operational state exclusively through <see cref="IRelationalStoreWriter"/> and
    /// <see cref="IOperationalStore"/>.
    /// </summary>
    /// <param name="writer">Relational store writer receiving mapped batches and ingest problems.</param>
    /// <param name="operationalStore">Operational store managing checkpoints, refresh runs, retention stamps, and quarantine.</param>
    /// <param name="textRetention">Finds and deletes captured text the operator no longer wants to keep.</param>
    /// <param name="sourceRegistry">Registry discovering and reading local harness source units.</param>
    /// <param name="fileSystem">Filesystem seam used when reading local source units.</param>
    /// <param name="homeDirectory">Home directory rooting local source discovery.</param>
    /// <param name="timeProvider">Clock seam stamping refresh timestamps.</param>
    /// <param name="mappers">Pure per-harness mappers translating native units to relational batches.</param>
    /// <param name="options">Application options supplying state directory overrides.</param>
    /// <param name="stateDirectory">Explicit state directory resolved by the composition root through
    /// <see cref="ServerStateRepository.ResolveStateDirectory"/>, so the <c>KYBERDASH_STATE_DIR</c>
    /// override applies; when omitted, <paramref name="options"/>' state directory, then
    /// <c>.kyberdash</c> under <paramref name="homeDirectory"/>, apply.</param>
    /// <param name="loadedModels">Sizes a local model server has its models loaded with; when omitted, live turns are stored without them.</param>
    public TranscriptIngestionService(
        IRelationalStoreWriter writer,
        IOperationalStore operationalStore,
        ITextRetentionStore textRetention,
        IHarnessSourceRegistry sourceRegistry,
        IHarnessFileSystem fileSystem,
        string homeDirectory,
        TimeProvider timeProvider,
        IReadOnlyList<IHarnessMapper>? mappers = null,
        DashOptions? options = null,
        string? stateDirectory = null,
        ILoadedModelSizes? loadedModels = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(operationalStore);
        ArgumentNullException.ThrowIfNull(textRetention);
        ArgumentNullException.ThrowIfNull(sourceRegistry);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(homeDirectory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this.writer = writer;
        this.operationalStore = operationalStore;
        this.textRetention = textRetention;
        this.sourceRegistry = sourceRegistry;
        mappersByHarness = HarnessMapperLookup.Build(mappers);
        this.fileSystem = fileSystem;
        this.time = timeProvider;
        this.loadedModels = loadedModels;
        this.homeDirectory = Path.GetFullPath(homeDirectory);

        this.stateDirectory = !string.IsNullOrWhiteSpace(stateDirectory)
            ? Path.GetFullPath(stateDirectory)
            : !string.IsNullOrWhiteSpace(options?.StateDirectory)
                ? Path.GetFullPath(options.StateDirectory)
                : Path.Combine(this.homeDirectory, CanonDbPath.DefaultDirectoryName);
    }

    /// <inheritdoc />
    public IngestOutcome IngestSpans(IReadOnlyList<OtlpSpan> spans)
    {
        ArgumentNullException.ThrowIfNull(spans);
        if (spans.Count == 0)
        {
            return new IngestOutcome(0, 0, 0);
        }

        return CanonIngestPipeline.NormalizeBatch(spans).WriteTo(writer, operationalStore, loadedModels);
    }

    /// <inheritdoc />
    public RefreshReport RefreshHarnessSources(int historyWeeks = 2)
    {
        return RefreshRelationalSources(historyWeeks, harnessIds: null);
    }

    /// <inheritdoc />
    public RefreshReport RefreshHarnessSources(int historyWeeks, IReadOnlyCollection<string> harnessIds)
    {
        ArgumentNullException.ThrowIfNull(harnessIds);
        return RefreshRelationalSources(historyWeeks, harnessIds);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ResolveLocalHarnesses(IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        List<string> harnessIds = [];
        foreach (string name in names)
        {
            IReadOnlyList<string> matches = LocalHarnessesNamed(name);
            if (matches.Count == 0)
            {
                throw UnknownLocalHarness($"'{name.Trim()}' has no local history to import.", sourceRegistry.LocalHarnessIds);
            }

            harnessIds.AddRange(matches.Except(harnessIds, StringComparer.Ordinal));
        }

        return harnessIds.Count > 0 ? harnessIds : throw UnknownLocalHarness("No harness was named.", sourceRegistry.LocalHarnessIds);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> LocalHarnessesNamed(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string given = name.Trim();
        string id = CanonPricing.NormalizeHarnessName(name);

        // The name as given comes first: an alias can narrow a family, as "kilo-code" does, to one of its members.
        // A name that does not say which client it means, such as "claude", stands for its family.
        string[] candidates = id.EndsWith("-unclassified", StringComparison.Ordinal)
            ? [given, id, CanonPricing.HarnessFamily(id)]
            : [given, id];
        foreach (string candidate in candidates)
        {
            string? exact = sourceRegistry.LocalHarnessIds.FirstOrDefault(member => string.Equals(member, candidate, StringComparison.OrdinalIgnoreCase));
            string[] matches = exact is not null
                ? [exact]
                : [.. sourceRegistry.LocalHarnessIds.Where(member => string.Equals(CanonPricing.HarnessFamily(member), candidate, StringComparison.OrdinalIgnoreCase))];
            if (matches.Length > 0)
            {
                return matches;
            }
        }

        return [];
    }

    private static DashValidationException UnknownLocalHarness(string problem, IReadOnlyList<string> local) =>
        new("IMPORT_HARNESS_UNKNOWN", $"{problem} Choose from: {string.Join(", ", local)}.");

    /// <inheritdoc />
    public RefreshReport RefreshPluginSessionFiles(string harnessId, IReadOnlyCollection<string> sessionKeys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        ArgumentNullException.ThrowIfNull(sessionKeys);

        DateTimeOffset commandStarted = time.GetUtcNow();
        if (sessionKeys.Count == 0)
        {
            return UnloggedRefreshReport([], commandStarted);
        }

        IHarnessSourceReader? reader = sourceRegistry.GetReader(harnessId);
        if (reader is null || HarnessMapperLookup.Resolve(mappersByHarness, harnessId) is null)
        {
            return UnloggedRefreshReport([], commandStarted);
        }

        DateTimeOffset windowStart = commandStarted.AddDays(-7.0 * CanonRefreshEngine.DefaultHistoryWeeks);
        string coveredFromUtc = FormatUtc(windowStart);
        string coveredThroughUtc = FormatUtc(commandStarted);
        SourceDiscoveryContext context = new(
            HomeDirectory: homeDirectory,
            StateDirectory: stateDirectory,
            FileSystem: fileSystem,
            SinceUtc: windowStart);
        SourceDiscoveryResult discovery = reader.Discover(context);
        DiscoveryProblems.Store(discovery, writer);

        HashSet<string> wantedStems = new(sessionKeys, StringComparer.Ordinal);
        List<RefreshSourceStatusRow> rows = [];
        HashSet<string> sessionKeysRead = new(StringComparer.Ordinal);
        foreach (SourceUnit unit in discovery.Sources)
        {
            // A session id arrives as data, so the file is matched by comparing its stem against
            // discovery results — never by joining the id into a path, which a crafted id could
            // aim outside the sessions root.
            if (!wantedStems.Contains(Path.GetFileNameWithoutExtension(unit.SourceKey)))
            {
                continue;
            }

            rows.Add(ProcessRelationalSourceUnit(
                unit,
                commandStarted,
                coveredFromUtc,
                coveredThroughUtc,
                coveredThroughUtc,
                sessionKeysRead));
        }

        return UnloggedRefreshReport(rows, commandStarted, sessionKeysRead.Count);
    }

    /// <inheritdoc />
    public RefreshReport RereadCheckpointedSources(IReadOnlyCollection<string> harnessIds)
    {
        ArgumentNullException.ThrowIfNull(harnessIds);

        DateTimeOffset commandStarted = time.GetUtcNow();
        DateTimeOffset windowStart = commandStarted.AddDays(-7.0 * CanonRefreshEngine.DefaultHistoryWeeks);
        string coveredFromUtc = FormatUtc(windowStart);
        string coveredThroughUtc = FormatUtc(commandStarted);

        // Discovery is not limited to the history window: the caller records this pass as complete
        // once, so a checkpointed unit last written before the window would otherwise never be
        // replaced. The checkpoint check below keeps the pass to units the store already knows. The
        // floor is the earliest instant rather than none, because a reader given a cutoff still lists
        // a file it cannot stat, which then fails loudly instead of vanishing from the pass.
        SourceDiscoveryContext context = new(
            HomeDirectory: homeDirectory,
            StateDirectory: stateDirectory,
            FileSystem: fileSystem,
            SinceUtc: DateTimeOffset.MinValue);

        List<RefreshSourceStatusRow> rows = [];
        HashSet<string> sessionKeysRead = new(StringComparer.Ordinal);
        HashSet<string> visitedHarnesses = new(StringComparer.Ordinal);
        bool clearedAny = false;
        foreach (string harnessId in harnessIds)
        {
            if (string.IsNullOrWhiteSpace(harnessId) || !visitedHarnesses.Add(harnessId))
            {
                continue;
            }

            // A harness with no reader or mapper discovers nothing, so none of its checkpointed
            // units is rediscovered and the clear below still removes their stored estimates.
            HashSet<string> discoveredKeys = new(StringComparer.Ordinal);
            IHarnessSourceReader? reader = sourceRegistry.GetReader(harnessId);
            if (reader is null || HarnessMapperLookup.Resolve(mappersByHarness, harnessId) is null)
            {
                clearedAny |= ClearEstimatesOfVanishedUnits(harnessId, discoveredKeys, rows);
                continue;
            }

            SourceDiscoveryResult discovery = reader.Discover(context);
            DiscoveryProblems.Store(discovery, writer);

            foreach (SourceUnit unit in discovery.Sources)
            {
                if (!string.Equals(unit.HarnessId, harnessId, StringComparison.Ordinal))
                {
                    continue;
                }

                _ = discoveredKeys.Add(unit.SourceKey);

                // Only a unit the store already knows is replaced; a never-imported file stays for
                // the next folder import to pick up, so this pass cannot widen what was collected.
                if (operationalStore.GetSourceCheckpoint(unit.HarnessId, unit.SourceKey) is null)
                {
                    continue;
                }

                RefreshSourceStatusRow row = ProcessRelationalSourceUnit(
                    unit,
                    commandStarted,
                    coveredFromUtc,
                    coveredThroughUtc,
                    coveredThroughUtc,
                    sessionKeysRead);
                rows.Add(row);
                clearedAny |= string.Equals(row.Status, "committed", StringComparison.Ordinal);
            }

            clearedAny |= ClearEstimatesOfVanishedUnits(harnessId, discoveredKeys, rows);
        }

        // The writes above already mark the sessions they changed. Moving the marker once more without
        // naming a changed session makes the next pass a full one whatever an earlier pass left behind, as the
        // clean path does.
        if (clearedAny)
        {
            operationalStore.AdvanceWriteMarker();
            operationalStore.ClearProjectionDirtyState();
        }

        return UnloggedRefreshReport(rows, commandStarted, sessionKeysRead.Count);
    }

    /// <summary>
    /// Clears to not measured the token values that an earlier parser contract version stored as
    /// estimates for each checkpointed unit of <paramref name="harnessId"/> whose source key is not
    /// among the units discovery returned in this pass, since such a unit cannot be re-read to
    /// replace them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// "Not rediscovered" covers a deleted file, a root discovery could not list, and a unit whose
    /// file still exists but is now keyed differently (a database re-keyed from one unit per file to
    /// one unit per conversation): in each case the old checkpoint's rows are never replaced.
    /// </para>
    /// <para>
    /// The values are named by <see cref="HarnessSourceRegistry.EstimatedRecordTokensStoredUnder"/>
    /// for the checkpoint's version. A checkpoint whose last status is not <c>ok</c> may carry the
    /// new version while its stored rows are still the old ones (a failed read stamps the version it
    /// tried), so it is treated as holding rows of <see cref="HarnessSourceRegistry.DefaultParserContractVersion"/>;
    /// the newer readers store none of the values cleared, so this never removes a measured value.
    /// </para>
    /// <para>
    /// Sessions, records, text and harness-reported counts stay, and the checkpoint keeps its version,
    /// so a file that comes back is still re-read in full. A clear that fails is a failed unit row,
    /// which keeps the one-time marker absent.
    /// </para>
    /// </remarks>
    /// <param name="harnessId">Harness whose checkpoints are checked.</param>
    /// <param name="discoveredKeys">Source keys discovery listed for the harness in this pass.</param>
    /// <param name="rows">Pass rows the cleared and failed units are added to.</param>
    /// <returns><see langword="true"/> when estimated values were cleared for at least one unit.</returns>
    private bool ClearEstimatesOfVanishedUnits(
        string harnessId,
        HashSet<string> discoveredKeys,
        List<RefreshSourceStatusRow> rows)
    {
        bool clearedAny = false;
        foreach (SourceCheckpoint checkpoint in operationalStore.ListSourceCheckpoints(harnessId))
        {
            if (discoveredKeys.Contains(checkpoint.SourceKey))
            {
                continue;
            }

            string storedVersion = string.Equals(checkpoint.LastStatus, "ok", StringComparison.Ordinal)
                ? checkpoint.ParserContractVersion
                : HarnessSourceRegistry.DefaultParserContractVersion;
            EstimatedRecordTokens estimated = HarnessSourceRegistry.EstimatedRecordTokensStoredUnder(harnessId, storedVersion);
            if (estimated == EstimatedRecordTokens.None)
            {
                continue;
            }

            try
            {
                writer.ClearEstimatedRecordTokens(harnessId, checkpoint.SourceKey, estimated);
                rows.Add(new RefreshSourceStatusRow(harnessId, checkpoint.SourceKey, "cleared", 0));
                clearedAny = true;
            }
            catch (Exception ex) when (CanonRefreshEngine.IsSourceUnitFailure(ex))
            {
                string safeMessage = SafeProblemMessage(
                    ex.Message,
                    string.Create(CultureInfo.InvariantCulture, $"Failed to clear the estimated tokens of source unit '{checkpoint.SourceKey}'."));
                rows.Add(new RefreshSourceStatusRow(harnessId, checkpoint.SourceKey, "failed", 0, safeMessage));
            }
        }

        return clearedAny;
    }

    /// <summary>
    /// Builds a pass report that claims no run id and no history coverage, for a pass that writes
    /// no <c>refresh_run</c> row.
    /// </summary>
    private static RefreshReport UnloggedRefreshReport(
        List<RefreshSourceStatusRow> rows,
        DateTimeOffset commandStarted,
        int sessions = 0)
    {
        int failedCount = rows.Count(static r => string.Equals(r.Status, "failed", StringComparison.Ordinal));
        return new RefreshReport(
            RunId: string.Empty,
            HistoryWeeks: 0,
            CommandStartedAt: FormatUtc(commandStarted),
            Rows: rows,
            Sessions: sessions,
            Runs: 0,
            Executions: 0,
            Rollups: 0,
            ExitCode: failedCount > 0 ? 1 : 0);
    }

    /// <inheritdoc />
    public PurgeExpiredContentResult PurgeExpiredContent(DateTimeOffset? now = null)
    {
        if (operationalStore.ReadSettings().TextDeletionDays is not int days)
        {
            return new PurgeExpiredContentResult(0, null);
        }

        DateTimeOffset cutoff = (now ?? time.GetUtcNow()).AddDays(-days);
        int purged = 0;
        foreach (string sessionKey in textRetention.SessionsWithTextIdleSince(cutoff))
        {
            // The operator can turn deletion off, or keep more days, while a long first pass runs. Text cannot be
            // brought back, so each session checks that the choice this pass started with still stands.
            if (!IsStillChosen(days))
            {
                return new PurgeExpiredContentResult(purged, null);
            }

            // A session with records the projection has not read yet keeps its text until the next pass, and so
            // does one that goes on between this check and the write.
            long writeMarker = operationalStore.GetWriteMarker();
            if (IsProjected(sessionKey, writeMarker))
            {
                purged += textRetention.DeleteSessionText(sessionKey, cutoff, writeMarker);
            }
        }

        // Records outside any session have no projection to wait for, so they go in groups of a bounded size.
        foreach (string[] recordIds in textRetention.RecordsWithTextOutsideSessions(cutoff).Chunk(RecordsPerTextDeletion))
        {
            if (!IsStillChosen(days))
            {
                return new PurgeExpiredContentResult(purged, null);
            }

            purged += textRetention.DeleteTextOutsideSessions(recordIds, cutoff, operationalStore.GetWriteMarker());
        }

        string cutoffUtc = FormatUtc(cutoff);
        return new PurgeExpiredContentResult(purged, RecordFinished(days, cutoff, cutoffUtc) ? cutoffUtc : null);
    }

    /// <summary>Records the cutoff when no text from before it is left and the operator's choice still stands.</summary>
    /// <remarks>
    /// A delete can keep some of its text, for example of a record that joined a session since it was listed, so the
    /// store is asked again. The write that records the cutoff refuses when a record was written since the first
    /// question, or when the setting changed. Then everything is asked again, a few times at most: the next pass can
    /// still finish.
    /// </remarks>
    private bool RecordFinished(int days, DateTimeOffset cutoff, string cutoffUtc)
    {
        for (int check = 0; check < MaxLeftoverChecks; check++)
        {
            long writeMarker = operationalStore.GetWriteMarker();
            if (!IsStillChosen(days)
                || textRetention.RecordsWithTextOutsideSessions(cutoff).Count > 0
                || textRetention.SessionsWithTextIdleSince(cutoff).Count > 0)
            {
                return false;
            }

            if (textRetention.RecordTextDeleted(days, cutoffUtc, writeMarker))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsStillChosen(int days) => operationalStore.ReadSettings().TextDeletionDays == days;

    /// <summary>Whether the stored projection covers every record a session had at a write marker.</summary>
    /// <remarks>
    /// The keys written since the last pass tell which sessions are behind only when their range starts where that
    /// pass ended. After a pass that broke off the range can start later, and then names too few sessions.
    /// </remarks>
    private bool IsProjected(string sessionKey, long marker)
    {
        if (operationalStore.GetProjectionState() is not { } projected)
        {
            return false;
        }

        DirtyProjectionState? dirty = operationalStore.GetProjectionDirtyState();
        return dirty is null
            ? projected.RecordsMarker == marker
            : dirty is { IsWildcard: false, Keys: not null }
                && dirty.FromSeq == projected.RecordsMarker
                && dirty.ToSeq == marker
                && !dirty.Keys.Contains(sessionKey, StringComparer.Ordinal);
    }

    /// <summary>Discovers every harness's sources in one result, or one result for each of <paramref name="harnessIds"/>.</summary>
    private IEnumerable<SourceDiscoveryResult> Discover(SourceDiscoveryContext context, IReadOnlyCollection<string>? harnessIds) =>
        harnessIds is null
            ? [sourceRegistry.DiscoverAll(context)]
            : harnessIds.Select(harnessId => sourceRegistry.DiscoverForHarness(harnessId, context));

    private RefreshReport RefreshRelationalSources(int historyWeeks, IReadOnlyCollection<string>? harnessIds)
    {
        int weeks = CanonRefreshEngine.NormalizeHistoryWeeks(historyWeeks) ?? CanonRefreshEngine.DefaultHistoryWeeks;
        DateTimeOffset commandStarted = time.GetUtcNow();
        DateTimeOffset windowStart = commandStarted.AddDays(-7.0 * weeks);
        string coveredFromUtc = FormatUtc(windowStart);
        string coveredThroughUtc = FormatUtc(commandStarted);
        string importedAtUtc = coveredThroughUtc;

        string trigger = harnessIds is null ? "refresh" : RefreshRunRow.ScopedImportTrigger;
        string runId = Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture);
        operationalStore.UpsertRefreshRun(new RefreshRunRow(
            Id: runId,
            StartedAt: importedAtUtc,
            CompletedAt: null,
            Status: "running",
            Pid: Environment.ProcessId,
            Trigger: trigger,
            Summary: null,
            HistoryWeeks: weeks));

        bool runClosed = false;
        try
        {
            SourceDiscoveryContext context = new(
                HomeDirectory: homeDirectory,
                StateDirectory: stateDirectory,
                FileSystem: fileSystem,
                SinceUtc: windowStart);
            List<SourceUnit> units = [];
            List<RefreshSourceStatusRow> rows = [];
            int unreadCount = 0;
            foreach (SourceDiscoveryResult discovery in Discover(context, harnessIds))
            {
                DiscoveryProblems.Store(discovery, writer);
                units.AddRange(discovery.Sources);
                rows.AddRange(discovery.UnreadSources.Select(static unread =>
                    new RefreshSourceStatusRow(unread.HarnessId, unread.SourceKey, "failed", 0, unread.Reason)));
                unreadCount += discovery.UnreadSources.Count;
            }

            HashSet<string> sessionKeys = new(StringComparer.Ordinal);

            foreach (SourceUnit unit in units)
            {
                if (sourceRegistry.IsExcluded(unit.HarnessId))
                {
                    rows.Add(new RefreshSourceStatusRow(unit.HarnessId, unit.SourceKey, "skipped", 0));
                    continue;
                }

                rows.Add(ProcessRelationalSourceUnit(
                    unit,
                    commandStarted,
                    coveredFromUtc,
                    coveredThroughUtc,
                    importedAtUtc,
                    sessionKeys));
            }

            int failedCount = rows.Count(static r => string.Equals(r.Status, "failed", StringComparison.Ordinal));
            int exitCode = failedCount > 0 ? 1 : 0;

            // A database that cannot be opened may stay that way, as one macOS denies access to does. The report
            // counts it as failed, but the run still covered every other source, so its window stands.
            bool covered = failedCount == unreadCount;
            string unreadNote = unreadCount > 0
                ? string.Create(CultureInfo.InvariantCulture, $", {unreadCount} database(s) could not be read")
                : string.Empty;
            string summary = covered
                ? string.Create(CultureInfo.InvariantCulture, $"{rows.Count - unreadCount} source unit(s), {sessionKeys.Count} session(s){unreadNote}")
                : string.Create(CultureInfo.InvariantCulture, $"{failedCount} of {rows.Count} source unit(s) failed");

            operationalStore.UpsertRefreshRun(new RefreshRunRow(
                Id: runId,
                StartedAt: importedAtUtc,
                CompletedAt: FormatUtc(time.GetUtcNow()),
                Status: covered ? "success" : "failure",
                Pid: Environment.ProcessId,
                Trigger: trigger,
                Summary: summary,
                HistoryWeeks: weeks));
            runClosed = true;

            return new RefreshReport(
                RunId: runId,
                HistoryWeeks: weeks,
                CommandStartedAt: importedAtUtc,
                Rows: rows,
                Sessions: sessionKeys.Count,
                Runs: 0,
                Executions: 0,
                Rollups: 0,
                ExitCode: exitCode);
        }
        catch (Exception ex) when (!runClosed)
        {
            string safeSummary = SafeProblemMessage(ex.Message, "Source refresh failed.");
            try
            {
                operationalStore.UpsertRefreshRun(new RefreshRunRow(
                    Id: runId,
                    StartedAt: importedAtUtc,
                    CompletedAt: FormatUtc(time.GetUtcNow()),
                    Status: "failure",
                    Pid: Environment.ProcessId,
                    Trigger: trigger,
                    Summary: safeSummary,
                    HistoryWeeks: weeks));
            }
            // slopwatch-ignore: SW003 any failure recording the failure run (DashException, which covers SqliteExecutionException and DashValidationException from UpsertRefreshRun, or IOException, UnauthorizedAccessException, InvalidOperationException or ArgumentException) is swallowed here so throw rethrows the original exception; the recording failure is secondary to the root cause
            catch (Exception exception) when (exception is DashException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
            }

            throw;
        }
    }

    private RefreshSourceStatusRow ProcessRelationalSourceUnit(
        SourceUnit unit,
        DateTimeOffset commandStarted,
        string coveredFromUtc,
        string coveredThroughUtc,
        string importedAtUtc,
        HashSet<string> sessionKeys)
    {
        SourceCheckpoint? existing = operationalStore.GetSourceCheckpoint(unit.HarnessId, unit.SourceKey);
        CoverageInterval requested = new(coveredFromUtc, coveredThroughUtc);
        CoverageRequest request = new(unit.RevisionToken, unit.ParserContractVersion);

        if (CanonRefreshEngine.CheckpointIsReusable(existing, request)
            && CanonRefreshEngine.UncoveredIntervals(existing, requested, request).Count == 0)
        {
            return new RefreshSourceStatusRow(unit.HarnessId, unit.SourceKey, "skipped", 0);
        }

        IHarnessSourceReader? reader = sourceRegistry.GetReader(unit.HarnessId);
        IHarnessMapper? mapper = HarnessMapperLookup.Resolve(mappersByHarness, unit.HarnessId);
        if (reader is null || mapper is null)
        {
            return new RefreshSourceStatusRow(unit.HarnessId, unit.SourceKey, "skipped", 0);
        }

        try
        {
            NativeSourceUnit? nativeUnit = reader.Read(unit, fileSystem);
            if (nativeUnit is null)
            {
                throw new FileNotFoundException(
                    string.Create(CultureInfo.InvariantCulture, $"Source unit '{unit.SourceKey}' could not be read."),
                    unit.SourceKey);
            }

            CollectedBatch batch = mapper.Map(nativeUnit, commandStarted);

            // Clear the unit's earlier failure before writing: if anything below fails, the catch records it
            // again, so no committed write is ever paired with a stale failure, nor a failure with no problem.
            writer.DeleteProblem(CanonRefreshEngine.SourceUnreadableProblemKey(unit.HarnessId, unit.SourceKey));
            if (existing?.LastSuccessUtc is not null)
            {
                // One transaction: a refused write keeps the stored rows, including spans shared with another source.
                writer.ReplaceSource(batch);
            }
            else
            {
                writer.WriteBatch(batch);
            }

            foreach (CollectedSession session in batch.Sessions)
            {
                if (!string.IsNullOrWhiteSpace(session.SessionKey))
                {
                    _ = sessionKeys.Add(session.SessionKey);
                }
            }

            SourceCheckpoint updatedCheckpoint = new(
                HarnessId: unit.HarnessId,
                SourceKey: unit.SourceKey,
                ProviderId: unit.ProviderId,
                ParserId: unit.ParserId,
                ParserContractVersion: unit.ParserContractVersion,
                Format: unit.Format,
                SourceRootLabel: unit.SourceRootLabel,
                RevisionToken: unit.RevisionToken,
                CoveredFromUtc: coveredFromUtc,
                CoveredThroughUtc: coveredThroughUtc,
                LastAttemptUtc: importedAtUtc,
                LastSuccessUtc: importedAtUtc,
                LastStatus: "ok",
                LastErrorCode: null,
                UnitCount: 1,
                RecordCount: batch.Records.Count);

            operationalStore.UpsertSourceCheckpoint(updatedCheckpoint);
            return new RefreshSourceStatusRow(unit.HarnessId, unit.SourceKey, "committed", batch.Records.Count);
        }
        catch (Exception ex) when (CanonRefreshEngine.IsSourceUnitFailure(ex))
        {
            string safeMessage = SafeProblemMessage(
                ex.Message,
                string.Create(CultureInfo.InvariantCulture, $"Failed to read or parse source unit '{unit.SourceKey}'."));

            CollectedProblem problem = new(
                ProblemKey: CanonRefreshEngine.SourceUnreadableProblemKey(unit.HarnessId, unit.SourceKey),
                Severity: "error",
                Code: SourceUnreadableCode,
                Message: safeMessage,
                SpanId: null,
                Location: string.IsNullOrWhiteSpace(unit.SourceKey) ? null : unit.SourceKey,
                SessionKey: null,
                HarnessId: unit.HarnessId,
                TimestampUtc: importedAtUtc,
                Stack: SafeOptionalText(ex.StackTrace));

            writer.WriteProblem(problem);

            SourceCheckpoint failedCheckpoint = new(
                HarnessId: unit.HarnessId,
                SourceKey: unit.SourceKey,
                ProviderId: unit.ProviderId,
                ParserId: unit.ParserId,
                ParserContractVersion: unit.ParserContractVersion,
                Format: unit.Format,
                SourceRootLabel: unit.SourceRootLabel,
                RevisionToken: unit.RevisionToken,
                CoveredFromUtc: existing?.CoveredFromUtc ?? coveredFromUtc,
                CoveredThroughUtc: existing?.CoveredThroughUtc ?? coveredThroughUtc,
                LastAttemptUtc: importedAtUtc,
                LastSuccessUtc: existing?.LastSuccessUtc,
                LastStatus: "failed",
                LastErrorCode: SourceUnreadableCode,
                UnitCount: 0,
                RecordCount: 0);

            operationalStore.UpsertSourceCheckpoint(failedCheckpoint);
            return new RefreshSourceStatusRow(unit.HarnessId, unit.SourceKey, "failed", 0, safeMessage);
        }
    }

    private static string FormatUtc(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static string SafeProblemMessage(string? message, string fallback) =>
        string.IsNullOrWhiteSpace(message) || JsonDocumentText.IsDocument(message) ? fallback : message;

    private static string? SafeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) || JsonDocumentText.IsDocument(value) ? null : value;
}
