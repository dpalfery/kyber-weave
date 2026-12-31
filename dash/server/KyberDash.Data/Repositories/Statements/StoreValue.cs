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

    /// <summary>Returns <paramref name="key"/> when it names something or is not given.</summary>
    /// <param name="key">Key to check, or <see langword="null"/> for none.</param>
    /// <returns>The key, unchanged.</returns>
    /// <exception cref="ArgumentException">The key is empty.</exception>
    internal static string? KeyOrNull(string? key) => key is null ? null : Key(key);

    /// <summary>Copies <paramref name="keys"/> when each one names something.</summary>
    /// <param name="keys">Keys to check; an empty list matches nothing.</param>
    /// <returns>The keys, in a list the caller cannot change afterwards.</returns>
    /// <exception cref="ArgumentException">A key is empty.</exception>
    internal static IReadOnlyCollection<string> Keys(IReadOnlyCollection<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        return [.. keys.Select(Key)];
    }

    /// <summary>Returns <paramref name="value"/> when it is one or more.</summary>
    /// <param name="value">Number to check.</param>
    /// <returns>The number, unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The number is below one.</exception>
    internal static int Positive(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
        return value;
    }

    /// <summary>Returns <paramref name="value"/> when it is zero or more.</summary>
    /// <param name="value">Number to check.</param>
    /// <returns>The number, unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The number is negative.</exception>
    internal static int NotNegative(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        return value;
    }

    /// <summary>Returns the value to bind for an optional property.</summary>
    /// <param name="value">Value of the property.</param>
    /// <returns>The value, or SQL <c>NULL</c> when there is none.</returns>
    internal static object OrNull(object? value) => value ?? DBNull.Value;

    /// <summary>
    /// Writes a list as the JSON array that one parameter binds and <c>json_each</c> reads, so the SQL is the
    /// same however many values there are.
    /// </summary>
    /// <param name="values">Values to write.</param>
    /// <returns>JSON array text.</returns>
    internal static string JsonArray(IReadOnlyCollection<string> values) => JsonSerializer.Serialize(values);
}
