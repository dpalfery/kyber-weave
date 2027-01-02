using KyberWeave.Application.Review.Evidence;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Runs every check that reads the changed code itself. Each file is read once for all of them.</summary>
/// <param name="reader">Reads the changed code.</param>
/// <param name="tests">Finds what the tests would not notice.</param>
/// <param name="sizes">Finds long parameter lists and large methods.</param>
/// <param name="numbers">Finds numbers that a constant already holds.</param>
/// <param name="similar">Finds methods that look alike.</param>
/// <param name="repeated">Finds lines that stand elsewhere too.</param>
/// <param name="questions">Chooses what to ask about each changed method.</param>
public sealed class CodeFacts(
    ChangedSourceReader reader,
    TestFacts tests,
    SizeFacts sizes,
    TypedNumbers numbers,
    ISimilarCodeFinder similar,
    RepeatedLineFinder repeated,
    MethodQuestionFinder questions)
{
    /// <summary>Adds what these checks find to what is known about a change.</summary>
    /// <param name="known">What is known so far.</param>
    /// <param name="files">The repository's files.</param>
    /// <param name="hasWorkers">Whether someone answers questions. Without, only the ones about code that looks wrong are kept.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<SkepticFacts> AddAsync(SkepticFacts known, IReadOnlyList<string> files, bool hasWorkers, CancellationToken cancellationToken)
    {
        List<SkepticFinding> findings = [.. known.Findings];
        List<string> notes = [.. known.Notes];
        IReadOnlyList<ChangedSource> sources = await reader.ReadAsync(known.Root, known.Change, notes, cancellationToken).ConfigureAwait(false);
        if (known.Settings.MinimumSeverity >= ReviewFixLevel.Minor)
        {
            findings.AddRange(tests.Find(known, sources, notes));
            findings.AddRange(await sizes.FindAsync(known.Root, known.Change, sources, notes, cancellationToken).ConfigureAwait(false));
            findings.AddRange(numbers.Find(known.Root, files, sources));
        }

        IReadOnlyList<SimilarMethods> alike = known.Settings.MinimumSeverity == ReviewFixLevel.Critical ? [] : similar.Find(known.Root, files, known.Change, cancellationToken);
        return known with
        {
            Findings = findings,
            Similar = known.Settings.MinimumSeverity == ReviewFixLevel.Critical ? [] : [.. alike, .. repeated.Find(known.Root, files, sources, alike, cancellationToken)],
            Questions = hasWorkers ? questions.Find(known.Root, files, sources, notes) : MethodQuestionFinder.FindSuspicious(sources),
            Notes = notes
        };
    }
}
