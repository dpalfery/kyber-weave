using System.Text.Json;
using System.Text.RegularExpressions;

namespace KyberDash.Domain;

/// <summary>The largest input one service accepts for one model.</summary>
/// <param name="ListKey">Name of the row in the public list.</param>
/// <param name="Service">Service the row is for, as the list names it.</param>
/// <param name="MaxInputTokens">Largest input, in tokens.</param>
public record ModelWindowEntry(string ListKey, string Service, int MaxInputTokens);

/// <summary>
/// Reads the public model list LiteLLM publishes. The copy that ships with KyberDash has the same format, cut down
/// to the two fields read here, so both pass the same checks.
/// </summary>
public static partial class ModelWindowList
{
    /// <summary>Name the list has as one unit of refresh.</summary>
    public const string Name = "litellm";

    /// <summary>
    /// Fewest usable rows a real list has. The list held more than 5,000 in January 2027; a document with far fewer
    /// is broken, and must not replace a good list.
    /// </summary>
    public const int MinimumEntries = 1_000;

    /// <summary>
    /// Most usable rows a real list has, about nine times what it held in January 2027. Storing far more would keep the
    /// store busy for minutes.
    /// </summary>
    public const int MaximumEntries = 50_000;

    /// <summary>
    /// Largest size taken from a row. The largest one listed was 10,485,760 in January 2027; a size above this is a
    /// mistake in the list, and would make every session look empty.
    /// </summary>
    public const int LargestWindow = 100_000_000;

    private const int LongestName = 200;

    /// <summary>Reads the usable rows of a list, in its order.</summary>
    /// <param name="utf8Json">The document.</param>
    /// <returns>The rows, or <see langword="null"/> when the document is not a usable list.</returns>
    public static IReadOnlyList<ModelWindowEntry>? Parse(ReadOnlyMemory<byte> utf8Json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(utf8Json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            OrderedDictionary<string, ModelWindowEntry> entries = new(StringComparer.Ordinal);
            foreach (JsonProperty row in document.RootElement.EnumerateObject())
            {
                if (ReadRow(row) is { } entry)
                    entries[entry.ListKey] = entry;
            }

            return entries.Count is < MinimumEntries or > MaximumEntries ? null : [.. entries.Values];
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ModelWindowEntry? ReadRow(JsonProperty row)
    {
        if (row.Value.ValueKind != JsonValueKind.Object
            || !row.Value.TryGetProperty("max_input_tokens", out JsonElement size)
            || size.ValueKind != JsonValueKind.Number
            || !size.TryGetInt32(out int tokens)
            || tokens is <= 0 or > LargestWindow
            || !row.Value.TryGetProperty("litellm_provider", out JsonElement provider)
            || provider.ValueKind != JsonValueKind.String
            || provider.GetString() is not { } service
            || !IsPlainName(service)
            || !IsPlainName(row.Name))
        {
            return null;
        }

        return new ModelWindowEntry(row.Name, service, tokens);
    }

    private static bool IsPlainName(string name) => name.Length <= LongestName && PlainNameRegex().IsMatch(name);

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._:/@+ \-]*\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PlainNameRegex();
}
