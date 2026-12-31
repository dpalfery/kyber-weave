using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;

namespace KyberDash.Application;

/// <summary>Keeps one stored problem for each session that could not be projected, for as long as it cannot.</summary>
/// <param name="writer">Store the problems are kept in.</param>
/// <param name="time">Clock that dates a problem.</param>
internal sealed class SessionProjectionProblems(IRelationalStoreWriter writer, TimeProvider time)
{
    /// <summary>Code of the problem a session that could not be projected has.</summary>
    internal const string Code = "SESSION_PROJECTION_FAILED";

    /// <summary>SQLite result code of a value that is too large to store (<c>SQLITE_TOOBIG</c>).</summary>
    private const int SqliteTooBigResultCode = 18;

    /// <summary>SQLite result code of a row that breaks a constraint (<c>SQLITE_CONSTRAINT</c>).</summary>
    private const int SqliteConstraintResultCode = 19;

    /// <summary>
    /// Decides whether <paramref name="exception"/> concerns only the session being projected, so the pass can go on
    /// with the others. A store that is busy, full, corrupt or cannot be opened would fail them all, so it ends the pass.
    /// </summary>
    /// <param name="exception">Exception raised while one session was projected.</param>
    /// <returns><see langword="true"/> when the other sessions can still be projected.</returns>
    internal static bool IsSessionFailure(Exception exception) =>
        exception is SqliteExecutionException { ExitCode: SqliteTooBigResultCode or SqliteConstraintResultCode }
        || !(KyberBridgeEngine.IsTransientStoreFault(exception) || exception is OperationCanceledException);

    /// <summary>Stores why a session could not be projected, in place of what was stored for it before.</summary>
    /// <param name="sessionKey">Key of the session.</param>
    /// <param name="harnessId">Harness of the session, when it is known.</param>
    /// <param name="exception">What went wrong.</param>
    internal void Record(string sessionKey, string? harnessId, Exception exception)
    {
        string reason = CanonRefreshEngine.SafeProblemMessage(exception.Message, exception.GetType().Name);
        writer.WriteProblem(new CollectedProblem(
            ProblemKey: ProblemKey(sessionKey),
            Severity: "error",
            Code: Code,
            Message: $"This session could not be updated, so it shows its last version or is missing. Every update tries it again. Reason: {reason}",
            SessionKey: sessionKey,
            HarnessId: harnessId,
            TimestampUtc: CanonRefreshEngine.FormatUtc(time.GetUtcNow()),
            Stack: CanonRefreshEngine.SafeOptionalText(exception.StackTrace)));
    }

    /// <summary>
    /// Deletes the problems of sessions that no longer have one, and of sessions that are gone. A session this pass did not
    /// cover keeps its problem, because a pass in another process can have stored it meanwhile.
    /// </summary>
    /// <param name="settledKeys">Keys of the sessions the pass covered and did not leave for a later one.</param>
    internal void DeleteSettled(IEnumerable<string> settledKeys) => writer.DeleteSettledSessionProblems(Code, [.. settledKeys]);

    private static string ProblemKey(string sessionKey) => $"{Code}:{sessionKey}";
}
