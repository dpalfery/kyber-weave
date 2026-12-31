using KyberDash.Contracts.Repositories;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>How much of a session's captured text was deleted (<c>record_text_deletion</c>).</summary>
/// <param name="Records">Records the session has.</param>
/// <param name="Deleted">Records whose text was deleted.</param>
/// <param name="RecordsAtDeletion">Records the session had at that time.</param>
internal readonly record struct TextDeletion(int Records, int Deleted, int RecordsAtDeletion)
{
    /// <summary>Detectors that read only figures that stay, so their result is as good without the text.</summary>
    private static readonly HashSet<string> TextFreeDetectors = new(StringComparer.Ordinal) { "compaction-hazard", "unbounded-delegation" };

    /// <summary>
    /// Detectors that report something as never used. The deleted text may have shown its use, so without the text
    /// they add nothing.
    /// </summary>
    private static readonly HashSet<string> NeverUsedDetectors = new(StringComparer.Ordinal) { "dormant-tool-schema", "inactive-skill-reference" };

    /// <summary>Whether any record had its text deleted.</summary>
    public bool IsAny => Deleted > 0;

    /// <summary>
    /// Whether every record had its text deleted and the session gained and lost none since. What was worked out from
    /// the text then still holds and cannot be worked out again.
    /// </summary>
    public bool IsWholeAndUnchanged => IsAny && Deleted == Records && Records == RecordsAtDeletion;

    /// <summary>Adds up the counts of a session's harnesses.</summary>
    /// <param name="attributions">Attributions of one session.</param>
    /// <returns>The session's counts.</returns>
    public static TextDeletion Of(IEnumerable<StoredSessionAttribution> attributions) =>
        attributions.Aggregate(default(TextDeletion), static (sum, attribution) => new TextDeletion(
            sum.Records + attribution.RecordCount,
            sum.Deleted + attribution.TextDeletedCount,
            Math.Max(sum.RecordsAtDeletion, attribution.RecordCountAtTextDeletion)));

    /// <summary>
    /// Joins the findings a session had with those detected now that some of its text is gone. A stored finding stays
    /// unless its evidence left the session, it names none, or a record now contradicts it.
    /// </summary>
    /// <param name="stored">Findings the session had.</param>
    /// <param name="detected">Findings detected from what is left.</param>
    /// <param name="records">Records of the session.</param>
    /// <param name="sessionId">Session the findings belong to.</param>
    /// <returns>The findings the session has now.</returns>
    public static IReadOnlyList<StoredFinding> JoinFindings(
        IReadOnlyList<StoredFinding> stored,
        IEnumerable<StoredFinding> detected,
        IReadOnlyList<CanonicalRecord> records,
        string sessionId)
    {
        HashSet<string> spanIds = new(records.Select(static record => record.SpanId), StringComparer.Ordinal);
        IReadOnlySet<string> contradicted = CanonFindings.FindingIdsContradictedByUse(
            stored.Select(static finding => finding.FindingId),
            records,
            sessionId);
        List<StoredFinding> joined =
        [
            .. stored.Where(finding => !TextFreeDetectors.Contains(finding.DetectorId)
                && !contradicted.Contains(finding.FindingId)
                && finding.EvidenceLinks.Count > 0
                && finding.EvidenceLinks.All(link => spanIds.Contains(link.SpanId))),
        ];
        HashSet<string> kept = new(joined.Select(static finding => finding.FindingId), StringComparer.Ordinal);
        joined.AddRange(detected.Where(finding => !NeverUsedDetectors.Contains(finding.DetectorId) && kept.Add(finding.FindingId)));
        return joined;
    }
}
