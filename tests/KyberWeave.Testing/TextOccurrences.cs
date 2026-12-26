namespace KyberWeave.Tests;

/// <summary>Counts how often a text appears, for assertions that something was written once and not twice.</summary>
internal static class TextOccurrences
{
    /// <summary>Counts the non-overlapping, case-sensitive occurrences of a search text.</summary>
    /// <param name="value">The text searched.</param>
    /// <param name="search">The text looked for.</param>
    /// <returns>The number of occurrences.</returns>
    internal static int Count(string value, string search)
    {
        int count = 0;
        int index = 0;
        while ((index = value.IndexOf(search, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += search.Length;
        }

        return count;
    }
}
