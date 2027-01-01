using KyberDash.Data.Collector;

namespace KyberDash.Contracts.Repositories;

/// <summary>
/// Typed relational ingestion writer persisting static collector batches, source deletions,
/// and ingest diagnostic problems into the normalized KyberDash schema.
/// </summary>
public interface IRelationalStoreWriter
{
    /// <summary>
    /// Persists a static collector <paramref name="batch"/> (its <c>source</c>, <c>session</c>,
    /// <c>record</c>, and <c>ingest_problem</c> rows and child extension tables) atomically.
    /// </summary>
    /// <param name="batch">Static collector batch to persist.</param>
    void WriteBatch(CollectedBatch batch);

    /// <summary>
    /// Re-imports one source: deletes the stored <c>source</c> matching <paramref name="batch"/>'s source
    /// (harness, kind and locator), cascading to the records it owns, and writes <paramref name="batch"/>,
    /// in one transaction. A refused write leaves the stored source and its records as they were, so a
    /// span it shares with another source is never lost to a failed re-import.
    /// </summary>
    /// <param name="batch">The source's new batch.</param>
    void ReplaceSource(CollectedBatch batch);

    /// <summary>
    /// Deletes the <c>source</c> identified by <paramref name="sourceId"/>, cascading via
    /// <c>ON DELETE CASCADE</c> to its owned records and child tables.
    /// </summary>
    /// <param name="sourceId">Primary key of the source row to remove.</param>
    void DeleteSource(string sourceId);

    /// <summary>
    /// Gives each session stored under <paramref name="harnessId"/> that has records left, but none of that harness,
    /// to the harness of its latest record. Several harnesses can use one session key, and a session names only the
    /// one that wrote last. The write marks nothing for projection.
    /// </summary>
    /// <param name="harnessId">Harness whose records were deleted.</param>
    void AssignSessionsToRemainingHarness(string harnessId);

    /// <summary>
    /// Deletes the record token values that <paramref name="estimated"/> names as estimates from the
    /// records of the file source <paramref name="sourceLocator"/> of <paramref name="harnessId"/>, so
    /// they read as not measured. Sessions, records, content and every other row stay. The same write marks every
    /// session for projection, because figures worked out from the estimates must go too.
    /// </summary>
    /// <param name="harnessId">Harness owning the source.</param>
    /// <param name="sourceLocator">File source locator, the source unit's key.</param>
    /// <param name="estimated">Which token values of the source were stored as estimates.</param>
    void ClearEstimatedRecordTokens(string harnessId, string sourceLocator, EstimatedRecordTokens estimated);

    /// <summary>
    /// Persists a single collector diagnostic problem into <c>ingest_problem</c> and its
    /// optional child tables.
    /// </summary>
    /// <param name="problem">Diagnostic problem to persist.</param>
    void WriteProblem(CollectedProblem problem);

    /// <summary>
    /// Deletes the <c>ingest_problem</c> row keyed <paramref name="problemKey"/> and its child rows, if
    /// any; a missing key changes nothing.
    /// </summary>
    /// <param name="problemKey">Key of the problem to remove.</param>
    void DeleteProblem(string problemKey);

    /// <summary>
    /// Deletes the problems of a harness whose location is one of <paramref name="locations"/>, except those just
    /// reported again.
    /// </summary>
    /// <param name="harnessId">Harness the problems belong to.</param>
    /// <param name="locations">Locations that were checked, compared exactly.</param>
    /// <param name="reportedProblemKeys">Keys of the problems the check found, which stay.</param>
    void DeleteProblemsNotReported(string harnessId, IReadOnlyCollection<string> locations, IReadOnlyCollection<string> reportedProblemKeys);

    /// <summary>Deletes the problems with one code that belong to a settled session, or to one that is no longer stored.</summary>
    /// <param name="code">Code of the problems.</param>
    /// <param name="settledSessionKeys">Keys of the sessions that no longer have the problem.</param>
    void DeleteSettledSessionProblems(string code, IReadOnlyCollection<string> settledSessionKeys);
}
