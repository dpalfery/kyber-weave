using System.Globalization;
using System.Text.Json;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Keeps the files of a review: the assignments and answers in the repository's cache, and the state in the home folder.</summary>
/// <param name="files">Reads and writes them.</param>
/// <param name="environment">Names the home folder.</param>
/// <param name="clock">Names a new folder by its time.</param>
/// <param name="log">Counts what the workers of a review use.</param>
/// <remarks>
/// The workers read text that a stranger may have written, and they can write into the work folder. So the state, which
/// holds the settings and the findings, stays where they have no business, and only their answers are read back.
/// </remarks>
public sealed class SkepticWorkFolder(IWritableFileSystem files, IProcessEnvironment environment, TimeProvider clock, SkepticToolLog log)
{
    private const string Stamp = "yyyyMMdd-HHmmssfff";
    private const string LastLine = "End of your assignment.";

    /// <summary>The most bytes of one file that a worker wrote. A longer one is no answer, and it must not fill the memory.</summary>
    internal const long LongestAnswer = 1024 * 1024;

    internal static readonly TimeSpan Kept = TimeSpan.FromDays(14);

    // The options a file by this version always fulfils. Another version's file, or a damaged one, must not become half a review.
    private static readonly JsonSerializerOptions Strict = new() { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };

    /// <summary>Makes the folder of a new review, and removes the ones of reviews long gone.</summary>
    /// <param name="root">The repository root.</param>
    /// <returns>The absolute folder.</returns>
    internal string Create(string root)
    {
        KeepCacheOutOfGit(files, root);
        string all = Path.Combine(root, UserStatePaths.SkepticReviewsRelativeDirectory);
        files.CreateDirectory(all);
        string oldest = NameOf(clock.GetUtcNow() - Kept);
        foreach (string old in files.EnumerateDirectories(all).Where(folder => string.CompareOrdinal(Path.GetFileName(folder), oldest) < 0).ToArray())
            TryEach(() => files.DeleteTreeNoFollow(old), () => files.DeleteFile(StateOf(old)));

        // Two reviews can start in the same moment, also in two checkouts, and the files in the home folder have only this name.
        DateTimeOffset started = clock.GetUtcNow();
        string work = Path.Combine(all, NameOf(started));
        while (!log.TryOpen(work))
        {
            started += TimeSpan.FromMilliseconds(1);
            work = Path.Combine(all, NameOf(started));
        }

        try
        {
            // A worker may be allowed to write files and not to make folders.
            files.CreateDirectory(Path.Combine(work, SkepticAssignments.ScriptFolder));
            return work;
        }
        catch
        {
            Discard(work);
            throw;
        }
    }

    /// <summary>Removes what it can of a review that could not start. It never fails, so the reason for that is what the caller sees.</summary>
    /// <param name="work">The folder of the review.</param>
    internal void Discard(string work) => TryEach(() => files.DeleteTreeNoFollow(work), () => files.DeleteFile(StateOf(work)), () => log.Discard(work));

    private static void TryEach(params Action[] steps)
    {
        foreach (Action step in steps)
        {
            try
            {
                step();
            }
            // slopwatch-ignore: SW003 a later review removes what is left when it is old, and neither a start nor the reason it failed may be lost over it
            catch (Exception ex) when (FileFailure.Is(ex))
            {
                // The other steps still run.
            }
        }
    }

    /// <summary>The name of a review that started at a time. A later review has a greater name.</summary>
    /// <param name="started">The time.</param>
    internal static string NameOf(DateTimeOffset started) => started.ToString(Stamp, CultureInfo.InvariantCulture);

    /// <summary>Lets git ignore the cache, also in a repository that never set Kyber-Weave up.</summary>
    /// <param name="files">Writes the file.</param>
    /// <param name="root">The repository root.</param>
    internal static void KeepCacheOutOfGit(IWritableFileSystem files, string root)
    {
        string ignore = Path.Combine(root, UserStatePaths.AnalysisCacheRelativeDirectory, ".gitignore");
        if (files.FileExists(ignore))
            return;

        files.CreateDirectory(Path.GetDirectoryName(ignore)!);
        files.WriteAllText(ignore, "*\n");
    }

    /// <summary>Writes an assignment.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="name">The name of the assignment.</param>
    /// <param name="text">What it says.</param>
    internal void Assign(string work, string name, string text) => Write(work, $"{name}.md", $"{text.TrimEnd()}\n\n{LastLine}\n");

    /// <summary>What an assignment says, without its last line.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="name">The name of the assignment.</param>
    internal string Assignment(string work, string name) =>
        files.ReadAllText(Path.Combine(work, $"{name}.md")).Replace(LastLine, string.Empty, StringComparison.Ordinal).TrimEnd();

    /// <summary>Writes another file of the review.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="file">The name of the file.</param>
    /// <param name="text">What it says.</param>
    internal void Write(string work, string file, string text) => files.WriteAllText(Path.Combine(work, file), text);

    /// <summary>What a worker answered, or an empty text when it wrote nothing that can be used.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="name">The name of the assignment.</param>
    internal string Answer(string work, string name) => ReadWritten(files, work, $"{name}.answer.md") ?? string.Empty;

    /// <summary>What a worker wrote into a file, or null when the file is empty, too long, a link, or cannot be read.</summary>
    /// <param name="files">Reads the file.</param>
    /// <param name="work">The folder of the review.</param>
    /// <param name="file">The file, relative to that folder.</param>
    internal static string? ReadWritten(IFileSystem files, string work, string file)
    {
        string path = Path.Combine(work, file);
        try
        {
            // A link can lead anywhere. A device or a pipe has no length, and reading it may never end.
            if (!files.FileExists(path) || IsBehindLink(files, work, path) || files.GetLength(path) == 0)
                return null;

            using Stream stream = files.OpenRead(path);
            return BoundedFileReader.ReadAllText(stream, LongestAnswer);
        }
        catch (Exception ex) when (ex is InvalidDataException || FileFailure.Is(ex))
        {
            return null;
        }
    }

    /// <summary>Whether the file, or a folder between it and the repository's root, is a link. What is above the root is the user's own.</summary>
    private static bool IsBehindLink(IFileSystem files, string work, string path)
    {
        string? root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(work));
        foreach (string _ in UserStatePaths.SkepticReviewsRelativeDirectory.Split('/'))
            root = Path.GetDirectoryName(root);

        for (string? at = path; at is not null && at != root; at = Path.GetDirectoryName(at))
        {
            // Some links of Windows name no target, and only the attribute shows them.
            if (files.GetLinkTarget(at) is not null || files.GetAttributes(at).HasFlag(FileAttributes.ReparsePoint))
                return true;
        }

        return false;
    }

    /// <summary>Saves where the review stands.</summary>
    /// <param name="work">The folder of the review.</param>
    /// <param name="state">The state.</param>
    internal void Save(string work, SkepticReviewState state)
    {
        string path = StateOf(work);
        files.CreateDirectory(Path.GetDirectoryName(path)!);
        files.WriteAllTextAtomic(path, JsonSerializer.Serialize(state));
    }

    /// <summary>Where the review stands, or null when this folder belongs to none or what was saved is damaged.</summary>
    /// <param name="work">The folder of the review.</param>
    internal SkepticReviewState? Load(string work)
    {
        string path = StateOf(work);
        if (!files.FileExists(path))
            return null;

        try
        {
            return JsonSerializer.Deserialize<SkepticReviewState>(files.ReadAllText(path), Strict) is { } state && IsWhole(state) ? state : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether a review can go on from here: it has a stage and, until it is done, an assignment to go on from.</summary>
    private static bool IsWhole(SkepticReviewState state) =>
        Enum.IsDefined(state.Stage) && (state.Stage == SkepticStage.Done || state.Jobs.Count > 0) && state.Jobs.All(job => job is { } one && Enum.IsDefined(one.Part));

    private string StateOf(string work) => SkepticToolLog.StateOf(environment, work);
}
