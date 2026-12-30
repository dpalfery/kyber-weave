namespace KyberDash.Contracts.Repositories;

/// <summary>Reads one page of a session section, and the prompt previews its requests show.</summary>
public interface ISessionSectionReader
{
    /// <summary>
    /// Pages one session's request rows in the requested order — the <c>session_request</c> rows
    /// when the session has them, else its root records — over request metadata and turn ownership
    /// only (<c>DD-13</c>).
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="page">One-based page number.</param>
    /// <param name="limit">Rows on the page.</param>
    /// <param name="order">Sort order (<c>desc</c> newest first or <c>asc</c> oldest first).</param>
    /// <returns>The page's request rows and the session's request-row total.</returns>
    /// <remarks>
    /// The requests section answers its rows from this read plus
    /// <see cref="RequestPromptPreviews"/> for the page's spans, so the section never reads the
    /// tool figures' cost or schema rows, and never materializes content on its own.
    /// A session without a session row answers an empty page, as the figures the summary
    /// payload builds from do.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="page"/> or <paramref name="limit"/> is less than 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="order"/> is not <c>desc</c> or <c>asc</c>.</exception>
    SessionRequestFigurePageResult SessionRequestFigures(string sessionKey, int page, int limit, string order = "desc");

    /// <summary>
    /// Pages one session's measurable reconciliation rows — the turns whose reported and tokenized
    /// input and output totals are both present — over the turns' reported and tokenized totals
    /// only (<c>DD-13</c>), in requested turn order.
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="page">One-based page number.</param>
    /// <param name="limit">Rows on the page.</param>
    /// <param name="order">Sort order (<c>desc</c> newest first or <c>asc</c> oldest first).</param>
    /// <returns>The page's reconciliation rows and the session's measurable-row total.</returns>
    /// <remarks>
    /// The reconciliation section answers its rows from this read alone, so it never reads the
    /// tool figures' cost or schema rows. Unmeasurable rows — either match absent —
    /// are not part of the set, as today's section payload omits them.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="page"/> or <paramref name="limit"/> is less than 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="order"/> is not <c>desc</c> or <c>asc</c>.</exception>
    SessionReconciliationFigurePageResult SessionReconciliationFigures(string sessionKey, int page, int limit, string order = "desc");

    /// <summary>
    /// Pages one session's stored ingest problems (<c>DD-13</c>), attached by session or by one of
    /// the session's spans, ordering non-null timestamps first then null timestamps.
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="page">One-based page number.</param>
    /// <param name="limit">Rows on the page.</param>
    /// <param name="order">Sort order (<c>desc</c> newest first or <c>asc</c> oldest first).</param>
    /// <returns>The page's problems and the session's stored-problem total.</returns>
    /// <remarks>
    /// The problems section answers its rows from this read alone. A problem attached both by
    /// session and by span appears once, as today's figures deduplicate it.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="page"/> or <paramref name="limit"/> is less than 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="order"/> is not <c>desc</c> or <c>asc</c>.</exception>
    SessionProblemPageResult SessionProblems(string sessionKey, int page, int limit, string order = "desc");

    /// <summary>
    /// Reads the prompt previews of exactly the named request spans, and no other span's parts.
    /// </summary>
    /// <param name="sessionKey">Canonical session key the spans belong to.</param>
    /// <param name="requestSpanIds">The page's request span ids, from <see cref="SessionRequestFigures"/>.</param>
    /// <returns>
    /// One entry per requested span id, in the order requested: the preview, or <see langword="null"/>
    /// when the span carries none.
    /// </returns>
    /// <remarks>
    /// The requests section's one sanctioned content read: a preview is the span's, or one of its
    /// owned turns', first non-empty prompt-bucket part, truncated the way the detail figures'
    /// preview rule truncates. Only the given spans' parts are read, so a page of 25 requests
    /// never materializes the session's whole conversation.
    /// </remarks>
    IReadOnlyList<StoredRequestPromptPreview> RequestPromptPreviews(string sessionKey, IReadOnlyCollection<string> requestSpanIds);
}
