using System.Globalization;
using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>
/// Validated relational-store clean: pause ingestion, wipe the chosen scope, optionally re-ingest,
/// re-project, and always end its own pause.
/// </summary>
/// <remarks>
/// <para>
/// The whole scope is validated before anything is deleted, so a caller that passes a mistyped harness
/// name wipes nothing. The clean ends its pause in a <c>finally</c>: a pause or a wipe that throws does not leave
/// capture switched off until the next restart. A person's own pause is not the clean's to end
/// (<see cref="IOtlpCollectorService.ResumeAfterClean"/>).
/// </para>
/// <para>
/// The wipe deletes the scope's collected sources (each source's records cascade away), the projected
/// session, run, execution, rollup, and finding rows, and the write-marker invalidation that makes the
/// projection pass rebuild from what is left. The relational store keeps collected session identity
/// rows — they are harness-owned, not source-owned — so a clean reports zero sessions deleted while
/// every record, projection, and derived row of the scope is gone. Ingest problems and quarantined
/// spans are operator diagnostics, not telemetry, so they are reported as zero deleted as well.
/// </para>
/// <para>
/// When harnesses share a session key, a harness wipe removes the session's stored results only when they were worked
/// out from records of a wiped harness. The session itself then goes on under the harness whose records are left.
/// </para>
/// </remarks>
public class CleanService : ICleanService
{
    /// <summary>Maximum permitted history lookback window when re-ingesting after a clean.</summary>
    public const int MaxCleanReingestWeeks = JobSchedulerService.MaxImportWeeks;

    /// <summary>Reported harness list when the whole store was wiped.</summary>
    public const string AllHarnessesMarker = "*";

    /// <summary>
    /// Every harness id the store can hold, with the aliases <see cref="CanonPricing.NormalizeHarnessName"/> folds onto
    /// them. Listed one by one: that method also folds any name that starts with "kilo", which would accept a typo.
    /// </summary>
    private static readonly IReadOnlySet<string> KnownHarnesses =
        new HashSet<string>(
        [
            "claude",
            "claude-code",
            "claude-cli",
            "claude-desktop",
            "claude-unclassified",
            "codex",
            "codex-cli",
            "codex-desktop",
            "codex-unclassified",
            "openai-codex",
            "copilot",
            "copilot-chat",
            "github-copilot",
            "copilot-cli",
            "copilot-vscode",
            "copilot-jetbrains",
            "copilot-agent",
            "antigravity",
            "agy",
            "antigravity-cli",
            "antigravity-ide",
            "cursor",
            "cursor-agent",
            "cline",
            "cline-cli",
            "pi",
            "opencode",
            "kilo",
            "kilo-code",
            "kilo-shared-runtime",
            "kilo-vscode-legacy",
            "kimi-code",
            "kimicode",
            "commandcode",
            "command-code",
            "roo",
            "roo-code",
            "roo-cline",
            "devin",
            "warp",
            "droid",
            "gemini",
        ],
        StringComparer.OrdinalIgnoreCase);

    private readonly IRelationalStoreReader reader;
    private readonly IRelationalStoreWriter writer;
    private readonly IProjectionStore projections;
    private readonly IOperationalStore operationalStore;
    private readonly ICanonProjectionService projection;
    private readonly ITranscriptIngestionService ingestion;
    private readonly TimeProvider timeProvider;

    /// <summary>
    /// Initializes a new <see cref="CleanService"/>.
    /// </summary>
    /// <param name="reader">Relational reader counting the scope before it is wiped.</param>
    /// <param name="writer">Relational writer deleting the scope's collected sources.</param>
    /// <param name="projections">Projection store holding the derived rows the report counts.</param>
    /// <param name="operationalStore">Operational store owning the clean stamp and projection invalidation.</param>
    /// <param name="projection">Projection service rebuilding derived state after the wipe.</param>
    /// <param name="ingestion">Ingestion service used for an optional history backfill.</param>
    /// <param name="timeProvider">Clock supplying the clean stamp; defaults to <see cref="TimeProvider.System"/>.</param>
    public CleanService(
        IRelationalStoreReader reader,
        IRelationalStoreWriter writer,
        IProjectionStore projections,
        IOperationalStore operationalStore,
        ICanonProjectionService projection,
        ITranscriptIngestionService ingestion,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(projections);
        ArgumentNullException.ThrowIfNull(operationalStore);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(ingestion);

        this.reader = reader;
        this.writer = writer;
        this.projections = projections;
        this.operationalStore = operationalStore;
        this.projection = projection;
        this.ingestion = ingestion;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public CleanReport CleanDatabase(
        CleanScope scope,
        Action? pauseIngestion = null,
        Action? resumeIngestion = null,
        Func<IReadOnlyList<string>?, int, int>? reingest = null)
    {
        ArgumentNullException.ThrowIfNull(scope);

        IReadOnlyList<string>? canonicalScope = ValidateScope(scope);
        if (scope.ReingestWeeks is int weeks && (weeks < 1 || weeks > MaxCleanReingestWeeks))
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"cleanDatabase: reingestWeeks must be an integer between 1 and {MaxCleanReingestWeeks}, or null"),
                nameof(scope));
        }

        try
        {
            // Inside the try: the pause also flushes the queue, and that write can fail after the pause took effect.
            pauseIngestion?.Invoke();
            StoreWipeReport wipe = Wipe(canonicalScope is null ? null : StoredNamesOf(canonicalScope));

            int? failedUnits = null;
            if (scope.ReingestWeeks is int backfillWeeks)
            {
                failedUnits = reingest is not null
                    ? reingest(canonicalScope, backfillWeeks)
                    : Reingest(canonicalScope, backfillWeeks);
            }

            // After the import, so the summaries hold what came back as well as what was wiped.
            _ = projection.ProjectIncremental();
            _ = projection.ProjectRunsAndHarnesses();

            IReadOnlyList<string> reportedHarnesses = canonicalScope ?? [AllHarnessesMarker];
            return new CleanReport(
                Harnesses: reportedHarnesses,
                Wipe: wipe,
                Reingested: failedUnits is not null,
                HistoryWeeks: scope.ReingestWeeks,
                FailedUnits: failedUnits ?? 0);
        }
        finally
        {
            resumeIngestion?.Invoke();
        }
    }

    /// <summary>
    /// Imports the wiped scope again. A harness KyberDash has no folder reader for is passed over: it has nothing to import.
    /// </summary>
    /// <returns>How many sources could not be read, or <see langword="null"/> when there was nothing to import.</returns>
    private int? Reingest(IReadOnlyList<string>? harnesses, int weeks)
    {
        HashSet<(string HarnessId, string SourceKey)> failedUnits = [];
        if (harnesses is null)
        {
            JobSchedulerService.AddFailedUnits(failedUnits, ingestion.RefreshHarnessSources(weeks));
            return failedUnits.Count;
        }

        string[] local = [.. harnesses.SelectMany(ingestion.LocalHarnessesNamed).Distinct(StringComparer.Ordinal)];
        if (local.Length == 0)
        {
            return null;
        }

        JobSchedulerService.AddFailedUnits(failedUnits, ingestion.RefreshHarnessSources(weeks, local));
        return failedUnits.Count;
    }

    /// <summary>Resolves the harness scope, or <see langword="null"/> for a whole-store wipe.</summary>
    /// <param name="scope">Requested clean scope.</param>
    /// <returns>Normalized harness names in ordinal order, or <see langword="null"/> for everything.</returns>
    /// <exception cref="ArgumentException">The scope is ambiguous, empty, or names an unknown harness.</exception>
    public static IReadOnlyList<string>? ValidateScope(CleanScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (scope.All)
        {
            if (scope.Harnesses is { Count: > 0 })
            {
                throw new ArgumentException("cleanDatabase: ambiguous scope — pass All or Harnesses, not both", nameof(scope));
            }

            return null;
        }

        if (scope.Harnesses is null || scope.Harnesses.Count == 0)
        {
            throw new ArgumentException("cleanDatabase: scope selects nothing — pass All or at least one harness", nameof(scope));
        }

        HashSet<string> known = new(StringComparer.Ordinal);
        foreach (string candidate in scope.Harnesses)
        {
            // Skipping a name would report a clean that left that harness in the store.
            string trimmed = candidate?.Trim() ?? string.Empty;
            if (!KnownHarnesses.Contains(trimmed))
            {
                throw new ArgumentException($"cleanDatabase: '{trimmed}' is not a known harness", nameof(scope));
            }

            known.Add(CanonPricing.NormalizeHarnessName(trimmed));
        }

        return [.. known.Order(StringComparer.Ordinal)];
    }

    /// <summary>Lists the names the store uses for some harnesses, for example <c>claude-desktop</c> for <c>claude-code</c>.</summary>
    /// <remarks>
    /// The dashboard shows such names as one harness, while the store keeps each row under the name it came with. A
    /// clean that matched one name only would leave the rest, and could remove results worked out from it.
    /// </remarks>
    private string[] StoredNamesOf(IReadOnlyList<string> harnesses) =>
    [
        .. reader.Harnesses()
            .Where(name => harnesses.Contains(CanonPricing.NormalizeHarnessName(name), StringComparer.Ordinal))
            .Union(harnesses, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    private StoreWipeReport Wipe(IReadOnlyList<string>? harnesses)
    {
        string nowIso = timeProvider.GetUtcNow().UtcDateTime.ToString(
            "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

        WipeScope scope = ReadScope(harnesses);

        // Findings reference sessions without a foreign key, so the clean removes them itself before
        // the rows they point at disappear.
        foreach (string sessionId in scope.FindingSessionIds)
        {
            projections.DeleteFindingsForSession(sessionId);
        }

        foreach (string sessionId in scope.ProjectedSessionIds)
        {
            projections.DeleteSessionProjection(sessionId);
        }

        foreach (StoredRun run in scope.Runs)
        {
            projections.DeleteRun(run.RunId);
        }

        foreach (StoredHarnessRollup rollup in scope.Rollups)
        {
            projections.DeleteHarnessRollup(rollup.HarnessId);
        }

        foreach (StoredSource source in scope.Sources)
        {
            writer.DeleteSource(source.SourceId);
        }

        // A session another harness shares stays, and must not go on under the name of the wiped one.
        foreach (string harness in harnesses ?? [])
        {
            writer.AssignSessionsToRemainingHarness(harness);
        }

        // The wipe deletes projection rows directly and may delete no source at all, so the pass
        // that follows would otherwise find the marker where the last pass left it and skip:
        // bumping the marker forces a full pass, and the dirty range is cleared in its favour.
        operationalStore.AdvanceWriteMarker();
        operationalStore.ClearProjectionDirtyState();
        operationalStore.SetLastCleanAtUtc(nowIso);

        return new StoreWipeReport(
            RecordsDeleted: scope.Records,
            SessionsDeleted: 0,
            TurnsDeleted: scope.Turns,
            RunsDeleted: scope.Runs.Count,
            ExecutionsDeleted: scope.Executions,
            FindingsDeleted: scope.Findings,
            RollupsDeleted: scope.Rollups.Count,
            ProblemsDeleted: 0,
            QuarantineDeleted: 0,
            LastCleanAt: nowIso);
    }

    private WipeScope ReadScope(IReadOnlyList<string>? harnesses)
    {
        List<CollectedSession> sessions = [];
        if (harnesses is null)
        {
            sessions.AddRange(reader.Sessions());
        }
        else
        {
            foreach (string harness in harnesses)
            {
                sessions.AddRange(reader.Sessions(harness));
            }
        }

        int records = 0;
        if (harnesses is null)
        {
            records = reader.CountRecords();
        }
        else
        {
            foreach (string harness in harnesses)
            {
                records += reader.CountRecords(harness);
            }
        }

        HashSet<string> scopeSessionIds = harnesses is null ? [] : SessionsWithResultsFrom(harnesses, sessions);
        List<string> projectedSessionIds = [.. projections.ListSessionHeaders()
            .Select(static header => header.SessionId)
            .Where(sessionId => harnesses is null || scopeSessionIds.Contains(sessionId))];

        int turns = 0;
        foreach (string sessionId in projectedSessionIds)
        {
            turns += projections.GetSessionTurns(sessionId).Count;
        }

        List<StoredRun> runs = [];
        if (harnesses is null)
        {
            runs.AddRange(projections.ListRuns());
        }
        else
        {
            foreach (string harness in harnesses)
            {
                runs.AddRange(projections.ListRuns(harness));
            }
        }

        HashSet<string> scopeRunIds = new(runs.Select(static run => run.RunId), StringComparer.Ordinal);
        int executions = projections.ListExecutions().Count(execution => scopeRunIds.Contains(execution.RunId));

        int findings = 0;
        HashSet<string> findingSessionIds = new(StringComparer.Ordinal);
        foreach (StoredFindingKey finding in projections.ListFindingKeys())
        {
            bool inScope = harnesses is null
                || (finding.SessionId is not null && scopeSessionIds.Contains(finding.SessionId))
                || (finding.RunId is not null && scopeRunIds.Contains(finding.RunId));
            if (inScope && finding.SessionId is not null)
            {
                findings++;
                findingSessionIds.Add(finding.SessionId);
            }
        }

        List<StoredHarnessRollup> rollups = projections.ListHarnessRollups()
            .Where(rollup => harnesses is null || harnesses.Contains(rollup.HarnessId, StringComparer.Ordinal))
            .ToList();

        List<StoredSource> sources = [];
        if (harnesses is null)
        {
            sources.AddRange(reader.Sources());
        }
        else
        {
            foreach (string harness in harnesses)
            {
                sources.AddRange(reader.Sources(harness));
            }
        }

        return new WipeScope(
            sessions,
            records,
            projectedSessionIds,
            turns,
            runs,
            executions,
            findings,
            findingSessionIds,
            rollups,
            sources);
    }

    /// <summary>Lists the sessions whose stored results a wipe of some harnesses removes.</summary>
    /// <remarks>
    /// Two harnesses can use one session key, and the session row names only the one that wrote last. So the records
    /// decide, and the row counts only for a session without records.
    /// </remarks>
    private HashSet<string> SessionsWithResultsFrom(IReadOnlyList<string> harnesses, List<CollectedSession> sessions)
    {
        HashSet<string> sessionIds = new(sessions.Select(static session => session.SessionKey), StringComparer.Ordinal);
        foreach (IGrouping<string, StoredSessionAttribution> session in reader.SessionAttributions()
            .Where(static attribution => !string.IsNullOrEmpty(attribution.SessionKey))
            .GroupBy(static attribution => attribution.SessionKey, StringComparer.Ordinal))
        {
            if (HasResultsFrom(harnesses, session.Key, [.. session.Select(static attribution => attribution.HarnessId)]))
            {
                sessionIds.Add(session.Key);
            }
            else
            {
                sessionIds.Remove(session.Key);
            }
        }

        return sessionIds;
    }

    private bool HasResultsFrom(IReadOnlyList<string> harnesses, string sessionKey, List<string> sessionHarnesses)
    {
        int wiped = sessionHarnesses.Count(harness => harnesses.Contains(harness, StringComparer.Ordinal));
        if (wiped == 0 || wiped == sessionHarnesses.Count)
        {
            return wiped > 0;
        }

        // The stored results are from before the harnesses shared the key, so they can belong to either one.
        HashSet<string> turnIds = new(projections.GetSessionTurns(sessionKey).Select(static turn => turn.SpanId), StringComparer.Ordinal);
        return reader.SessionRecordsForRebuild(sessionKey)
            .Any(record => turnIds.Contains(record.RecordId) && harnesses.Contains(record.HarnessId, StringComparer.Ordinal));
    }

    private sealed record WipeScope(
        List<CollectedSession> Sessions,
        int Records,
        List<string> ProjectedSessionIds,
        int Turns,
        List<StoredRun> Runs,
        int Executions,
        int Findings,
        HashSet<string> FindingSessionIds,
        List<StoredHarnessRollup> Rollups,
        List<StoredSource> Sources);

}
