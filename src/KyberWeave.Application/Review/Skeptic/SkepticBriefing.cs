using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Collects what the workers must know and would otherwise have to look up: what was asked, and the project's own instructions.</summary>
/// <param name="files">Reads the files as they are now.</param>
/// <param name="changes">Reads them as they were before the change.</param>
/// <param name="lister">Lists the repository's files.</param>
public sealed class SkepticBriefing(IFileSystem files, IReviewChangeReader changes, IRepositoryFileLister lister)
{
    private const string Instructions = "AGENTS.md";

    /// <summary>The text of an intent, which a caller gives as text or as the path of a file.</summary>
    /// <param name="root">The repository root, which a relative path starts from.</param>
    /// <param name="intent">What the caller gave.</param>
    /// <returns>The text, or why there is none.</returns>
    internal (string? Text, string? Problem) ReadIntent(string root, string intent)
    {
        bool isOneWord = !intent.Trim().Any(char.IsWhiteSpace);
        string path = Path.Combine(root, intent.Trim());
        if (intent.Length < 1_000 && !intent.Contains('\n', StringComparison.Ordinal) && files.FileExists(path))
        {
            try
            {
                string text = files.ReadAllText(path);
                return string.IsNullOrWhiteSpace(text) ? (null, $"The intent file '{intent}' is empty.") : (text, null);
            }
            catch (Exception ex) when (FileFailure.Is(ex))
            {
                return (null, $"The intent file '{intent}' cannot be read: {ex.Message}");
            }
        }

        // One word is a path that is not there, an issue number or a link, and none of them says what was asked.
        return isOneWord ? (null, $"The intent '{intent}' is neither a file nor a text. Give the text of the issue, story, plan or spec.") : (intent, null);
    }

    /// <summary>What the workers must know.</summary>
    /// <param name="facts">What code found.</param>
    /// <param name="work">The folder of the review.</param>
    /// <param name="intent">What was asked, or null.</param>
    /// <param name="commit">The commit to read the project's instructions from, or null for the files on disk.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<SkepticBrief> CollectAsync(SkepticFacts facts, string work, string? intent, string? commit, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> listed = await lister.ListAsync(facts.Root, cancellationToken).ConfigureAwait(false);
        string[] changed = [.. facts.Change.Files.Select(file => file.Path)];

        SortedDictionary<string, string> instructions = new(StringComparer.Ordinal);
        foreach (string path in changed.SelectMany(FoldersOf).Distinct(StringComparer.Ordinal).Select(folder => folder + Instructions))
        {
            if (await ReadAsync(facts.Root, path, commit, cancellationToken).ConfigureAwait(false) is { } text)
                instructions.Add(path, text);
        }

        return new SkepticBrief(
            work,
            intent,
            intent is null ? [] : Intent.Promises(intent),
            intent is null ? [] : Intent.Plans(intent, changed, listed),
            await ReadAsync(facts.Root, ReviewRuleSet.GuidanceFile, commit, cancellationToken).ConfigureAwait(false),
            instructions);
    }

    private async Task<string?> ReadAsync(string root, string path, string? commit, CancellationToken cancellationToken)
    {
        if (commit is not null)
            return await changes.ReadAtAsync(root, commit, path, cancellationToken).ConfigureAwait(false);

        string full = Path.Combine(root, path);
        return files.FileExists(full) ? files.ReadAllText(full) : null;
    }

    /// <summary>The folder of a file and every folder above it, each with its slash; the root is an empty text.</summary>
    private static IEnumerable<string> FoldersOf(string path)
    {
        for (int at = path.LastIndexOf('/'); at > 0; at = path.LastIndexOf('/', at - 1))
            yield return path[..(at + 1)];
        yield return string.Empty;
    }
}
