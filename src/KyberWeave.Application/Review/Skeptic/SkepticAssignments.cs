using System.Globalization;
using System.Text;
using KyberWeave.Contracts.Host;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>What a review knows before its workers start, apart from the facts that code found.</summary>
/// <param name="Work">The folder of the review.</param>
/// <param name="Intent">What was asked, or null when nothing is written down.</param>
/// <param name="Promises">The intent, cut into promises.</param>
/// <param name="Plans">The plans and decision records that belong to the change.</param>
/// <param name="Guidance">The project's review guidance, or null.</param>
/// <param name="Instructions">The <c>AGENTS.md</c> files in the changed folders, by path.</param>
internal sealed record SkepticBrief(
    string Work,
    string? Intent,
    IReadOnlyList<SkepticPromise> Promises,
    IReadOnlyList<string> Plans,
    string? Guidance,
    IReadOnlyDictionary<string, string> Instructions);

/// <summary>One assignment and its text.</summary>
/// <param name="Job">The assignment.</param>
/// <param name="Text">What it says.</param>
internal sealed record WrittenJob(SkepticJob Job, string Text);

/// <summary>Cuts a review into assignments, each small enough to be read with care.</summary>
/// <param name="excerpts">Shows the changed files.</param>
/// <param name="resources">Holds the instructions.</param>
public sealed class SkepticAssignments(ChangeExcerpts excerpts, IEmbeddedResources resources)
{
    // In the trials the larger an assignment was, the more its worker missed. The instructions around a list are about as long as this again.
    private const int LongestList = 50_000;
    private const int LongestExcerpt = 25_000;

    // A change with more questions gets more workers, never fewer questions. One worker answered 31 in the trials, and none had more.
    private const int MostQuestions = 40;

    /// <summary>The assignments, the most important first.</summary>
    /// <param name="facts">What code found.</param>
    /// <param name="brief">What the review knows.</param>
    internal IReadOnlyList<WrittenJob> Write(SkepticFacts facts, SkepticBrief brief)
    {
        HashSet<string> asked = facts.Questions.Select(one => one.Path).ToHashSet(StringComparer.Ordinal);
        Item[] items = [.. excerpts.Of(facts.Root, facts.Change, LongestExcerpt, asked.Contains).Select(one => new Item(
            one.Title, one.File.Path, PartOf(one.File.Path), one.Text, facts.Questions.Where(about => Shows(one.File.Path, one.Text, about)).Sum(about => about.Letters.Length)))];
        bool isWide = facts.Settings.MinimumSeverity >= ReviewFixLevel.Minor;
        List<WrittenJob> jobs = [];
        if (brief.Promises.Count > 0)
            jobs.Add(Promises(facts, brief));
        jobs.AddRange(Code(facts, brief, items));
        if (isWide)
        {
            jobs.AddRange(Tests(facts, brief, items));
            jobs.AddRange(Documents(facts, brief, items));
        }

        return jobs;
    }

    /// <summary>The assignment that tries to disprove the reports.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="brief">What the review knows.</param>
    /// <param name="reports">The reports, in the order of their numbers.</param>
    internal WrittenJob Settle(string root, SkepticBrief brief, IReadOnlyList<SkepticFinding> reports)
    {
        string list = string.Join('\n', reports.Select((one, at) =>
            $"{IdOf(at)} | {one.Severity} | {SkepticReportWriter.NameOf(one.Kind)} | {one.Place} | {one.What} | {one.Proof ?? "no proof was given"}"));
        string text = $"{Read("settle")}\n\n{Places(root, brief)}\n\n# The general rules of this project\n\n{ReviewGuidance.Select(brief.Guidance, [])}\n\n# The reports\n\n{list}";
        return new WrittenJob(new SkepticJob("settle", SkepticPart.Settle, [.. reports.Select((_, at) => IdOf(at))], text.Length), text);
    }

    /// <summary>The assignment that writes scripts for the serious reports.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="brief">What the review knows.</param>
    /// <param name="serious">The findings, by number.</param>
    internal WrittenJob Prove(string root, SkepticBrief brief, IReadOnlyList<(string Id, SkepticFinding Finding)> serious)
    {
        string list = string.Join('\n', serious.Select(one =>
            $"{one.Id} | {SkepticReportWriter.NameOf(one.Finding.Kind)} | {one.Finding.Place} | {one.Finding.What} | {one.Finding.Proof ?? "no proof was given"}"));
        string text = $"{Read("prove")}\n\n{Places(root, brief)} The script folder: `{Path.Combine(brief.Work, ScriptFolder)}`.\n\n# Your list\n\n{list}";
        return new WrittenJob(new SkepticJob("prove", SkepticPart.Prove, [.. serious.Select(one => one.Id)], text.Length), text);
    }

    /// <summary>The folder inside the work folder where the scripts go.</summary>
    internal const string ScriptFolder = "scripts";

    /// <summary>The number of a report.</summary>
    /// <param name="at">Its place in the list.</param>
    internal static string IdOf(int at) => string.Create(CultureInfo.InvariantCulture, $"F{at + 1:000}");

    private WrittenJob Promises(SkepticFacts facts, SkepticBrief brief)
    {
        string plans = brief.Plans.Count == 0 ? "None was found." : string.Join('\n', brief.Plans.Select(plan => $"- `{plan}`"));
        string list = $"{string.Join('\n', brief.Promises.Select(promise => $"- {promise.Id}: {promise.Text}"))}\n\n## The plans and decision records\n\n{plans}\n\n{Changed(facts.Change)}";
        return Reviewer("promises", SkepticPart.Promises, facts, brief, [.. brief.Promises.Select(promise => promise.Id)], [.. facts.Change.Files.Select(file => file.Path)], list);
    }

    private IEnumerable<WrittenJob> Code(SkepticFacts facts, SkepticBrief brief, Item[] changed)
    {
        int number = 0;
        HashSet<string> asked = new(StringComparer.Ordinal);
        foreach (Item[] list in Lists(changed.Where(item => item.Part == SkepticPart.Code)))
        {
            string[] files = PathsOf(list);
            (string Id, SimilarMethods Pair)[] pairs =
            [
                .. facts.Similar.Select((pair, at) => (SkepticReading.PairId(at), pair)).Where(one => files.Contains(one.pair.Changed.Path, StringComparer.Ordinal))
            ];
            string alike = pairs.Length == 0 ? string.Empty : $"\n\n## Methods that look alike\n\n{string.Join('\n', pairs.Select(one => $"- {one.Id}: {SkepticReportWriter.Describe(one.Pair)}"))}";
            (string Id, MethodQuestions About)[] questions =
            [
                .. facts.Questions.Select((one, at) => (Id: string.Create(CultureInfo.InvariantCulture, $"M{at + 1}"), About: one))
                    .Where(one => list.Any(item => Shows(item.Path, item.Text, one.About)) && asked.Add(one.Id))
            ];
            string about = questions.Length == 0 ? string.Empty : $"\n\n{Read("questions")}\n\nYour methods:\n\n{string.Join('\n', questions.Select(one => Describe(one.Id, one.About)))}";
            string[] items = [.. files, .. pairs.Select(one => one.Id), .. questions.SelectMany(one => one.About.Letters.Select(letter => $"{one.Id}{letter}"))];
            yield return Reviewer(Name("code", ++number), SkepticPart.Code, facts, brief, items, files, Show(list) + alike + about);
        }
    }

    /// <summary>Whether an excerpt shows a changed line of the method. A long file is cut, and only one reader gets the questions about a method.</summary>
    private static bool Shows(string path, string text, MethodQuestions one) => path == one.Path && text.Split('\n').Any(line =>
        line.StartsWith('+') && int.TryParse(line[1..].TrimStart().Split(' ')[0], CultureInfo.InvariantCulture, out int number) && number >= one.First && number <= one.Last);

    private static string Describe(string id, MethodQuestions one) => string.Create(
        CultureInfo.InvariantCulture,
        $"- {id} {string.Join(' ', one.Letters.ToCharArray())}: `{one.Name}` at `{one.Path}:{one.First}-{one.Last}`{string.Concat(one.Hints.Select(hint => $"; {hint}"))}");

    private IEnumerable<WrittenJob> Tests(SkepticFacts facts, SkepticBrief brief, Item[] items)
    {
        // The code already listed what the tests miss, when it could measure that. A worker then has only changed tests to judge.
        bool isMeasured = facts.Tests.Proof is { } proof && (proof.Mistakes is { Result.Tried: > 0 } || facts.Settings.Coverage);
        Item[] mine = [.. items.Where(item => item.Part == SkepticPart.Tests)];
        string known = isMeasured ? "Code already lists the changed lines that no test runs, and the mistakes that no test notices. Do not report those again.\n\n" : string.Empty;
        if (mine.Length == 0 && !isMeasured && facts.Tests.HasTests)
        {
            mine = [.. items.Where(item => item.Part == SkepticPart.Code)];
            known = "This change touches no test. Below is the changed code: find the tests that reach it, and report what none of them checks.\n\n";
        }

        int number = 0;
        foreach (Item[] list in Lists(mine))
            yield return Reviewer(Name("tests", ++number), SkepticPart.Tests, facts, brief, PathsOf(list), PathsOf(list), known + Show(list));
    }

    private IEnumerable<WrittenJob> Documents(SkepticFacts facts, SkepticBrief brief, Item[] items)
    {
        Item[] mine = [.. items.Where(item => item.Part == SkepticPart.Documents)];
        string[] all = [.. facts.Change.Files.Select(file => file.Path)];
        if (mine.Length == 0)
        {
            // A change without documents can still make one wrong.
            yield return Reviewer("documents1", SkepticPart.Documents, facts, brief, [], all, $"This change touches no document. Find the ones it makes wrong.\n\n{Changed(facts.Change)}");
            yield break;
        }

        int number = 0;
        foreach (Item[] list in Lists(mine))
            yield return Reviewer(Name("documents", ++number), SkepticPart.Documents, facts, brief, PathsOf(list), number == 1 ? all : PathsOf(list), $"{Show(list)}\n\n{Changed(facts.Change)}");
    }

    private WrittenJob Reviewer(
        string name, SkepticPart part, SkepticFacts facts, SkepticBrief brief, IReadOnlyList<string> items, IReadOnlyList<string> files, string list)
    {
        string[] left = [.. Enum.GetValues<ReviewFixLevel>().Where(level => level > facts.Settings.MinimumSeverity).Select(level => level.ToString())];
        StringBuilder text = new();
        Add(Read("reviewer") + (left.Length == 0 ? string.Empty : $"\n\nThis review leaves out: {string.Join(", ", left)}. Do not look for those."));
        Add($"# Your part\n\n{Read(NameOf(part))}");
        Add(Places(facts.Root, brief));
        Add($"# What code already checked\n\nThe structure rules in `{ReviewRuleSet.WrittenFile}` and `{ReviewRuleSet.GeneratedFile}`, whether the tests pass, long parameter lists, methods that are too large, and numbers that a constant already holds. Do not report those again.");
        Add($"# The rules of this project that fit this change\n\n{ReviewGuidance.Select(brief.Guidance, files)}");
        foreach ((string path, string said) in InstructionsFor(part, files, brief))
            Add($"# What `{path}` says\n\n{said.Trim()}");
        Add($"# Your list\n\n{list}");
        return new WrittenJob(new SkepticJob(name, part, items, text.Length), text.ToString());

        void Add(string one) => text.Append(text.Length == 0 ? string.Empty : "\n\n").Append(one.Trim());
    }

    /// <summary>The instructions of the folders on the list. Those of the whole repository are long, and only code is held against them.</summary>
    private static IEnumerable<KeyValuePair<string, string>> InstructionsFor(SkepticPart part, IReadOnlyList<string> files, SkepticBrief brief) =>
        brief.Instructions.Where(one => one.Key[..^"AGENTS.md".Length] is var folder
            && (folder.Length > 0 || part == SkepticPart.Code)
            && files.Any(file => file.StartsWith(folder, StringComparison.Ordinal)));

    private static string Places(string root, SkepticBrief brief) =>
        $"# Where things are\n\nThe code after the change: `{root}`. Every changed file with its changed lines: `{Path.Combine(brief.Work, "change.md")}`." +
        $"{(brief.Intent is null ? " Nobody wrote down what was asked." : $" What was asked: `{Path.Combine(brief.Work, "intent.md")}`.")} In a list, `+` is an added line and `-` a removed one.";

    private static string Changed(ReviewedChange change)
    {
        HashSet<string> unreadable = [.. ChangeExcerpts.Unreadable(change)];
        return $"## The changed files\n\n{string.Join('\n', change.Files.Select(file => $"- `{file.Path}`{(unreadable.Contains(file.Path) ? ", without lines to read" : string.Empty)}"))}";
    }

    /// <summary>Packs the items into as few lists as fit, because every list costs a worker that reads all the rules again.</summary>
    private static IEnumerable<Item[]> Lists(IEnumerable<Item> items)
    {
        List<List<Item>> lists = [];
        foreach (Item item in items)
        {
            if (lists.Find(list => list.Sum(one => one.Text.Length) + item.Text.Length <= LongestList && list.Sum(one => one.Questions) + item.Questions <= MostQuestions) is { } roomy)
                roomy.Add(item);
            else
                lists.Add([item]);
        }

        return lists.Select(list => list.ToArray());
    }

    private static string Show(IEnumerable<Item> list) => string.Join("\n\n", list.Select(item => $"## {item.Title}\n\n{item.Text}"));

    private static string[] PathsOf(IEnumerable<Item> list) => [.. list.Select(item => item.Path).Distinct(StringComparer.Ordinal)];

    private static SkepticPart PartOf(string path) =>
        ChangeExcerpts.IsText(path) ? SkepticPart.Documents : TestFiles.Holds(path) ? SkepticPart.Tests : SkepticPart.Code;

    private static string NameOf(SkepticPart part) => part switch
    {
        SkepticPart.Promises => "promises",
        SkepticPart.Code => "code",
        SkepticPart.Tests => "tests",
        SkepticPart.Documents => "documents",
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, "No reviewer does this part.")
    };

    private static string Name(string part, int number) => string.Create(CultureInfo.InvariantCulture, $"{part}{number}");

    private string Read(string name) => resources.ReadAllText($"Skeptic.{name}.md").Trim();

    private sealed record Item(string Title, string Path, SkepticPart Part, string Text, int Questions);
}
