using KyberDash.Domain;

namespace KyberDash.Contracts.Repositories;

/// <summary>Reads the tools and skills a session used.</summary>
public interface ISessionToolReader
{
    /// <summary>
    /// Reads one session's tool and server section figures with the tools section's
    /// page-independent aggregates, over tool-call and tool-definition metadata and the stored
    /// schema projection only (<c>DD-13</c>).
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="pricing">Optional pricing lookup overriding default bundled rate tables.</param>
    /// <returns>
    /// The tool figures — ranked rows first, never-invoked rows included — or an empty set when
    /// the session has no linked records.
    /// </returns>
    /// <remarks>
    /// The tools section answers its rows and its aggregate from this read alone, so paging never
    /// re-reads: the aggregate fields (largest resident cost, resident cost total, invocation
    /// count, unused count, unused range, per-server rollup, and the definitions span) price every
    /// row before the engine pages. No content column is read and no turn, context, or projection
    /// row beyond the stored schema is touched; the session harness and first turn model are the
    /// two identity columns the unused-range pricing resolves.
    /// </remarks>
    SessionToolFigureSet SessionToolFigures(string sessionKey, IModelPricingLookup? pricing = null);

    /// <summary>
    /// Reads one session's stored skill invocations (<c>record_skill_invocation</c>) in record
    /// order — names only, never conversation text (<c>DD-13</c>).
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <returns>The skill invocation rows in record order; empty when the session invoked none.</returns>
    /// <remarks>
    /// The skills section pages the distinct rows this read returns, so a page of 25 skills never
    /// costs more than the session's stored skill rows. The statement scopes to the session's
    /// spans and touches the skill table alone.
    /// </remarks>
    IReadOnlyList<StoredSkillInvocation> SessionSkillFigures(string sessionKey);

    /// <summary>
    /// Reads the skills the harness listed to the agent across one session (<c>record_skill_listing</c>),
    /// in record and listing order, each with the projected turn that carried it — names only, never
    /// listing text.
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <returns>The listing rows; empty when the harness recorded no listing for the session.</returns>
    IReadOnlyList<StoredSkillListing> SessionSkillListings(string sessionKey);

    /// <summary>
    /// Reads one turn's skills — the names listed and invoked on the record that occupies
    /// <paramref name="turnIndex"/> in the session's projection — together with the session-level
    /// facts that decide whether either side is measurable (decision D4 of the #692 work).
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="turnIndex">Zero-based turn index, resolved as <see cref="ISessionFigureReader.TurnFigures"/> resolves it — a row in <c>session_turn</c>, not every record in the session.</param>
    /// <returns>
    /// The turn's figure, or <see langword="null"/> when <paramref name="turnIndex"/> is outside the
    /// session's open interval. A turn whose record lists and invokes nothing answers empty name
    /// lists, which read as measured and empty.
    /// </returns>
    /// <remarks>
    /// The turn-scoped read the turn-content route needs: the listed and invoked names of one turn,
    /// and the off-turn rows that decide the two sides' measurability. Reading the session's skill
    /// rows to answer it is the same cost as the skills section's read, never the whole store.
    /// </remarks>
    TurnSkillFigure? SessionTurnSkillFigure(string sessionKey, int turnIndex);

    /// <summary>
    /// Reads one page of the session's KW skill loads (D17), in requested timestamp/call order, with the total.
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="page">One-based page number.</param>
    /// <param name="limit">Rows on the page.</param>
    /// <param name="order">Sort order (<c>desc</c> newest first or <c>asc</c> oldest first).</param>
    /// <returns>
    /// The page's load rows — every tool call of the session whose MCP server, normalized (lower
    /// case, <c>_</c> to <c>-</c>), is <c>kw-docs</c> and whose MCP tool is <c>load_skill</c>, or
    /// whose tool name is one of the unsplit D17 spellings — with the owning record's start time,
    /// and the load count before paging. An empty page with a zero total when the session has none.
    /// </returns>
    /// <remarks>
    /// The statement scopes to the session's spans, carries the D17 load rule in SQL, and pages
    /// with <c>LIMIT</c>/<c>OFFSET</c>, so one page never reads the reply head of a load outside
    /// it. The recognizer in the application layer stays the final authority on the load and its
    /// skill; this read stays a plain row shape.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="order"/> is not <c>desc</c> or <c>asc</c>.</exception>
    SessionKwSkillLoadPageResult SessionKwSkillLoads(string sessionKey, int page, int limit, string order = "desc");
}
