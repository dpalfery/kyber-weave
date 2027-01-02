using System.Globalization;
using KyberWeave.Application.Review.Evidence;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Runs the checks that have one right answer, the cheapest first.</summary>
/// <param name="changes">Reads the change.</param>
/// <param name="lister">Lists the repository's files.</param>
/// <param name="fingerprints">Names the exact code.</param>
/// <param name="settings">Loads the settings.</param>
/// <param name="proofs">Knows whether the tests passed.</param>
/// <param name="structure">Checks the project's own rules.</param>
/// <param name="tests">Finds what the tests would not notice.</param>
/// <param name="similar">Finds methods that look alike.</param>
/// <param name="questions">Chooses what to ask about each changed method.</param>
public sealed class SkepticFactCollector(
    IReviewChangeReader changes,
    IRepositoryFileLister lister,
    ICodeFingerprinter fingerprints,
    SkepticSettingsSource settings,
    ITestProofService proofs,
    StructureFacts structure,
    TestFacts tests,
    ISimilarCodeFinder similar,
    MethodQuestionFinder questions) : ISkepticFactCollector
{
    /// <inheritdoc />
    public async Task<SkepticFactsResult> CollectAsync(
        string root, SkepticRequest request, bool needsTestProof, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(request);

        string baseRef = request.BaseRef ?? ConfigRegConfig.DefaultBaseBranch;
        if (GitChangeParsing.ValidateBase(baseRef) is { } refused)
            return new SkepticFactsResult(null, refused);

        ReviewedChange change;
        try
        {
            change = await changes.ReadAsync(root, baseRef, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            return new SkepticFactsResult(null, $"The change since '{baseRef}' could not be read ({ex.Message}).");
        }

        if (change.Files.Count == 0)
            return new SkepticFactsResult(null, $"Nothing changed since '{baseRef}'.");

        string? from = request.PullRequest ? change.BaseCommit : null;
        (ReviewSkeptic? mine, string? problem) = await settings.LoadAsync(root, request.Config, from, cancellationToken).ConfigureAwait(false);
        if (mine is null)
            return new SkepticFactsResult(null, problem);

        CodeFingerprint code = await fingerprints.ReadAsync(root, cancellationToken).ConfigureAwait(false);
        TestProofState state = proofs.Read(root, code);
        if (needsTestProof && mine.RequireTestProof && state.Problem is { } missing)
            return new SkepticFactsResult(null, $"{ReviewSkepticOutcome.NoTestProof}: {missing} {HowToProve(mine)}");

        IReadOnlyList<string> files = await lister.ListAsync(root, cancellationToken).ConfigureAwait(false);
        (ReviewRuleSet rules, List<SkepticFinding> findings, List<string> notes) =
            await structure.FindAsync(root, files, change, from, request.Config, cancellationToken).ConfigureAwait(false);
        AddTestState(notes, state, mine);
        if (mine.MinimumSeverity is ReviewFixLevel.Minor or ReviewFixLevel.Nitpick)
            findings.AddRange(tests.Find(root, change, state, mine, notes));

        // Only a review with workers has someone to answer them.
        IReadOnlyList<MethodQuestions> asked = needsTestProof
            ? await questions.FindAsync(root, files, change, notes, cancellationToken).ConfigureAwait(false)
            : [];
        return new SkepticFactsResult(
            new SkepticFacts(root, change, code, mine, rules, state)
            {
                Findings = [.. findings.Where(finding => finding.Severity <= mine.MinimumSeverity)],
                Similar = mine.MinimumSeverity == ReviewFixLevel.Critical ? [] : similar.Find(root, files, change, cancellationToken),
                Questions = asked,
                Notes = notes
            },
            null);
    }

    private static void AddTestState(List<string> notes, TestProofState state, ReviewSkeptic mine)
    {
        if (!state.HasTests)
            notes.Add("This project has no tests.");
        else if (state.Proof is { } proof)
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"None of {proof.Tests} tests failed on exactly this code, with `{proof.Command}`."));
        else
            notes.Add($"Nothing proves that the tests pass on this code. {state.Problem} {HowToProve(mine)}");
    }

    private static string HowToProve(ReviewSkeptic mine) => mine.TestCommand.Count > 0
        ? "Run `kyber-weave review test-proof`."
        : "Run `kyber-weave review test-proof . -- <the test command>`.";
}
