using System.Text.Json;
using System.Text.RegularExpressions;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Evidence;

/// <summary>Holds the JSON fields that code reads against the JSON that tests keep from the real program.</summary>
/// <param name="files">Reads the recordings.</param>
/// <remarks>A field that code reads and no recording holds is often a field that never comes: the tests then pass on JSON someone made up.</remarks>
public sealed partial class RecordedFieldCheck(IFileSystem files)
{
    // With fewer names than this, or with fewer of them recorded, the likeness of code and recording is chance.
    private const int LeastFields = 3;
    private const double LeastRecorded = 0.6;
    private const int MostUnread = 30;
    private const long LongestRecording = 2 * 1024 * 1024;

    /// <summary>The fields a file reads by their names in quotes, each with the first line that reads it.</summary>
    /// <param name="text">The text of the file.</param>
    internal static IReadOnlyList<SourceName> FieldsIn(string text)
    {
        List<SourceName> fields = [];
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        for (int at = 0; at < lines.Length; at++)
        {
            string line = lines[at].TrimStart();
            if (!line.StartsWith("//", StringComparison.Ordinal) && !line.StartsWith('*'))
                fields.AddRange(Field().Matches(line).Select(field => new SourceName(field.Groups["name"].Value, at + 1)));
        }

        return [.. fields.DistinctBy(field => field.Text)];
    }

    /// <summary>Whether a path is JSON that tests keep.</summary>
    /// <param name="path">The repository-relative path.</param>
    internal static bool IsRecording(string path) =>
        (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
        && (TestFiles.Holds(path) || Folder().IsMatch(path));

    /// <summary>Compares the fields with the recordings that fit them, or with the ones a caller chose.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="fields">The fields the code reads.</param>
    /// <param name="recordings">The recordings to choose from.</param>
    /// <param name="isChosen">Whether the caller named these recordings, so that all of them count.</param>
    /// <returns>The comparison, or null when no recording belongs to this code.</returns>
    internal RecordedFields? Compare(string root, IReadOnlyList<SourceName> fields, IEnumerable<string> recordings, bool isChosen)
    {
        if (fields.Count < (isChosen ? 1 : LeastFields))
            return null;

        HashSet<string> wanted = [.. fields.Select(field => field.Text)];
        (string Path, HashSet<string> Names)[] all =
        [
            .. recordings.AsParallel().AsOrdered().Select(path => (Path: path, Names: NamesIn(Path.Combine(root, path)))).Where(one => one.Names.Count > 0)
        ];
        if (!isChosen)
        {
            (string Path, HashSet<string> Names) best = all.MaxBy(one => one.Names.Count(wanted.Contains));
            if (best.Path is null || best.Names.Count(wanted.Contains) < LeastRecorded * wanted.Count)
                return null;

            // What stands in one folder was recorded for the same code, each file with another answer.
            string folder = FolderOf(best.Path);
            all = [.. all.Where(one => FolderOf(one.Path) == folder)];
        }

        HashSet<string> recorded = [.. all.SelectMany(one => one.Names)];
        return all.Length == 0
            ? null
            : new RecordedFields(
                [.. all.Select(one => one.Path)],
                wanted.Count,
                [.. fields.Where(field => !recorded.Contains(field.Text))],
                [.. recorded.Where(name => !wanted.Contains(name)).Order(StringComparer.Ordinal).Take(MostUnread)]);
    }

    private HashSet<string> NamesIn(string path)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        try
        {
            if (files.GetLength(path) > LongestRecording)
                return names;

            string text = files.ReadAllText(path);
            string[] documents = path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ? text.Split('\n', StringSplitOptions.RemoveEmptyEntries) : [text];
            foreach (string one in documents.Where(one => !string.IsNullOrWhiteSpace(one)))
            {
                using JsonDocument document = JsonDocument.Parse(one);
                Add(document.RootElement, names);
            }
        }
        // slopwatch-ignore: SW003 a recording of a broken answer is a valid test file, and it holds no field to compare
        catch (Exception ex) when (ex is JsonException || FileFailure.Is(ex))
        {
            // The names that were read before it broke still count.
        }

        return names;
    }

    private static void Add(JsonElement element, HashSet<string> names)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement one in element.EnumerateArray())
                Add(one, names);
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty field in element.EnumerateObject())
            {
                _ = names.Add(field.Name);
                Add(field.Value, names);
            }
        }
    }

    private static string FolderOf(string path) => path[..(path.LastIndexOf('/') + 1)];

    // How System.Text.Json, serde, Swift's CodingKeys and an index with a text name a field. A text that is assigned to is written, not read.
    [GeneratedRegex(
        """(?:\b(?:Try)?GetProperty\(\s*|\bJsonPropertyName\(\s*|\.get\(\s*|\brename\s*=\s*)"(?<name>[A-Za-z_$][\w$-]*)"|(?<=[\w)\]?])\["(?<name>[A-Za-z_$][\w$-]*)"\](?!\s*=[^=])|^case\s+\w+\s*=\s*"(?<name>[A-Za-z_$][\w$-]*)"$""",
        RegexOptions.CultureInvariant)]
    private static partial Regex Field();

    [GeneratedRegex("(?:^|/)(?:fixtures|recordings|recorded|samples|testdata|snapshots)/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Folder();
}
