using System.Globalization;
using System.Text.RegularExpressions;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Reads what the workers wrote about the change, and turns it into numbered reports.</summary>
/// <param name="folder">Holds the answers.</param>
/// <param name="proofs">Checks the places they name.</param>
/// <param name="files">Searches the tests.</param>
public sealed partial class SkepticReading(SkepticWorkFolder folder, ProofCheck proofs, IFileSystem files)
{
    /// <summary>The name of an assignment the second time it is asked.</summary>
    /// <param name="name">The name.</param>
    internal static string Again(string name) => $"{name}-again";

    /// <summary>Everything one worker wrote, in both of its answers.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="job">The assignment.</param>
    internal WorkerAnswer Answer(string work, SkepticJob job) =>
        WorkerAnswer.Read(job.IsRepeated ? $"{folder.Answer(work, job.Name)}\n{folder.Answer(work, Again(job.Name))}" : folder.Answer(work, job.Name));

    /// <summary>What an assignment asked and its answer does not say.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="job">The assignment.</param>
    /// <param name="answer">The answer.</param>
    internal IReadOnlyList<string> Unanswered(string root, IReadOnlyList<string> listed, SkepticJob job, WorkerAnswer answer)
    {
        if (!answer.IsUsable)
            return job.Items.Count == 0 ? ["the whole assignment"] : job.Items;

        return [.. job.Items.Where(item => IsNumber().IsMatch(item) ? !IsAnswered(item) : !answer.Text.Contains(item, StringComparison.Ordinal))];

        bool IsAnswered(string number) => Find(answer, number) is { } line && line.Part(0).ToUpperInvariant() switch
        {
            // Something that is kept is kept somewhere, and something broken is broken somehow.
            "KEPT" => proofs.IsPlace(root, listed, line.Part(1)),
            "BROKEN" => line.Part(2).Length > 0,
            "HANDLED" or "CANNOT HAPPEN" => proofs.IsPlace(root, listed, line.Part(1)) && line.Part(2).Length > 0,
            "NO PROMISE" or "DIFFERENT" or "REPEATED" => line.Part(1).Length > 0,
            _ => WorkerAnswer.SeverityOf(line.Part(0)) is not null && line.Part(2).Length > 0
        };
    }

    /// <summary>Turns the answers into the reports that someone else then tries to disprove.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="state">The review.</param>
    /// <param name="listed">The repository's files.</param>
    internal SkepticReviewState Collect(string work, SkepticReviewState state, IReadOnlyList<string> listed)
    {
        List<SkepticFinding> reports = [];
        List<SkepticFinding> proven = [.. state.Findings];
        List<string> missing = [.. state.Missing];
        List<string> notes = [.. state.Notes];
        List<string> wishes = [.. state.Wishes];
        HashSet<string> judged = new(StringComparer.Ordinal);
        foreach (SkepticJob job in state.Jobs.Where(job => job.Part is SkepticPart.Promises or SkepticPart.Code or SkepticPart.Tests or SkepticPart.Documents))
        {
            WorkerAnswer answer = Answer(work, job);
            reports.AddRange(answer.Findings);
            notes.AddRange(answer.Unread.Select(line => $"The worker `{job.Name}` wrote a line in no agreed form: {line}"));
            if (answer.Wish is { } wish)
                wishes.Add(wish);

            IReadOnlyList<string> left = Unanswered(state.Root, listed, job, answer);
            if (left.Count > 0)
                missing.Add($"{ReviewSkepticOutcome.Unfinished}: `{job.Name}` left out {string.Join(", ", left)}");
            if (job.Part == SkepticPart.Promises)
                AddPromises(state, listed, answer, reports, proven, missing);
            if (job.Part == SkepticPart.Code)
            {
                AddPairs(state, answer, reports, judged);
                reports.AddRange(answer.Numbered.Where(line => line.Numbers[0][0] == 'M').Select(ReadProblem).OfType<SkepticFinding>());
            }
        }

        ILookup<bool, SkepticFinding> sized = reports.ToLookup(one => one.Severity <= state.Settings.MinimumSeverity);
        if (sized[false].Any())
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"{sized[false].Count()} reports are smaller than what this review reports."));
        return state with
        {
            Reports = [.. sized[true].DistinctBy(one => (one.Place, one.Kind, one.What)).OrderBy(one => one.Severity)],
            Findings = proven,
            Missing = missing,
            Notes = notes,
            Wishes = wishes,
            Similar = [.. state.Similar.Where((_, at) => !judged.Contains(PairId(at)))]
        };
    }

    /// <summary>The number of a pair of methods.</summary>
    /// <param name="at">Its place in the list.</param>
    internal static string PairId(int at) => string.Create(CultureInfo.InvariantCulture, $"S{at + 1}");

    private void AddPromises(
        SkepticReviewState state, IReadOnlyList<string> listed, WorkerAnswer answer, List<SkepticFinding> reports, List<SkepticFinding> proven, List<string> missing)
    {
        List<(SkepticPromise Promise, string Place, string Test)> kept = [];
        foreach (SkepticPromise promise in state.Promises)
        {
            // "See P1" says the same as P1 about another promise. A broken one is then reported once.
            if (Find(answer, promise.Id) is not { } line)
                continue;

            // A broken promise without a word about how is asked again, and then listed as left out.
            if (Is(line, "broken") && line.Part(2) is { Length: > 0 } what && Own(answer, promise.Id) is { SeeAlso: null })
            {
                string proof = string.Join(" | ", line.Parts.Skip(3)).Trim();
                reports.Add(new SkepticFinding(ReviewFixLevel.Major, SkepticKind.Promise, line.Part(1), $"{promise.Id} is broken: {what.TrimEnd('.')}")
                {
                    Proof = proof.Length == 0 ? null : proof.TrimEnd('.'),
                    Details = [$"{promise.Id} asked: {promise.Text}"]
                });
            }
            else if (Is(line, "kept"))
            {
                kept.Add((promise, line.Part(1), line.Part(2)));
            }
        }

        if (state.Settings.MinimumSeverity < ReviewFixLevel.Minor || !listed.Any(TestFiles.Holds))
            return;

        (HashSet<string> tests, string[] unread) = FindTests(state.Root, listed, [.. kept.Select(one => one.Test)]);
        (SkepticPromise Promise, string Place, string Test)[] untested = [.. kept.Where(one => !tests.Contains(one.Test) && !ChangeExcerpts.IsText(one.Place.Split(':')[0]))];
        string[] open = unread.Length == 0 ? [] : [.. untested.Select(one => one.Test).Where(NamesATest).Distinct(StringComparer.Ordinal)];
        if (open.Length > 0)
        {
            missing.Add($"{ReviewSkepticOutcome.Unfinished}: nobody knows whether these tests exist: {FileNames.Short(open)}, because {FileNames.Short(unread)} could not be read");
            untested = [.. untested.Where(one => !NamesATest(one.Test))];
        }

        if (untested.Length == 0)
            return;

        proven.Add(new SkepticFinding(
            ReviewFixLevel.Minor,
            SkepticKind.Tests,
            untested[0].Place,
            string.Create(CultureInfo.InvariantCulture, $"No test would fail if {(untested.Length == 1 ? "this promise" : $"one of these {untested.Length} promises")} broke"))
        {
            Proof = "the worker that read the code and the tests found none",
            Fix = "add a test that checks what was asked, not what the code does",
            Details =
            [
                .. untested.Select(one => $"`{one.Place}`: {one.Promise.Text}"
                    + (NamesATest(one.Test) ? $" (the worker named `{one.Test}`, and no such test exists)" : string.Empty))
            ]
        });
    }

    /// <summary>The problem that the answer to a question about a method names, or null.</summary>
    private static SkepticFinding? ReadProblem(NumberedLine line)
    {
        if (WorkerAnswer.SeverityOf(line.Part(0)) is not { } severity || line.Part(2).Length == 0)
            return null;

        string proof = string.Join(" | ", line.Parts.Skip(3)).Trim().TrimEnd('.');
        return new SkepticFinding(severity, SkepticKind.Bug, line.Part(1), line.Parts[2].TrimEnd('.')) { Proof = proof.Length == 0 ? null : proof };
    }

    private static void AddPairs(SkepticReviewState state, WorkerAnswer answer, List<SkepticFinding> reports, HashSet<string> judged)
    {
        for (int at = 0; at < state.Similar.Count; at++)
        {
            SimilarMethods pair = state.Similar[at];
            if (Find(answer, PairId(at)) is not { } line || line.Part(1).Length == 0)
                continue;

            judged.Add(PairId(at));
            if (Is(line, "repeated"))
            {
                reports.Add(new SkepticFinding(
                    ReviewFixLevel.Minor,
                    SkepticKind.Repeated,
                    $"{pair.Changed.Path}:{pair.Changed.First}",
                    $"`{pair.Name}` does the same job as `{pair.OtherName}`")
                {
                    Proof = $"{pair.Other.Path}:{pair.Other.First} already does it: {line.Parts[1].TrimEnd('.')}"
                });
            }
        }
    }

    /// <summary>The named tests that exist, and the test files that could not be read. A name can come with its class, or be a sentence.</summary>
    private (HashSet<string> Found, string[] Unread) FindTests(string root, IReadOnlyList<string> listed, IReadOnlyList<string> named)
    {
        string[] wanted = [.. named.Where(NamesATest).Distinct(StringComparer.Ordinal)];
        if (wanted.Length == 0)
            return ([], []);

        (string Path, string? Text)[] read = [.. listed.Where(TestFiles.Holds).AsParallel().AsOrdered().Select(path => (path, GuardedFiles.TextOf(files, Path.Combine(root, path))))];
        string[] texts = [.. read.Select(one => one.Text).OfType<string>()];
        HashSet<string> found =
        [
            .. wanted.Where(name =>
            {
                string method = LastName().Match(name).Value;
                return texts.Any(text => text.Contains(name, StringComparison.Ordinal) || (method.Length > 3 && text.Contains($"{method}(", StringComparison.Ordinal)));
            })
        ];
        return (found, [.. read.Where(one => one.Text is null).Select(one => one.Path)]);
    }

    /// <summary>Whether a worker named a test, and did not say that there is none.</summary>
    private static bool NamesATest(string test) => test.Length > 0 && !Is(test, "none");

    private static NumberedLine? Own(WorkerAnswer answer, string number) => answer.Numbered.LastOrDefault(line => line.Numbers.Contains(number, StringComparer.Ordinal));

    /// <summary>The line that answers a number, after following "see" once or more.</summary>
    private static NumberedLine? Find(WorkerAnswer answer, string number)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        NumberedLine? line = Own(answer, number);
        while (line?.SeeAlso is { } other)
            line = seen.Add(other) ? Own(answer, other) : null;
        return line;
    }

    private static bool Is(NumberedLine line, string word) => Is(line.Part(0), word);

    private static bool Is(string text, string word) => string.Equals(text, word, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^(?:[PS]\d+|M\d+[a-k])$", RegexOptions.CultureInvariant)]
    private static partial Regex IsNumber();

    [GeneratedRegex(@"[A-Za-z_]\w*(?=\W*$)", RegexOptions.CultureInvariant)]
    private static partial Regex LastName();
}
