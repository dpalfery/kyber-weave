using System.Globalization;

namespace KyberDash.Data.Repositories;

/// <summary>The text form a relational store keeps a timestamp in.</summary>
internal static class StoredTimestamp
{
    /// <summary>Formats a timestamp as the round-trip ISO-8601 UTC text the store writes.</summary>
    internal static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
