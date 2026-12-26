using System.Text;
using System.Text.RegularExpressions;

namespace KyberWeave.Core.Squad.Rendering;

/// <summary>
/// Rewrites an owner's authored Markdown links to its declared resources, for the targets
/// whose deployed layout or anchoring means the authored relative link does not resolve.
/// </summary>
/// <remarks>
/// Driven by the declared resource closure rather than a pattern over prose: only a Markdown
/// link target that exactly equals a declared resource's relative path is rewritten, so a body
/// that merely names a file in text, and a link to anything outside the closure, are untouched.
/// The target-specific part is a mapping function from the authored path to the emitted path;
/// the closure test, the <c>#fragment</c>/<c>?query</c> handling, and the CommonMark
/// angle-bracket form for a mapped target containing whitespace or parentheses are shared, so
/// each target opts in without duplicating the regex or the closure logic (ADR 0021
/// introduced this for ZCode; Copilot global scope is the second user). An authored link may
/// carry a title (<c>[x](path "t")</c>) or an angle-bracketed destination
/// (<c>[x](&lt;path&gt;)</c>); both are matched and the title (double-quoted, single-quoted or
/// parenthesized) is preserved. Fenced code blocks and inline code spans are left untouched, so
/// an example link shown in a code sample is not turned into a machine path. Indented code
/// blocks are not recognised.
/// </remarks>
public static class SquadResourceLinkRewriter
{
    /// <summary>
    /// A Markdown inline link or image whose target is captured for resource-link rewriting.
    /// Matching the link syntax rather than the bare path keeps the rewrite from touching
    /// prose that merely mentions a filename.
    /// </summary>
    private static readonly Regex MarkdownLinkTarget = new(
        @"(?<prefix>\]\()(?:<(?<angle>[^<>\r\n]+)>|(?<target>[^)\s]+))(?<title>[ \t]+(?:""[^""\r\n]*""|'[^'\r\n]*'|\([^()\r\n]*\)))?(?<suffix>\))",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));

    /// <summary>
    /// A Markdown reference-style link definition (<c>[label]: target "title"</c>, including a
    /// destination placed on the following line per CommonMark) whose destination is captured for
    /// resource-link rewriting.
    /// </summary>
    private static readonly Regex MarkdownReferenceDefinition = new(
        @"(?<prefix>^[ ]{0,3}\[[^\]\r\n]+\]:(?:[ \t]*\r?\n[ \t]*|[ \t]*))(?:<(?<angle>[^<>\r\n]+)>|(?<target>\S+))(?<title>[ \t]+(?:""[^""\r\n]*""|'[^'\r\n]*'|\([^()\r\n]*\)))?(?<suffix>[ \t]*$)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline,
        TimeSpan.FromSeconds(2));

    /// <summary>
    /// A span whose content is skipped: a fenced code block (backtick or tilde fence) or an inline
    /// code span, so an example link shown as code is not turned into a machine path.
    /// </summary>
    private static readonly Regex ProtectedSpan = new(
        @"^[ ]{0,3}(?<fence>`{3,}|~{3,})[^\r\n]*\r?\n(?:.*?\r?\n)??[ ]{0,3}\k<fence>[`~]*[ \t]*(?:\r?\n|\z)"
        + @"|(?<!`)(?<ticks>`+)(?!`)(?:(?!\k<ticks>)[^\r\n])+?(?<!`)\k<ticks>(?!`)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Singleline,
        TimeSpan.FromSeconds(2));

    /// <summary>
    /// Rewrites every link in <paramref name="body"/> whose path equals a declared resource
    /// path, replacing the path with <paramref name="mapPath"/> of the authored path.
    /// </summary>
    /// <param name="body">The authored instruction body.</param>
    /// <param name="resourcePaths">The declared resource relative paths (the closure).</param>
    /// <param name="mapPath">Maps the authored path part, fragment and query excluded, to the emitted path.</param>
    /// <param name="changed">True when at least one link was rewritten.</param>
    /// <returns>The body with in-closure links rewritten.</returns>
    public static string Rewrite(
        string body,
        IReadOnlySet<string> resourcePaths,
        Func<string, string> mapPath,
        out bool changed)
    {
        ArgumentNullException.ThrowIfNull(body);
        bool anyChanged = false;
        StringBuilder output = new System.Text.StringBuilder(body.Length);
        int position = 0;
        foreach (Match span in ProtectedSpan.Matches(body))
        {
            output.Append(RewriteSegment(body[position..span.Index]));
            output.Append(span.Value);
            position = span.Index + span.Length;
        }

        output.Append(RewriteSegment(body[position..]));
        string rewritten = output.ToString();

        string RewriteMatch(Match match)
        {
            string target = match.Groups["angle"].Success
                ? match.Groups["angle"].Value
                : match.Groups["target"].Value;
            int suffixIndex = target.IndexOfAny(['#', '?']);
            string pathPart = suffixIndex < 0 ? target : target[..suffixIndex];
            string linkSuffix = suffixIndex < 0 ? string.Empty : target[suffixIndex..];
            string lookupPath = NormalizeRelativePath(Uri.UnescapeDataString(pathPart));
            if (lookupPath.Length == 0 || !resourcePaths.Contains(lookupPath))
            {
                return match.Value;
            }

            anyChanged = true;
            string emittedPath = NormalizeRelativePath(pathPart);
            if (emittedPath.Length == 0)
            {
                emittedPath = lookupPath;
            }

            string newTarget = mapPath(emittedPath) + linkSuffix;
            if (newTarget.Any(char.IsWhiteSpace) || newTarget.Contains('(', StringComparison.Ordinal) || newTarget.Contains(')', StringComparison.Ordinal))
            {
                newTarget = $"<{newTarget}>";
            }

            return $"{match.Groups["prefix"].Value}{newTarget}{match.Groups["title"].Value}{match.Groups["suffix"].Value}";
        }

        string RewriteSegment(string segment)
        {
            string afterInline = MarkdownLinkTarget.Replace(segment, RewriteMatch);
            return MarkdownReferenceDefinition.Replace(afterInline, RewriteMatch);
        }

        changed = anyChanged;
        return rewritten;
    }

    private static string NormalizeRelativePath(string pathPart)
    {
        if (string.IsNullOrEmpty(pathPart)
            || pathPart.StartsWith('/')
            || pathPart.StartsWith('\\')
            || pathPart.Contains("://", StringComparison.Ordinal))
        {
            return string.Empty;
        }

        string[] segments = pathPart.Replace('\\', '/').Split('/');
        List<string> resolved = new(segments.Length);
        foreach (string segment in segments)
        {
            if (segment.Length == 0 || string.Equals(segment, ".", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(segment, "..", StringComparison.Ordinal))
            {
                if (resolved.Count == 0)
                {
                    return string.Empty;
                }

                resolved.RemoveAt(resolved.Count - 1);
                continue;
            }

            resolved.Add(segment);
        }

        return string.Join('/', resolved);
    }
}
