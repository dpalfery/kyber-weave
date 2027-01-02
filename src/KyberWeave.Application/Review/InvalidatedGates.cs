using KyberWeave.Core.Review;

namespace KyberWeave.Application.Review;

/// <summary>The results in a gate report that a refusal makes worthless: those of some gates, or every one.</summary>
/// <remarks>Every one is a value of its own, so a list that happens to name no gate cannot be read as either.</remarks>
internal sealed class InvalidatedGates
{
    private InvalidatedGates(IReadOnlyList<string>? ids) => Ids = ids;

    /// <summary>Every result in the report.</summary>
    public static InvalidatedGates All { get; } = new(null);

    /// <summary>The ids of the gates, or null for every gate.</summary>
    public IReadOnlyList<string>? Ids { get; }

    /// <summary>The results of the named gates.</summary>
    /// <param name="ids">The ids, at least one.</param>
    /// <exception cref="ArgumentException"><paramref name="ids"/> names no gate.</exception>
    public static InvalidatedGates Of(IReadOnlyList<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
            throw new ArgumentException("Name at least one gate, or use All.", nameof(ids));
        return new InvalidatedGates([.. ids.Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>Whether a gate's result is one of them.</summary>
    /// <param name="gateId">The gate.</param>
    public bool Covers(string gateId) => Ids is null || Ids.Contains(gateId, StringComparer.Ordinal);

    /// <summary>These results and the other ones.</summary>
    /// <param name="other">The other results.</param>
    public InvalidatedGates With(InvalidatedGates other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Ids is null || other.Ids is null ? All : Of([.. Ids, .. other.Ids]);
    }

    /// <summary>The report without these results.</summary>
    /// <param name="report">The report.</param>
    public GateReport RemoveFrom(GateReport report) =>
        Ids is null ? new GateReport(GateReport.CurrentSchema, []) : ReviewGateReporting.WithoutGateIds(report, Ids);
}
