using System.Text.Json;

namespace KyberDash.Data.Collector;

/// <summary>Reads telemetry attribute values that are safe to keep as plain text.</summary>
public static class SafeAttributeText
{
    /// <summary>
    /// Returns the first string value among <paramref name="keys"/> that is neither blank nor a JSON
    /// object/array document that must be withheld from plain-text storage.
    /// </summary>
    /// <param name="attributes">Attributes to read, or <see langword="null"/> when the source carried none.</param>
    /// <param name="keys">Attribute names in order of preference.</param>
    /// <returns>The untrimmed value, or <see langword="null"/> when no key holds one.</returns>
    public static string? ReadFirst(
        IReadOnlyDictionary<string, JsonElement>? attributes,
        IReadOnlyList<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (attributes is null)
        {
            return null;
        }

        foreach (string key in keys)
        {
            if (attributes.TryGetValue(key, out JsonElement el) && el.ValueKind == JsonValueKind.String)
            {
                string? text = el.GetString();
                if (!string.IsNullOrWhiteSpace(text) && !JsonDocumentText.IsDocument(text))
                {
                    return text;
                }
            }
        }

        return null;
    }
}
