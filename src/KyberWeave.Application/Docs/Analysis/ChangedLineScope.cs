using System.ComponentModel;
using System.Text.RegularExpressions;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Core.Docs.Analysis.Claims;
using KyberWeave.Core.Review;

namespace KyberWeave.Core.Docs.Analysis;

/// <summary>The documentation a change adds, edits or shortens, so an analysis can be limited to what the change wrote.</summary>
public sealed partial class ChangedLineScope
{
    private readonly string _repositoryRoot;

    private readonly IReadOnlyDictionary<string, IReadOnlyList<ChangedBlock>> _blocks;

    private readonly IReadOnlySet<string> _untracked;

    private ChangedLineScope(
        string repositoryRoot,
        IReadOnlyDictionary<string, IReadOnlyList<ChangedBlock>> blocks,
        IReadOnlySet<string> untracked)
    {
        _repositoryRoot = repositoryRoot;
        _blocks = blocks;
        _untracked = untracked;
    }

    /// <summary>Reads the lines changed between the merge base of <paramref name="baseRef"/> and the files on disk.</summary>
    /// <param name="changes">Reads the change from git.</param>
    /// <param name="repositoryRoot">The absolute repository root.</param>
    /// <param name="baseRef">The ref the change is compared with.</param>
    /// <param name="cancellationToken">Cancels the git runs.</param>
    /// <exception cref="InvalidOperationException">
    /// The change cannot be read. An unknown scope is never an empty one: that would report a clean run.
    /// </exception>
    public static async Task<ChangedLineScope> ReadAsync(
        IGitChangeReader changes,
        string repositoryRoot,
        string baseRef,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentNullException.ThrowIfNull(baseRef);

        if (GitChangeParsing.ValidateBase(baseRef) is { } refusal)
            throw Unreadable(refusal);

        try
        {
            // Only the documentation: a whole-change diff can be larger than the process output limit.
            string patch = await changes
                .DiffMatchingSinceMergeBaseAsync(repositoryRoot, baseRef, "*.md", cancellationToken)
                .ConfigureAwait(false);
            IReadOnlyList<ChangedPath> paths = await changes
                .ResolveSinceMergeBaseAsync(repositoryRoot, baseRef, cancellationToken)
                .ConfigureAwait(false);
            return FromPatch(repositoryRoot, patch, paths);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or TimeoutException)
        {
            throw Unreadable(exception.Message, exception);
        }
    }

    /// <summary>Whether the change added, edited or removed at least one line of the claim.</summary>
    /// <param name="claim">The claim to look for.</param>
    public bool Touches(Claim claim)
    {
        ArgumentNullException.ThrowIfNull(claim);
        string path = Path.GetRelativePath(_repositoryRoot, claim.FilePath).Replace(Path.DirectorySeparatorChar, '/');
        return _untracked.Contains(path)
            || (_blocks.TryGetValue(path, out IReadOnlyList<ChangedBlock>? blocks)
                && blocks.Any(block => block.Touches(claim)));
    }

    /// <summary>Builds the scope from git's output.</summary>
    /// <param name="repositoryRoot">The absolute root the changed paths are relative to.</param>
    /// <param name="patch">The diff, without context lines, of the changed documents.</param>
    /// <param name="paths">Every path the change touches, untracked files included.</param>
    /// <exception cref="InvalidOperationException">The diff names a file git's list does not.</exception>
    internal static ChangedLineScope FromPatch(string repositoryRoot, string patch, IReadOnlyList<ChangedPath> paths)
    {
        HashSet<string> known = paths.Select(path => path.Path).ToHashSet(StringComparer.Ordinal);
        Dictionary<string, IReadOnlyList<ChangedBlock>> blocks = new(StringComparer.Ordinal);
        foreach (IGrouping<string, ChangedBlock> file in ParseBlocks(patch).GroupBy(block => block.Path, StringComparer.Ordinal))
        {
            // The lines would sit under a name no document has, and the run would look clean.
            if (!known.Contains(file.Key))
                throw new InvalidOperationException($"the diff names '{file.Key}', which is not in git's list of changed files.");

            blocks[file.Key] = [.. file];
        }

        return new ChangedLineScope(
            repositoryRoot,
            blocks,
            paths.Where(path => path.Kind == ChangeKind.Untracked)
                .Select(path => path.Path)
                .ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>Reads each hunk of a diff without context lines. A deleted file has no lines left, so it gives none.</summary>
    private static List<ChangedBlock> ParseBlocks(string patch)
    {
        List<ChangedBlock> blocks = [];
        string? path = null;
        string[] lines = patch.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index];
            if (line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                path = GitQuotedPath.Read(line[4..].TrimEnd('\r', '\t'));
                path = path.StartsWith("b/", StringComparison.Ordinal) ? path[2..] : null;
            }
            else if (line.StartsWith("@@ ", StringComparison.Ordinal)
                && GitDiffParser.TryParseHunkHeader(line, out _, out int removedCount, out int start, out int addedCount))
            {
                // The body is counted, not recognised: a removed "-- x" prints as "--- x", like a file header.
                List<string> removed = [];
                List<string> added = [];
                for (int left = removedCount + addedCount; left > 0 && index + 1 < lines.Length;)
                {
                    string body = lines[++index];
                    if (body.StartsWith('\\'))
                        continue;

                    left--;
                    if (body.StartsWith('-') || body.StartsWith('+'))
                        (body[0] == '-' ? removed : added).Add(body[1..].TrimStart('\uFEFF').TrimEnd('\r'));
                }

                // A line that only gained or lost its line ending is printed as removed and as added. Text added or
                // removed after a last line without a line ending does that to it, and its words did not change.
                int shared = Math.Min(removed.Count, added.Count);
                int head = 0;
                while (head < shared && removed[head] == added[head])
                    head++;
                int tail = 0;
                while (tail < shared - head && removed[^(tail + 1)] == added[^(tail + 1)])
                    tail++;
                removed = removed[head..^tail];
                int addedLines = added.Count - head - tail;

                // git names the line before a hunk that adds nothing, and the first added line of any other.
                int first = (addedCount == 0 ? start + 1 : start) + head;
                if (path is not null && (removed.Count > 0 || addedLines > 0))
                    blocks.Add(new ChangedBlock(path, first, first + addedLines - 1, removed));
            }
        }

        return blocks;
    }

    /// <summary>The HTML tags that CommonMark lets end a paragraph. Any other tag is part of the prose around it.</summary>
    private const string HtmlBlockNames =
        "address|article|aside|base|basefont|blockquote|body|caption|center|col|colgroup|dd|details|dialog|dir|div|dl|dt|"
        + "fieldset|figcaption|figure|footer|form|frame|frameset|h[1-6]|head|header|hr|html|iframe|legend|li|link|main|menu|"
        + "menuitem|nav|noframes|ol|optgroup|option|p|param|pre|script|search|section|style|summary|table|tbody|td|textarea|"
        + "tfoot|th|thead|title|tr|track|ul";

    private static InvalidOperationException Unreadable(string reason, Exception? inner = null) =>
        new($"{DocumentationAnalysisRuleIds.ChangeScopeRuleCode}: the changed lines could not be read: {reason.TrimEnd('.')}. "
            + "If the ref is missing, fetch the full history and re-run.", inner);

    /// <summary>One run of changed lines in a document.</summary>
    /// <param name="Path">The document's repository-relative path.</param>
    /// <param name="First">The first added line, or the line after the removed text when nothing was added.</param>
    /// <param name="Last">The last added line; one less than <paramref name="First"/> when nothing was added.</param>
    /// <param name="Removed">The removed lines, in order.</param>
    private sealed record ChangedBlock(string Path, int First, int Last, IReadOnlyList<string> Removed)
    {
        public bool Touches(Claim claim)
        {
            if (claim.StartLine <= Last && claim.EndLine >= First)
                return true;

            if (Removed.Count == 0)
                return false;

            // A removed line beside the claim was part of it only when nothing ended the block between them. Without
            // that test, removing the next list item or table row would report an old repeat.
            bool cutInside = claim.StartLine < First && claim.EndLine > Last;
            bool cutAtEnd = claim.Kind is ClaimKind.Paragraph or ClaimKind.ListItem
                && claim.EndLine == First - 1 && ContinuesProse(Removed[0]);
            bool cutAtStart = claim.Kind == ClaimKind.Paragraph
                && claim.StartLine == Last + 1 && ContinuesProse(Removed[^1]);
            return cutInside || cutAtEnd || cutAtStart;
        }

        private static bool ContinuesProse(string line) => !BlockStartPattern().IsMatch(line);
    }

    /// <summary>
    /// A line that ends the paragraph above it: a blank line, or a heading, list item, table row, fence, rule or HTML
    /// block. Quote markers are read past, because a claim inside a quote has them on every line.
    /// </summary>
    [GeneratedRegex(
        @"^\s*(?:>\s*)*(?:$|#{1,6}(?:\s|$)|[-*+](?:\s|$)|\d+[.)](?:\s|$)|\||`{3}|~{3}|[-*_=]{3}|<[!?]|</?(?:" + HtmlBlockNames + @")(?:[\s/>]|$))",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex BlockStartPattern();
}
