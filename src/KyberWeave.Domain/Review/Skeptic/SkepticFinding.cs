using KyberWeave.Core.Configuration;

namespace KyberWeave.Domain.Review.Skeptic;

/// <summary>What a finding of a skeptic review is about. It decides what counts as proof.</summary>
public enum SkepticKind
{
    /// <summary>The code gives a wrong result.</summary>
    Bug,

    /// <summary>Someone gains what they should not have.</summary>
    Security,

    /// <summary>The change does not do what was asked.</summary>
    Promise,

    /// <summary>Code stands where a written rule does not want it.</summary>
    Structure,

    /// <summary>Two places do the same job.</summary>
    Repeated,

    /// <summary>The code is harder to read or change than it has to be.</summary>
    Clarity,

    /// <summary>No test would notice a mistake.</summary>
    Tests,

    /// <summary>A document says something that is not so.</summary>
    Documents,

    /// <summary>An analysis tool reports one of the rules that the project picked. No worker writes this kind.</summary>
    Tool
}

/// <summary>One thing the review found.</summary>
/// <param name="Severity">How bad it is.</param>
/// <param name="Kind">What it is about.</param>
/// <param name="Place">The repository-relative file, with a line when there is one.</param>
/// <param name="What">What goes wrong, and when.</param>
public sealed record SkepticFinding(ReviewFixLevel Severity, SkepticKind Kind, string Place, string What)
{
    /// <summary>What proves it, or null when it is an opinion.</summary>
    public string? Proof { get; init; }

    /// <summary>The smallest fix, or null.</summary>
    public string? Fix { get; init; }

    /// <summary>The single places or cases, when the finding joins several.</summary>
    public IReadOnlyList<string> Details { get; init; } = [];
}

/// <summary>How a review ended.</summary>
public enum SkepticStatus
{
    /// <summary>Every part was done.</summary>
    Complete,

    /// <summary>A part failed; the report says which.</summary>
    Incomplete,

    /// <summary>Nothing was reviewed.</summary>
    Blocked
}

/// <summary>A finished review.</summary>
/// <param name="Status">How it ended.</param>
/// <param name="Missing">What was not done, when it is not complete.</param>
/// <param name="Findings">What was found and proven.</param>
public sealed record SkepticReport(SkepticStatus Status, IReadOnlyList<string> Missing, IReadOnlyList<SkepticFinding> Findings)
{
    /// <summary>What was found but not proven.</summary>
    public IReadOnlyList<SkepticFinding> Opinions { get; init; } = [];

    /// <summary>What was reported and then shown to be wrong, each with the proof.</summary>
    public IReadOnlyList<string> Dropped { get; init; } = [];

    /// <summary>Pairs of methods that look alike, for a reader to judge.</summary>
    public IReadOnlyList<SimilarMethods> Similar { get; init; } = [];

    /// <summary>Code that is often wrong, for a reader to judge when no worker did.</summary>
    public IReadOnlyList<string> Suspicious { get; init; } = [];

    /// <summary>The checks the workers did by hand and a tool could do.</summary>
    public IReadOnlyList<string> Wishes { get; init; } = [];

    /// <summary>What a reader must know about the review itself.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}
