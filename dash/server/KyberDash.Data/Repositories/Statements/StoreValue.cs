using System.Text.Json;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>
/// Checks the values given to a store statement. A value that is not valid is refused, never rewritten: a bound
/// value cannot change the SQL, whatever characters it holds.
/// </summary>
internal static class StoreValue
{
    /// <summary>Returns <paramref name="key"/> when it names something.</summary>
    /// <param name="key">Key to check.</param>
    /// <returns>The key, unchanged.</returns>
    /// <exception cref="ArgumentException">The key is empty.</exception>
    internal static string Key(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return key;
    }

    /// <summary>Returns <paramref name="keys"/> when each one names something.</summary>
    /// <param name="keys">Keys to check; an empty list matches nothing.</param>
    /// <returns>The keys, unchanged.</returns>
    /// <exception cref="ArgumentException">A key is empty.</exception>
    internal static IReadOnlyCollection<string> Keys(IReadOnlyCollection<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        foreach (string key in keys)
        {
            Key(key);
        }

        return keys;
    }

    /// <summary>
    /// Writes a list as the JSON array that one parameter binds and <c>json_each</c> reads, so the SQL is the
    /// same however many values there are.
    /// </summary>
    /// <param name="values">Values to write.</param>
    /// <returns>JSON array text.</returns>
    internal static string JsonArray(IReadOnlyCollection<string> values) => JsonSerializer.Serialize(values);
}
