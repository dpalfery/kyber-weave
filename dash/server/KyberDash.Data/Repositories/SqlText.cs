using System.Globalization;
using System.Numerics;
using System.Text;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories.Statements;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>Binds values into store SQL, checks them on the way in and reads them back out of a row.</summary>
internal static class SqlText
{
    internal static string GuardedText(string tableName, string columnName, string? value) =>
        StoreValue.Text(tableName, columnName, value);

    internal static string GuardedNonEmptyText(string tableName, string columnName, string? value) =>
        StoreValue.NonEmptyText(tableName, columnName, value);

    internal static double RequireFiniteReal(string tableName, string columnName, double value) =>
        StoreValue.Finite(tableName, columnName, value);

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

    internal static void AppendOptionalNonEmptyTextChild(
        SqlBatch batch,
        string tableName,
        string keyColumn,
        string keyValue,
        string valueColumn,
        string? value)
    {
        if (value is null)
        {
            return;
        }

        string text = GuardedNonEmptyText(tableName, valueColumn, value);
        string keyParam = batch.Add(keyValue);
        string valueParam = batch.Add(text);
        batch.Append($"INSERT INTO {tableName} ({keyColumn}, {valueColumn}) VALUES ({keyParam}, {valueParam});\n");
    }

    /// <summary>Formats an integer as invariant SQL text.</summary>
    internal static string IntSql(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Binds one value to the query and returns its <c>$pN</c> marker.</summary>
    internal static string Bind(Dictionary<string, object?> parameters, object? value)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        string name = "$p" + parameters.Count.ToString(CultureInfo.InvariantCulture);
        parameters.Add(name, value);
        return name;
    }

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

    internal static void RequirePositiveInt(int value, string tableName, string columnName)
    {
        if (value <= 0)
        {
            throw new DashValidationException(
                StoreErrorCodes.ConstraintViolatedCode,
                $"INTEGER column '{tableName}.{columnName}' must be positive.");
        }
    }

    internal static void RequireNonNegative<T>(T value, string tableName, string columnName)
        where T : INumberBase<T>
    {
        if (T.IsNegative(value))
        {
            throw new DashValidationException(
                StoreErrorCodes.ConstraintViolatedCode,
                $"INTEGER column '{tableName}.{columnName}' cannot be negative.");
        }
    }

    internal static void RequireRangeInt(int value, int min, int max, string tableName, string columnName)
    {
        if (value < min || value > max)
        {
            throw new DashValidationException(
                StoreErrorCodes.ConstraintViolatedCode,
                $"INTEGER column '{tableName}.{columnName}' must be between {IntSql(min)} and {IntSql(max)}.");
        }
    }

    internal static void AppendLimitOffset(
        StringBuilder sql,
        Dictionary<string, object?> parameters,
        int? limit,
        int? offset)
    {
        if (limit.HasValue && offset.HasValue)
        {
            sql.Append(" LIMIT ")
                .Append(Bind(parameters, limit.Value))
                .Append(" OFFSET ")
                .Append(Bind(parameters, offset.Value));
        }
        else if (limit.HasValue)
        {
            sql.Append(" LIMIT ").Append(Bind(parameters, limit.Value));
        }
        else if (offset.HasValue && offset.Value > 0)
        {
            sql.Append(" LIMIT -1 OFFSET ").Append(Bind(parameters, offset.Value));
        }
    }

    internal static Dictionary<string, object?> NewParameters() => new(StringComparer.Ordinal);
}

/// <summary>Accumulates parameterized statements, each binding its values by generated <c>$name</c> marker.</summary>
internal sealed class SqlBatch
{
    private readonly List<SqlStatement> statements = [];
    private readonly Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
    private readonly StringBuilder sql = new();

    /// <summary>Binds one value to the current statement and returns its <c>$name</c> marker.</summary>
    public string Add(object? value)
    {
        string name = "$p" + parameters.Count.ToString(CultureInfo.InvariantCulture);
        parameters.Add(name, value);
        return name;
    }

    /// <summary>Appends SQL text, completing the current statement when the text terminates it.</summary>
    public void Append(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        sql.Append(text);
        if (text.EndsWith(";\n", StringComparison.Ordinal))
        {
            EndStatement();
        }
    }

    /// <summary>Returns the completed statements, ending any trailing unterminated statement.</summary>
    public IReadOnlyList<SqlStatement> ToStatements()
    {
        EndStatement();
        return statements;
    }

    private void EndStatement()
    {
        if (sql.Length == 0)
        {
            return;
        }

        statements.Add(new SqlStatement(sql.ToString(), parameters));
        sql.Clear();
        parameters.Clear();
    }
}
