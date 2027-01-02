using System.Globalization;
using System.Text.RegularExpressions;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Turns a patch without context lines into the changed files and their changed places.</summary>
/// <remarks>
/// A changed place is as long as its header says. That is what tells the header of the next file from a removed or
/// added line that looks like one.
/// </remarks>
internal static partial class UnifiedDiffParser
{
    private const string FileHeader = "diff --git ";

    /// <summary>Reads a patch made with <c>--unified=0</c> and the prefixes <c>a/</c> and <c>b/</c>.</summary>
    /// <param name="patch">The patch.</param>
    internal static IReadOnlyList<ReviewChangedFile> Parse(string patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        List<ReviewChangedFile> files = [];
        string[] lines = patch.Split('\n');
        int at = 0;
        while (at < lines.Length)
        {
            if (lines[at].StartsWith(FileHeader, StringComparison.Ordinal))
                files.Add(ReadFile(lines, ref at));
            else
                at++;
        }

        return files;
    }

    private static ReviewChangedFile ReadFile(string[] lines, ref int at)
    {
        string header = lines[at++].TrimEnd('\r')[FileHeader.Length..];
        string? before = null;
        string? after = null;
        string? movedFrom = null;
        string? movedTo = null;
        bool added = false;
        bool deleted = false;
        List<ReviewChangeHunk> hunks = [];
        while (at < lines.Length && !lines[at].StartsWith(FileHeader, StringComparison.Ordinal))
        {
            string line = lines[at].TrimEnd('\r');
            if (HunkHeader().Match(line) is { Success: true } hunk)
            {
                at++;
                hunks.Add(ReadHunk(lines, ref at, hunk));
                continue;
            }

            if (line.StartsWith("new file mode", StringComparison.Ordinal)) added = true;
            else if (line.StartsWith("deleted file mode", StringComparison.Ordinal)) deleted = true;
            else if (Value(line, "rename from ") is { } from) movedFrom = GitQuotedPath.Read(from);
            else if (Value(line, "rename to ") is { } to) movedTo = GitQuotedPath.Read(to);
            else if (Value(line, "--- ") is { } old) before = WithoutPrefix(old);
            else if (Value(line, "+++ ") is { } current) after = WithoutPrefix(current);
            at++;
        }

        string path = movedTo ?? after ?? before ?? NameInHeader(header);
        ReviewChangeKind kind = deleted ? ReviewChangeKind.Deleted
            : added ? ReviewChangeKind.Added
            : movedFrom is not null ? ReviewChangeKind.Moved
            : ReviewChangeKind.Modified;
        return new ReviewChangedFile(path, movedFrom, kind, hunks);
    }

    private static ReviewChangeHunk ReadHunk(string[] lines, ref int at, Match header)
    {
        int removedLeft = Count(header.Groups["oldCount"]);
        int addedLeft = Count(header.Groups["newCount"]);
        List<string> removed = [];
        List<string> added = [];
        while (at < lines.Length && (removedLeft > 0 || addedLeft > 0))
        {
            string line = lines[at++].TrimEnd('\r');
            if (line.StartsWith('-'))
            {
                removed.Add(line[1..]);
                removedLeft--;
            }
            else if (line.StartsWith('+'))
            {
                added.Add(line[1..]);
                addedLeft--;
            }
            else if (!line.StartsWith('\\'))
            {
                throw new InvalidOperationException($"The patch has a line that is neither added nor removed: {line}");
            }
        }

        return new ReviewChangeHunk(Number(header.Groups["oldStart"]), Number(header.Groups["newStart"]), removed, added);
    }

    private static int Count(Group group) => group.Success ? Number(group) : 1;

    private static int Number(Group group) => int.Parse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);

    private static string? Value(string line, string name) => line.StartsWith(name, StringComparison.Ordinal) ? line[name.Length..] : null;

    private static string? WithoutPrefix(string written)
    {
        string path = GitQuotedPath.Read(written.TrimEnd('\t'));
        return path == "/dev/null" ? null : path[2..];
    }

    /// <summary>The name in <c>a/x b/x</c>, for a file that has no other header: the same path two times.</summary>
    private static string NameInHeader(string header) => GitQuotedPath.Read(header[..(header.Length / 2)])[2..];

    [GeneratedRegex(@"^@@ -(?<oldStart>\d+)(?:,(?<oldCount>\d+))? \+(?<newStart>\d+)(?:,(?<newCount>\d+))? @@", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HunkHeader();
}
