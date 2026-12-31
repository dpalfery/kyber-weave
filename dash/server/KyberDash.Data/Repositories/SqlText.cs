using System.Globalization;
using KyberDash.Core.Exceptions;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>Reads values out of a row, and checks pairs of values that belong together.</summary>
internal static class SqlText
{
    internal static void RequireMatchedPair(
        bool hasFirst,
        bool hasSecond,
        string tableName,
        string firstColumn,
        string secondColumn)
    {
        if (hasFirst != hasSecond)
        {
            throw new DashValidationException(
                StoreErrorCodes.ConstraintViolatedCode,
                $"Table '{tableName}' requires both '{firstColumn}' and '{secondColumn}' when either is present.");
        }
    }

    /// <summary>Formats an integer the same way in every culture.</summary>
    internal static string IntSql(int value) => value.ToString(CultureInfo.InvariantCulture);

    internal static int ParseInt32Required(string cell, string columnName)
    {
        if (int.TryParse(cell, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            return value;
        }

        throw new StoredDataException($"Invalid 32-bit integer value '{cell}' for '{columnName}'.");
    }

    internal static bool ParseBoolFlag(string cell, string columnName) => cell switch
    {
        "0" => false,
        "1" => true,
        _ => throw new StoredDataException($"Invalid boolean flag '{cell}' for '{columnName}'."),
    };

    /// <summary>Reads a stored yes/no value. Anything but 0 or 1 is corrupt data and is refused.</summary>
    internal static bool ReadFlag(SqliteDataReader reader, string tableName, string columnName) =>
        reader.GetValue(reader.GetOrdinal(columnName)) switch
        {
            0L => false,
            1L => true,
            object value => throw new StoredDataException(
                $"Invalid boolean flag '{Convert.ToString(value, CultureInfo.InvariantCulture)}' in {tableName}.{columnName}."),
        };

    /// <summary>Reads a stored yes/no value that can be missing. See <see cref="ReadFlag"/>.</summary>
    internal static bool? ReadNullableFlag(SqliteDataReader reader, string tableName, string columnName) =>
        reader.IsDBNull(reader.GetOrdinal(columnName)) ? null : ReadFlag(reader, tableName, columnName);

    internal static string? ReadNullableString(SqliteDataReader reader, string columnName)
    {
        int ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    internal static long? ReadNullableInt64(SqliteDataReader reader, string columnName)
    {
        int ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
    }

    internal static double? ReadNullableDouble(SqliteDataReader reader, string columnName)
    {
        int ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);
    }

    internal static DateTimeOffset ParseTimestampRequired(string text, string columnName)
    {
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed))
        {
            return parsed.ToUniversalTime();
        }

        throw new StoredDataException($"Invalid ISO-8601 timestamp '{text}' for '{columnName}'.");
    }

    internal static List<T> GetOrCreateList<TKey, T>(Dictionary<TKey, List<T>> map, TKey key)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out List<T>? list))
        {
            list = [];
            map[key] = list;
        }

        return list;
    }

    /// <summary>Groups rows by their key, each group in the order of the rows.</summary>
    /// <typeparam name="TKey">What the rows are grouped by.</typeparam>
    /// <typeparam name="TValue">What a row holds.</typeparam>
    /// <param name="rows">Rows to group.</param>
    /// <returns>The values by key.</returns>
    internal static Dictionary<TKey, List<TValue>> Group<TKey, TValue>(IEnumerable<(TKey Key, TValue Value)> rows)
        where TKey : notnull
    {
        Dictionary<TKey, List<TValue>> groups = [];
        foreach ((TKey key, TValue value) in rows)
        {
            GetOrCreateList(groups, key).Add(value);
        }

        return groups;
    }

    internal static string CellText(SqliteDataReader reader, string columnName) =>
        Convert.ToString(reader.GetValue(reader.GetOrdinal(columnName)), CultureInfo.InvariantCulture)
        ?? string.Empty;
}
