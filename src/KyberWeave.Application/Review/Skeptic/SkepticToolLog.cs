using System.Globalization;
using System.Text;
using System.Text.Json;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Counts which lookups the workers of a review really use, so that a tool nobody needs is noticed.</summary>
/// <param name="files">Keeps one file for each review.</param>
/// <param name="environment">Names the home folder, where the files are out of reach of the workers.</param>
/// <param name="clock">Says when a review is too old to be under way.</param>
/// <remarks>The docs server writes the lines, because only it sees the calls. It belongs to no review, so the folder of a call tells which one it is for.</remarks>
public sealed class SkepticToolLog(IWritableFileSystem files, IProcessEnvironment environment, TimeProvider clock)
{
    /// <summary>The name of the report in a work folder. A review that has one is over.</summary>
    internal const string ReportFile = "report.md";

    /// <summary>The name under which a mistake counts that a worker asked to try on the tests.</summary>
    internal const string AskedMistake = "try a named mistake on the tests";

    private const string Ending = ".tools.jsonl";

    // About ten thousand calls.
    private const long LongestLog = 1024 * 1024;

    private static readonly TimeSpan LongestReview = TimeSpan.FromHours(24);
    private static readonly TimeSpan Kept = TimeSpan.FromDays(180);

    /// <summary>Everything a worker can look up, by the names in its instructions.</summary>
    internal static readonly IReadOnlyList<string> Given =
    [
        "code_find_symbol_definition",
        "code_read_symbol_source",
        "code_list_callers_of_symbol",
        "code_show_impact_of_changing_symbol",
        "code_list_ways_out_of_method",
        "code_compare_json_fields_with_recordings",
        "code_list_every_mention_of_name",
        "docs_answer_question_from_repo_documentation",
        "docs_find_documents_citing_code_symbol"
    ];

    /// <summary>Starts the count of a new review, and removes counts that are old.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <returns>False when another review already has this name.</returns>
    internal bool TryOpen(string work)
    {
        string path = PathOf(work);
        string folder = Path.GetDirectoryName(path)!;
        files.CreateDirectory(folder);
        string oldest = SkepticWorkFolder.NameOf(clock.GetUtcNow() - Kept);
        foreach (string old in files.EnumerateFiles(folder, $"*{Ending}", recursive: false).Where(one => string.CompareOrdinal(Path.GetFileName(one), oldest) < 0).ToArray())
            files.DeleteFile(old);
        return files.TryCreateNewFile(path);
    }

    /// <summary>Removes the count of a review that could not start.</summary>
    /// <param name="work">The folder of the review.</param>
    internal void Discard(string work) => files.DeleteFile(PathOf(work));

    /// <summary>Counts one call for the review under way in a repository. Without one it does nothing.</summary>
    /// <param name="root">The folder the call was about.</param>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="failed">Whether it gave no answer.</param>
    /// <returns>Whether the call was counted. A count that cannot be written never stops the call.</returns>
    public bool Record(string root, string tool, bool failed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(tool);
        try
        {
            string all = Path.Combine(root, UserStatePaths.SkepticReviewsRelativeDirectory);
            if (!files.DirectoryExists(all))
                return false;

            string earliest = SkepticWorkFolder.NameOf(clock.GetUtcNow() - LongestReview);
            string? work = files.EnumerateDirectories(all)
                .Where(folder => string.CompareOrdinal(Path.GetFileName(folder), earliest) >= 0
                    && files.FileExists(StateOf(environment, folder)) && !files.FileExists(Path.Combine(folder, ReportFile)))
                .MaxBy(Path.GetFileName, StringComparer.Ordinal);
            return work is not null && files.FileExists(PathOf(work)) && Add(work, tool, failed);
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return false;
        }
    }

    /// <summary>Counts one call for a review.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="failed">Whether it gave no answer.</param>
    /// <returns>Whether it was counted. A worker that calls a tool in a loop must not fill the disk.</returns>
    internal bool Add(string work, string tool, bool failed)
    {
        string path = PathOf(work);
        if (files.FileExists(path) && files.GetLength(path) >= LongestLog)
            return false;

        using Stream stream = files.OpenAppendShared(path);
        stream.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Call(clock.GetUtcNow(), tool, failed)) + "\n"));
        return true;
    }

    /// <summary>What the workers of one review used, in one sentence for its report.</summary>
    /// <param name="work">The folder of the review.</param>
    internal string Describe(string work)
    {
        IReadOnlyList<SkepticToolUse> used = Sum([files.FileExists(PathOf(work)) ? PathOf(work) : null]);
        string[] never = [.. used.Where(one => one.Calls == 0).Select(one => $"`{one.Tool}`")];
        string calls = string.Join(", ", used.Where(one => one.Calls > 0).Select(one => string.Create(
            CultureInfo.InvariantCulture, $"{one.Calls}× `{one.Tool}`{(one.Failed > 0 ? $" ({one.Failed} without an answer)" : string.Empty)}")));
        return calls.Length == 0
            ? "No lookup of the workers was counted. Either they used none, or their docs server is older than this command."
            : $"Lookups of the workers: {calls}.{(never.Length == 0 ? string.Empty : $" Nobody used {string.Join(", ", never)}.")}";
    }

    /// <summary>What the workers of all reviews on this machine used.</summary>
    /// <returns>How many reviews were counted, and each tool with its calls, the most used first.</returns>
    internal (int Reviews, IReadOnlyList<SkepticToolUse> Tools) All()
    {
        string folder = UserStatePaths.SkepticStatesDirectory(environment.HomeDirectory);
        string[] logs = files.DirectoryExists(folder) ? [.. files.EnumerateFiles(folder, $"*{Ending}", recursive: false)] : [];
        return (logs.Length, Sum(logs));
    }

    private IReadOnlyList<SkepticToolUse> Sum(IReadOnlyList<string?> logs)
    {
        (string Log, Call Call)[] calls = [.. logs.OfType<string>().SelectMany(log => files.ReadAllText(log).Split('\n').Select(Read).OfType<Call>().Select(call => (log, call)))];
        ILookup<string, (string Log, Call Call)> byTool = calls.ToLookup(one => one.Call.Tool, StringComparer.Ordinal);
        return
        [
            .. Given.Append(AskedMistake).Union(byTool.Select(one => one.Key), StringComparer.Ordinal)
                .Select(tool => new SkepticToolUse(
                    tool, byTool[tool].Count(), byTool[tool].Count(one => one.Call.Failed), byTool[tool].Select(one => one.Log).Distinct(StringComparer.Ordinal).Count()))
                .OrderByDescending(one => one.Calls)
        ];
    }

    private static Call? Read(string line)
    {
        try
        {
            return line.Length == 0 ? null : JsonSerializer.Deserialize<Call>(line);
        }
        catch (JsonException)
        {
            // Two servers can write at the same moment, and half a line counts nothing.
            return null;
        }
    }

    /// <summary>Where the state of a review is saved. A folder without one belongs to no review that started.</summary>
    /// <param name="environment">Names the home folder.</param>
    /// <param name="work">The folder of the review.</param>
    internal static string StateOf(IProcessEnvironment environment, string work) => InHome(environment, work, ".json");

    private string PathOf(string work) => InHome(environment, work, Ending);

    private static string InHome(IProcessEnvironment environment, string work, string ending) =>
        Path.Combine(UserStatePaths.SkepticStatesDirectory(environment.HomeDirectory), $"{Path.GetFileName(Path.TrimEndingDirectorySeparator(work))}{ending}");

    private sealed record Call(DateTimeOffset At, string Tool, bool Failed);
}
