using KyberDash.Domain;

namespace KyberDash.Contracts.Repositories;

/// <summary>Reads the figures the session list, summary, report and turn views show.</summary>
public interface ISessionFigureReader
{
    /// <summary>
    /// Lists the sessions-list read model, optionally filtered by <paramref name="harnessId"/>,
    /// reading no content column (<c>DD-13</c>).
    /// </summary>
    /// <param name="harnessId">Optional harness identifier filter over the session rows.</param>
    /// <param name="pricing">Optional pricing lookup overriding default bundled rate tables.</param>
    /// <remarks>
    /// One batched pass over the session rows and each session's linked record scalars, stored
    /// turns, and ingest problems — the figures the retired session-aggregate read answered
    /// per session, minus every content-bearing column. A session row with no linked records
    /// answers zeroed figures with absent token totals.
    /// </remarks>
    IReadOnlyList<SessionListFigure> SessionListFigures(string? harnessId = null, IModelPricingLookup? pricing = null);

    /// <summary>
    /// Reads the sessions-list figures for exactly <paramref name="sessionKeys"/>: the figures
    /// <see cref="SessionListFigures(string?, IModelPricingLookup?)"/> answers for those sessions,
    /// reading no content column (<c>DD-13</c>).
    /// </summary>
    /// <param name="sessionKeys">
    /// Canonical session keys to price. Order and duplicates are ignored; a key with no session row
    /// answers no figure.
    /// </param>
    /// <param name="pricing">Optional pricing lookup overriding default bundled rate tables.</param>
    /// <returns>One figure per named session that has a session row, in session-row order.</returns>
    /// <remarks>
    /// A paged list prices only the keys on its page. Every statement this read issues filters by
    /// those keys — it never lists the store's sessions or projections — so its cost follows the
    /// page, not the store.
    /// </remarks>
    IReadOnlyList<SessionListFigure> SessionListFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null);

    /// <summary>
    /// Reads the bounded summary figures for one session over content-free record scalars only
    /// (<c>DD-13</c>).
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="pricing">Optional pricing lookup overriding default bundled rate tables.</param>
    /// <returns>The summary figures, or <see langword="null"/> when the session row is absent.</returns>
    SessionSummaryFigure? SessionSummaryFigures(string sessionKey, IModelPricingLookup? pricing = null);

    /// <summary>
    /// Reads the report figures for exactly <paramref name="sessionKeys"/>: the fields the report
    /// prices each scoped session with, from the same content-free summary computation as
    /// <see cref="SessionSummaryFigures(string, IModelPricingLookup?)"/> (<c>DD-13</c>, decision D13).
    /// </summary>
    /// <param name="sessionKeys">
    /// Canonical session keys to price. Duplicates are ignored; a key with no session row answers
    /// no figure.
    /// </param>
    /// <param name="pricing">Optional pricing lookup overriding default bundled rate tables.</param>
    /// <returns>One figure per named session that has a session row, in session-row order.</returns>
    /// <remarks>
    /// One batched pass over only the named keys — the session rows, their content-free record
    /// scalars, and their stored turns — so the report's statement count never scales with its
    /// window. Every statement this read issues filters by those keys; it never lists the
    /// store's sessions or projections. No content column is read.
    /// </remarks>
    IReadOnlyList<SessionReportFigure> SessionReportFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null);

    /// <summary>
    /// Reads one turn's figures, scoped to <paramref name="turnIndex"/>, over content-free
    /// record scalars only (<c>DD-13</c>).
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="turnIndex">Zero-based turn index.</param>
    /// <param name="pricing">Optional pricing lookup overriding default bundled rate tables.</param>
    /// <returns>The turn's figures, or <see langword="null"/> when the index is outside the session.</returns>
    ReadTimeTurnSummary? TurnFigures(string sessionKey, int turnIndex, IModelPricingLookup? pricing = null);

    /// <summary>
    /// Reads every turn's figures with the session's first and last context edges, over
    /// content-free record scalars and the stored context projection only (<c>DD-13</c>).
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="pricing">Optional pricing lookup overriding default bundled rate tables.</param>
    /// <returns>The turn figure set, or <see langword="null"/> when the session row is absent and no record is linked.</returns>
    /// <remarks>
    /// The charts section answers its whole payload from this read plus the stored context
    /// projection, and the run page prices a run's turns from it — so neither pays the tools and
    /// requests sections' rows, and neither materializes content.
    /// </remarks>
    SessionTurnFigureSet? SessionTurnFigures(string sessionKey, IModelPricingLookup? pricing = null);
}
