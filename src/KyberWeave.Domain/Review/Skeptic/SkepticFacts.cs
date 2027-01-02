using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Domain.Review.Skeptic;

/// <summary>What a skeptic review is asked to look at.</summary>
/// <param name="Path">The repository.</param>
/// <param name="Config">The configuration file, or null for the repository's own.</param>
/// <param name="BaseRef">The branch the change goes to, or null for the default one.</param>
/// <param name="PullRequest">Whether the change comes from someone else, so that it may neither set its own rules nor run.</param>
public sealed record SkepticRequest(string Path, string? Config, string? BaseRef, bool PullRequest);

/// <summary>Everything about a change that needs no judgment.</summary>
/// <param name="Root">The repository root.</param>
/// <param name="Change">The change.</param>
/// <param name="Code">The exact code it was read from.</param>
/// <param name="Settings">The settings of the review.</param>
/// <param name="Rules">The project's structure rules, and the statements that are left to judgment.</param>
/// <param name="Tests">Whether the tests are known to pass.</param>
public sealed record SkepticFacts(
    string Root, ReviewedChange Change, CodeFingerprint Code, ReviewSkeptic Settings, ReviewRuleSet Rules, TestProofState Tests)
{
    /// <summary>What code alone could find and prove.</summary>
    public IReadOnlyList<SkepticFinding> Findings { get; init; } = [];

    /// <summary>Pairs of methods that look alike, for someone to judge.</summary>
    public IReadOnlyList<SimilarMethods> Similar { get; init; } = [];

    /// <summary>What someone must answer about single methods. The first one has the number <c>M1</c>.</summary>
    public IReadOnlyList<MethodQuestions> Questions { get; init; } = [];

    /// <summary>The checks that should have run and did not, each with the reason. With one of them a report is not complete.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    /// <summary>What a reader must know about these checks.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>The facts of a change, or why there are none.</summary>
/// <param name="Facts">The facts, or null.</param>
/// <param name="Problem">Why there are none, or null.</param>
public sealed record SkepticFactsResult(SkepticFacts? Facts, string? Problem);
