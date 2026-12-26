using System.Text.RegularExpressions;

namespace KyberWeave.Core.Arbiter;

/// <summary>Reads a hook group's <c>matcher</c> the way the harness does: a regular expression over the tool name.</summary>
internal static class HookMatcher
{
    // A matcher is a .NET regex in this check. A pattern that stalls must not stall the dispatch.
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>Whether the matcher selects the tool. An absent matcher selects every tool.</summary>
    /// <param name="matcher">The group's matcher, or null when it has none.</param>
    /// <param name="toolName">The tool name.</param>
    internal static bool Matches(string? matcher, string toolName)
    {
        try
        {
            return Regex.IsMatch(toolName, matcher ?? string.Empty, RegexOptions.CultureInvariant, MatchTimeout);
        }
        catch (ArgumentException)
        {
            // A matcher that does not compile matches nothing.
            return false;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
