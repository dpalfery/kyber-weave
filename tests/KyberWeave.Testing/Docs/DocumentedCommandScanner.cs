using System.Text.RegularExpressions;
using KyberWeave.Tests.Corpus;

namespace KyberWeave.Tests.Docs;

/// <summary>One command line a document shows: its line, the words after the program name, and the text it came from.</summary>
/// <param name="Line">The 1-based line the code starts on.</param>
/// <param name="Words">The words after the program name, up to the end of the command.</param>
/// <param name="Text">The code as the document writes it, on one line.</param>
public sealed record DocumentedCommand(int Line, IReadOnlyList<string> Words, string Text);

/// <summary>Finds the command lines a Markdown document shows as code, so a test can check that they exist.</summary>
/// <remarks>
/// Only code counts, and only where a command can start: a sentence such as "a kyber-weave block" names the product,
/// not a command.
/// </remarks>
public static partial class DocumentedCommandScanner
{
    private static readonly string[] CurrentContentRoots = ["docs", ".apm", "products", "src", "dash", "samples", "templates", "npm", "homebrew"];

    // Each describes a program that is not the current one: what was decided, what is finished, or what is not built yet.
    private static readonly string[] OtherTimeSegments = ["/archive/", "/docs/adr/", "/docs/plans/", "/docs/specs/", "/docs/todo/"];

    // Handover notes and the refactor plan record one past session, so nobody updates them when a command changes.
    private static readonly string[] OtherTimeRootFiles = ["HANDOVER", "REFACTOR-"];

    /// <summary>The Markdown files that describe the program as it is now.</summary>
    /// <param name="corpus">The checkout to list.</param>
    public static IReadOnlyList<string> CurrentDocuments(ICorpusSource corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);
        return
        [
            .. corpus.EnumerateFiles(string.Empty, "*.md", recursive: false)
                .Where(path => !OtherTimeRootFiles.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal)))
                .Concat(CurrentContentRoots.SelectMany(root => corpus.EnumerateFiles(root, "*.md")))
                .Where(path => !OtherTimeSegments.Any(segment => $"/{path}".Contains(segment, StringComparison.Ordinal)))
                .Order(StringComparer.Ordinal)
        ];
    }

    /// <summary>Lists the command lines in <paramref name="markdown"/> that start the given program.</summary>
    /// <param name="markdown">The document's text.</param>
    /// <param name="programPattern">A regular expression for the program, such as <c>kyber-weave</c>.</param>
    public static IReadOnlyList<DocumentedCommand> Scan(string markdown, string programPattern)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentException.ThrowIfNullOrWhiteSpace(programPattern);

        Regex start = new(
            $@"(?:^|\||&&|;|\$\(|[$>] |\brun: |\bsudo )\s*(?:[A-Z][A-Z0-9_]*=\S*\s+)*(?:{programPattern})\s+(?<args>.+?)(?=\s(?:\||&&|>|2>|\#)|;|$)",
            RegexOptions.CultureInvariant);
        return
        [
            .. CodeIn(markdown).Where(code => !code.Text.StartsWith('#')).SelectMany(code => start.Matches(code.Text).Select(match => new DocumentedCommand(
                code.Line,
                match.Groups["args"].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
                code.Text)))
        ];
    }

    private static IEnumerable<(int Line, string Text)> CodeIn(string markdown)
    {
        string[] lines = markdown.ReplaceLineEndings("\n").Split('\n');
        string[] prose = [.. lines];
        string? fence = null;
        for (int index = 0; index < lines.Length; index++)
        {
            Match marker = FencePattern().Match(lines[index]);
            if (fence is null)
            {
                if (marker.Success)
                {
                    fence = marker.Groups["fence"].Value;
                    prose[index] = string.Empty;
                }

                continue;
            }

            prose[index] = string.Empty;
            if (marker.Success
                && marker.Groups["fence"].Value.StartsWith(fence, StringComparison.Ordinal)
                && marker.Groups["info"].Value.Trim().Length == 0)
            {
                fence = null;
                continue;
            }

            int first = index;
            string text = lines[index];
            while (text.EndsWith('\\') && index + 1 < lines.Length)
            {
                prose[++index] = string.Empty;
                text = $"{text[..^1]} {lines[index].Trim()}";
            }

            yield return (first + 1, text.Trim());
        }

        string outside = string.Join('\n', prose);
        foreach (Match span in CodeSpanPattern().Matches(outside))
        {
            yield return (
                outside.AsSpan(0, span.Index).Count('\n') + 1,
                string.Join(' ', span.Groups["code"].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        }
    }

    [GeneratedRegex(@"^\s*(?:>\s*)?(?<fence>`{3,}|~{3,})(?<info>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex FencePattern();

    // A code span may wrap over a line end, but never over a blank line.
    [GeneratedRegex(@"(?<!`)(?<ticks>`+)(?!`)(?<code>(?:(?!\n\s*\n).)+?)(?<!`)\k<ticks>(?!`)", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex CodeSpanPattern();
}
