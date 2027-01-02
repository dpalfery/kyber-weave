using System.Globalization;
using System.Text.Json;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>
/// Applies decoded span timing to a normalized record without inventing a duration.
/// </summary>
internal static class CanonIngestTiming
{
    /// <summary>Copies timestamp, duration and status from the decoded span.</summary>
    /// <param name="normalized">Adapter output.</param>
    /// <param name="span">Decoded OTLP span.</param>
    /// <returns>The timed record.</returns>
    public static CanonicalRecord Apply(CanonicalRecord normalized, OtlpSpan span)
    {
        ArgumentNullException.ThrowIfNull(normalized);
        ArgumentNullException.ThrowIfNull(span);

        bool durationMeasured = double.IsFinite(span.DurationMs) && span.DurationMs >= 0;
        Dictionary<string, JsonElement>? measurability = normalized.Measurability is null
            ? null
            : new Dictionary<string, JsonElement>(normalized.Measurability, StringComparer.Ordinal);
        if (!durationMeasured)
        {
            measurability ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            measurability["duration"] = JsonSerializer.SerializeToElement(
                new { availability = "not_measurable", reason = "The source did not report a duration." });
        }

        return normalized with
        {
            Timestamp = span.Timestamp,
            DurationMs = durationMeasured
                ? (long)Math.Round(span.DurationMs, MidpointRounding.AwayFromZero)
                : 0,
            Status = string.Equals(normalized.Status, "error", StringComparison.Ordinal)
                ? "error"
                : span.Status.Code,
            Measurability = measurability,
        };
    }

    /// <summary>True when the timed record has a parseable UTC start.</summary>
    /// <param name="record">Timed adapter record.</param>
    /// <returns>Whether the timestamp parsed.</returns>
    public static bool HasStartTime(CanonicalRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return DateTimeOffset.TryParse(
            record.Timestamp,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal,
            out _);
    }

    /// <summary>True when measurability declares duration not measurable.</summary>
    /// <param name="record">Timed adapter record.</param>
    /// <returns>Whether duration was unreported.</returns>
    public static bool DurationUnmeasured(CanonicalRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Measurability is null
            || !record.Measurability.TryGetValue("duration", out JsonElement element))
        {
            return false;
        }

        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty("availability", out JsonElement availability)
            && availability.ValueKind == JsonValueKind.String
            && string.Equals(availability.GetString(), "not_measurable", StringComparison.Ordinal);
    }
}
