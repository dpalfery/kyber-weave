using KyberDash.Data.Collector;

namespace KyberDash.Contracts.Repositories;

/// <summary>
/// A stored Claude Code model call a request-body log may belong to.
/// </summary>
/// <param name="RecordId">The call's record identifier (<c>record.span_id</c>).</param>
/// <param name="SessionKey">The call's session key, or <see langword="null"/> when it names none.</param>
/// <param name="TraceId">The call's trace identifier, or <see langword="null"/> when it names none.</param>
/// <param name="StartedAt">The call's stored timestamp: its start for a span, the moment it ended for a log-derived call.</param>
/// <param name="EndedAt">The call's stored end, or <see langword="null"/> when the call carries none.</param>
/// <param name="ReportedDurationMs">The harness-reported duration, or <see langword="null"/> when none was reported.</param>
public record StoredModelCallCandidate(
    string RecordId,
    string? SessionKey,
    string? TraceId,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    long? ReportedDurationMs);

/// <summary>
/// The store operations that attach a Claude Code request body's content to the model call it was sent
/// for: finding the calls a body may belong to, and replacing or removing the content the body supplied
/// without rewriting the call itself.
/// </summary>
public interface IRequestContentStore
{
    /// <summary>The content buckets a request body supplies, and so the only ones a replacement touches.</summary>
    static readonly IReadOnlyList<ContentBucket> RequestBodyBuckets =
    [
        ContentBucket.SystemPrompt,
        ContentBucket.ConversationHistory,
        ContentBucket.ToolResultContent,
    ];

    /// <summary>
    /// Lists the stored Claude Code model calls that reported tokens, came from an OTLP source and started
    /// within a range, scoped to one trace or, when <paramref name="traceId"/> is <see langword="null"/>,
    /// to one session. Transcript-sourced records are never listed.
    /// </summary>
    /// <param name="traceId">Trace to scope to, or <see langword="null"/> to scope by session.</param>
    /// <param name="sessionKey">Session to scope to when no trace is given.</param>
    /// <param name="startedFrom">Earliest stored timestamp to list, inclusive.</param>
    /// <param name="startedTo">Latest stored timestamp to list, inclusive.</param>
    /// <returns>The matching calls, in no guaranteed order; empty when neither scope is given.</returns>
    IReadOnlyList<StoredModelCallCandidate> ModelCallCandidates(
        string? traceId,
        string? sessionKey,
        DateTimeOffset startedFrom,
        DateTimeOffset startedTo);

    /// <summary>
    /// Replaces the request-body content of the call <paramref name="recordId"/>: removes its parts in
    /// <see cref="RequestBodyBuckets"/> and every tool definition, then stores <paramref name="parts"/> and
    /// <paramref name="toolDefinitions"/> after the parts that remain. The call's tokens, cost and every
    /// other row stay, and the call's session is marked for projection again.
    /// </summary>
    /// <param name="recordId">The call's record identifier.</param>
    /// <param name="parts">New parts; their positions are offsets, placed after the call's remaining parts.</param>
    /// <param name="toolDefinitions">New tool definitions, stored at the positions given.</param>
    /// <returns><see langword="true"/> when the call exists and was updated; <see langword="false"/> when it is not stored.</returns>
    bool ReplaceRequestContent(
        string recordId,
        IReadOnlyList<CollectedContentPart> parts,
        IReadOnlyList<CollectedToolDefinition> toolDefinitions);
}
