using System.Globalization;

namespace KyberDash.Domain;

/// <summary>Decides which span times a source reported are usable measurements.</summary>
public static class SpanTiming
{
    /// <summary>
    /// Parses a reported UTC start. The Unix epoch is what an unset protobuf start renders as, so it
    /// counts as missing.
    /// </summary>
    /// <param name="timestamp">Reported ISO-8601 start.</param>
    /// <param name="startedAt">The UTC start when this method returns <see langword="true"/>.</param>
    /// <returns>Whether the source reported a usable start.</returns>
    public static bool TryParseStart(string? timestamp, out DateTimeOffset startedAt)
    {
        if (DateTimeOffset.TryParse(
                timestamp,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal,
                out DateTimeOffset parsed)
            && parsed > DateTimeOffset.UnixEpoch)
        {
            startedAt = parsed.ToUniversalTime();
            return true;
        }

        startedAt = DateTimeOffset.UnixEpoch;
        return false;
    }

    /// <summary>Rounds a reported duration to whole milliseconds.</summary>
    /// <param name="startedAt">UTC start of the span.</param>
    /// <param name="durationMs">Reported duration in milliseconds.</param>
    /// <returns>
    /// The duration, or <see langword="null"/> when it is not finite, is negative, or ends after the
    /// last date the calendar holds.
    /// </returns>
    public static long? MeasureDurationMs(DateTimeOffset startedAt, double durationMs)
    {
        double rounded = Math.Round(durationMs, MidpointRounding.AwayFromZero);
        long longestMs = (DateTimeOffset.MaxValue.UtcTicks - startedAt.UtcTicks) / TimeSpan.TicksPerMillisecond;
        return double.IsFinite(durationMs) && durationMs >= 0 && rounded <= longestMs
            ? (long)rounded
            : null;
    }
}
