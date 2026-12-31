using System.Globalization;
using System.Numerics;
using System.Text.Json;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;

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

    /// <summary>Returns <paramref name="value"/> when a text column may hold it.</summary>
    /// <param name="tableName">Table the column belongs to, for the message.</param>
    /// <param name="columnName">Column that will hold the value, for the message.</param>
    /// <param name="value">Text to check.</param>
    /// <returns>The text, unchanged.</returns>
    /// <exception cref="DashValidationException">The text is missing, or is a JSON object or array.</exception>
    internal static string Text(string tableName, string columnName, string? value)
    {
        if (value is null)
        {
            throw new DashValidationException(
                StoreErrorCodes.ConstraintViolatedCode,
                $"Required TEXT column '{tableName}.{columnName}' cannot be null.");
        }

        if (JsonDocumentText.IsDocument(value))
        {
            throw new DashValidationException(
                StoreErrorCodes.JsonTextRefusedCode,
                $"Refused JSON object or array text in '{tableName}.{columnName}'.");
        }

        return value;
    }

    /// <summary>Returns <paramref name="value"/> when a text column that may not be empty may hold it.</summary>
    /// <param name="tableName">Table the column belongs to, for the message.</param>
    /// <param name="columnName">Column that will hold the value, for the message.</param>
    /// <param name="value">Text to check.</param>
    /// <returns>The text, unchanged.</returns>
    /// <exception cref="DashValidationException">The text is missing, empty, or a JSON object or array.</exception>
    internal static string NonEmptyText(string tableName, string columnName, string? value)
    {
        string text = Text(tableName, columnName, value);
        if (text.Length == 0)
        {
            throw new DashValidationException(
                StoreErrorCodes.ConstraintViolatedCode,
                $"Non-empty TEXT column '{tableName}.{columnName}' cannot be empty.");
        }

        return text;
    }

    /// <summary>Returns <paramref name="value"/> when it is a finite number.</summary>
    /// <param name="tableName">Table the column belongs to, for the message.</param>
    /// <param name="columnName">Column that will hold the value, for the message.</param>
    /// <param name="value">Number to check.</param>
    /// <returns>The number, unchanged.</returns>
    /// <exception cref="DashValidationException">The number is infinite or not a number.</exception>
    internal static double Finite(string tableName, string columnName, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            throw new DashValidationException(
                StoreErrorCodes.ConstraintViolatedCode,
                $"REAL column '{tableName}.{columnName}' must be finite.");
        }

        return value;
    }

    /// <summary>Returns <paramref name="value"/> when it belongs to its closed set.</summary>
    /// <param name="value">Value to check.</param>
    /// <param name="storedWord">Gives the word the store keeps for a value, and refuses a value without one.</param>
    /// <typeparam name="T">The closed set.</typeparam>
    /// <returns>The value, unchanged.</returns>
    /// <exception cref="DashValidationException">The set does not hold the value.</exception>
    internal static T InSet<T>(T value, Func<T, string> storedWord)
        where T : struct, Enum
    {
        _ = storedWord(value);
        return value;
    }

    /// <summary>Returns <paramref name="value"/> when it is one or more.</summary>
    /// <param name="tableName">Table the column belongs to, for the message.</param>
    /// <param name="columnName">Column that will hold the value, for the message.</param>
    /// <param name="value">Number to check.</param>
    /// <returns>The number, unchanged.</returns>
    /// <exception cref="DashValidationException">The number is below one.</exception>
    internal static int PositiveInteger(string tableName, string columnName, int value) =>
        value > 0 ? value : throw OutOfRange(tableName, columnName, "must be positive");

    /// <summary>Returns <paramref name="value"/> when it is zero or more.</summary>
    /// <typeparam name="T">Type of the number.</typeparam>
    /// <param name="tableName">Table the column belongs to, for the message.</param>
    /// <param name="columnName">Column that will hold the value, for the message.</param>
    /// <param name="value">Number to check.</param>
    /// <returns>The number, unchanged.</returns>
    /// <exception cref="DashValidationException">The number is negative.</exception>
    internal static T NonNegativeInteger<T>(string tableName, string columnName, T value)
        where T : IBinaryInteger<T> =>
        T.IsNegative(value) ? throw OutOfRange(tableName, columnName, "cannot be negative") : value;

    /// <summary>Returns <paramref name="value"/> when it lies in a range.</summary>
    /// <param name="tableName">Table the column belongs to, for the message.</param>
    /// <param name="columnName">Column that will hold the value, for the message.</param>
    /// <param name="value">Number to check.</param>
    /// <param name="min">Lowest number allowed.</param>
    /// <param name="max">Highest number allowed.</param>
    /// <returns>The number, unchanged.</returns>
    /// <exception cref="DashValidationException">The number is outside the range.</exception>
    internal static int IntegerInRange(string tableName, string columnName, int value, int min, int max) =>
        value >= min && value <= max
            ? value
            : throw OutOfRange(tableName, columnName, string.Create(CultureInfo.InvariantCulture, $"must be between {min} and {max}"));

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

    private static DashValidationException OutOfRange(string tableName, string columnName, string rule) =>
        new(StoreErrorCodes.ConstraintViolatedCode, $"INTEGER column '{tableName}.{columnName}' {rule}.");
}
