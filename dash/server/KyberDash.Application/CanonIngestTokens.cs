using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>
/// Writes token rows for the live adapter ingest path from the adapter's measured classes.
/// </summary>
internal static class CanonIngestTokens
{
    /// <summary>Appends a row for each class the adapter marked measured.</summary>
    /// <param name="record">Normalized adapter record.</param>
    /// <param name="tokens">Destination token rows.</param>
    public static void AppendParsedRows(CanonicalRecord record, List<CollectedTokenCount> tokens)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(tokens);

        if (InputParsed(record))
        {
            tokens.Add(new CollectedTokenCount(TokenClass.Input, record.Tokens.FreshInput));
        }

        if (CanonAdapters.IsTokenClassMeasured(record.Measurability, "cache_read"))
        {
            tokens.Add(new CollectedTokenCount(TokenClass.CacheRead, record.Tokens.CacheRead));
        }

        if (CanonAdapters.IsTokenClassMeasured(record.Measurability, "cache_creation"))
        {
            tokens.Add(new CollectedTokenCount(TokenClass.CacheWrite, record.Tokens.CacheCreation));
        }

        if (OutputParsed(record))
        {
            tokens.Add(new CollectedTokenCount(TokenClass.Output, record.Tokens.Output));
        }

        if (CanonAdapters.IsTokenClassMeasured(record.Measurability, "reasoning")
            && record.Tokens.Reasoning is long reasoning)
        {
            tokens.Add(new CollectedTokenCount(TokenClass.Reasoning, reasoning));
        }
    }

    /// <summary>True when the adapter marked input measured.</summary>
    /// <param name="record">Normalized adapter record.</param>
    /// <returns>Whether input was measured.</returns>
    public static bool InputParsed(CanonicalRecord record) =>
        CanonAdapters.IsTokenClassMeasured(record.Measurability, "input");

    /// <summary>True when the adapter marked output measured.</summary>
    /// <param name="record">Normalized adapter record.</param>
    /// <returns>Whether output was measured.</returns>
    public static bool OutputParsed(CanonicalRecord record) =>
        CanonAdapters.IsTokenClassMeasured(record.Measurability, "output");
}
