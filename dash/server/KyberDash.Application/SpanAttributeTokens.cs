using KyberDash.Data.Collector;

namespace KyberDash.Application;

/// <summary>
/// Builds the span-attributes token payload from stored rows. A class with no row stays null.
/// </summary>
internal static class SpanAttributeTokens
{
    /// <summary>
    /// Returns <see langword="null"/> when <paramref name="record"/> stored no token rows;
    /// otherwise a per-class object whose omitted classes are null.
    /// </summary>
    /// <param name="record">The stored content-free record.</param>
    /// <returns>The API token payload, or <see langword="null"/> when nothing was measured.</returns>
    public static object? FromRecord(CollectedRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Tokens.Count == 0)
        {
            return null;
        }

        return new
        {
            freshInput = CountOf(record, TokenClass.Input),
            cacheRead = CountOf(record, TokenClass.CacheRead),
            cacheCreation = CountOf(record, TokenClass.CacheWrite),
            output = CountOf(record, TokenClass.Output),
            reportedInput = record.ReportedInputTokens,
            reportedOutput = record.ReportedOutputTokens,
            reasoning = CountOf(record, TokenClass.Reasoning),
        };
    }

    private static long? CountOf(CollectedRecord record, TokenClass tokenClass)
    {
        foreach (CollectedTokenCount tokenCount in record.Tokens)
        {
            if (tokenCount.TokenClass == tokenClass)
            {
                return tokenCount.Count;
            }
        }

        return null;
    }
}
