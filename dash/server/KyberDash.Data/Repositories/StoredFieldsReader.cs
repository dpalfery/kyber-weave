using System.Globalization;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Domain.Schema;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>Shows a session's rows as the store keeps them, for every table of the schema.</summary>
internal sealed class StoredFieldsReader : IStoredFieldsReader
{
    private readonly IStoreDatabase database;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    public StoredFieldsReader(IStoreDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        this.database = database;
    }

    private static string? BuildStoredFieldsScopeWhere(TableDefinition table, string sessionExpr)
    {
        string tableName = table.Name;
        if (string.Equals(tableName, "harness", StringComparison.Ordinal) ||
            tableName.StartsWith("harness_rollup", StringComparison.Ordinal))
        {
            return $"harness_id IN (SELECT harness_id FROM session WHERE session_id = {sessionExpr} UNION SELECT r.harness_id FROM record r JOIN record_session_link rsl ON rsl.span_id = r.span_id WHERE rsl.session_key = {sessionExpr})";
        }

        if (string.Equals(tableName, "source", StringComparison.Ordinal))
        {
            return $"source_id IN (SELECT DISTINCT r.source_id FROM record r JOIN record_session_link rsl ON rsl.span_id = r.span_id WHERE rsl.session_key = {sessionExpr})";
        }

        if (string.Equals(tableName, "session", StringComparison.Ordinal) ||
            tableName.StartsWith("session_", StringComparison.Ordinal))
        {
            return table.Columns.Any(static c => string.Equals(c.Name, "session_id", StringComparison.Ordinal))
                ? $"session_id = {sessionExpr}"
                : null;
        }

        if (tableName.StartsWith("run", StringComparison.Ordinal))
        {
            return $"run_id IN (SELECT DISTINCT e.run_id FROM execution e JOIN execution_session es ON es.execution_id = e.execution_id WHERE es.session_id = {sessionExpr})";
        }

        if (tableName.StartsWith("execution", StringComparison.Ordinal))
        {
            return $"execution_id IN (SELECT execution_id FROM execution_session WHERE session_id = {sessionExpr})";
        }

        if (tableName.StartsWith("finding", StringComparison.Ordinal))
        {
            return $"finding_id IN (SELECT finding_id FROM finding_session WHERE session_id = {sessionExpr})";
        }

        if (tableName.StartsWith("prediction", StringComparison.Ordinal))
        {
            return $"prediction_id IN (SELECT p.prediction_id FROM prediction p WHERE p.finding_id IN (SELECT finding_id FROM finding_session WHERE session_id = {sessionExpr}) OR p.run_id IN (SELECT e.run_id FROM execution e JOIN execution_session es ON es.execution_id = e.execution_id WHERE es.session_id = {sessionExpr}))";
        }

        if (tableName.StartsWith("ingest_problem", StringComparison.Ordinal))
        {
            return $"problem_id IN (SELECT problem_id FROM ingest_problem_session WHERE session_id = {sessionExpr})";
        }

        if (string.Equals(tableName, "projection_dirty_session", StringComparison.Ordinal))
        {
            return $"session_id = {sessionExpr}";
        }

        if (table.Columns.Any(static c => string.Equals(c.Name, "span_id", StringComparison.Ordinal)))
        {
            return $"span_id IN (SELECT span_id FROM record_session_link WHERE session_key = {sessionExpr})";
        }

        return null;
    }

    /// <summary>Reads one row, in catalog column order, from the raw column values.</summary>
    private static StoredFieldRow ReadStoredFieldRow(SqliteDataReader reader, TableDefinition table)
    {
        List<StoredFieldCell> cells = new(table.Columns.Count);
        for (int colIndex = 0; colIndex < table.Columns.Count; colIndex++)
        {
            cells.Add(ReadStoredFieldCell(reader, table.Columns[colIndex]));
        }

        return new StoredFieldRow(cells);
    }

    private static StoredFieldCell ReadStoredFieldCell(SqliteDataReader reader, ColumnDefinition column)
    {
        int ordinal = reader.GetOrdinal(column.Name);
        if (reader.IsDBNull(ordinal))
        {
            return new StoredFieldCell(column.Name, column.Type);
        }

        object value = reader.GetValue(ordinal);
        string site = column.Name;
        return column.Type switch
        {
            SqliteColumnType.SqliteText => value is string text
                ? new StoredFieldCell(column.Name, column.Type, TextValue: text)
                : throw new StoredDataException($"Unexpected SQLite storage type for text column '{site}'."),
            SqliteColumnType.SqliteInteger => value is long integer
                ? new StoredFieldCell(column.Name, column.Type, IntegerValue: integer)
                : throw new StoredDataException($"Unexpected SQLite storage type for integer column '{site}'."),
            SqliteColumnType.SqliteReal => value switch
            {
                long integer => new StoredFieldCell(column.Name, column.Type, RealValue: integer),
                double real => new StoredFieldCell(column.Name, column.Type, RealValue: real),
                _ => throw new StoredDataException($"Unexpected SQLite storage type for real column '{site}'."),
            },
            _ => throw new StoredDataException($"Unsupported column type '{column.Type}' on '{site}'."),
        };
    }

    /// <summary>
    /// The key columns each table's missing-parent-key computation reads: a qualifying child (one
    /// foreign key whose columns are its primary key) reads its own key columns, and the parent
    /// such a child references reads the referenced columns. Every other column stays unread.
    /// </summary>
    private static Dictionary<string, List<ColumnDefinition>> StoredFieldsKeyColumns(IReadOnlyList<TableDefinition> tables)
    {
        Dictionary<string, HashSet<string>> keyNamesByTable = new(tables.Count, StringComparer.Ordinal);
        foreach (TableDefinition table in tables)
        {
            keyNamesByTable[table.Name] = new HashSet<string>(StringComparer.Ordinal);
        }

        foreach (TableDefinition child in tables)
        {
            if (child.ForeignKeys.Count != 1 ||
                !child.ForeignKeys[0].Columns.SequenceEqual(child.PrimaryKeyColumns, StringComparer.Ordinal))
            {
                continue;
            }

            ForeignKeyDefinition foreignKey = child.ForeignKeys[0];
            HashSet<string> childKeys = keyNamesByTable[child.Name];
            foreach (string column in foreignKey.Columns)
            {
                childKeys.Add(column);
            }

            HashSet<string> parentKeys = keyNamesByTable[RelationalSchemaCatalog.GetTable(foreignKey.ReferencedTable).Name];
            foreach (string column in foreignKey.ReferencedColumns)
            {
                parentKeys.Add(column);
            }
        }

        Dictionary<string, List<ColumnDefinition>> keyColumnsByTable = new(tables.Count, StringComparer.Ordinal);
        foreach (TableDefinition table in tables)
        {
            keyColumnsByTable[table.Name] =
                [.. table.Columns.Where(column => keyNamesByTable[table.Name].Contains(column.Name))];
        }

        return keyColumnsByTable;
    }

    private static List<string> ComputeStoredFieldsMissingParentKeys(
        TableDefinition table,
        List<StoredFieldRow> childRows,
        IReadOnlyDictionary<string, List<StoredFieldRow>> rowsByTable)
    {
        if (table.ForeignKeys.Count != 1)
        {
            return [];
        }

        ForeignKeyDefinition fk = table.ForeignKeys[0];
        if (!fk.Columns.SequenceEqual(table.PrimaryKeyColumns, StringComparer.Ordinal))
        {
            return [];
        }

        if (!rowsByTable.TryGetValue(fk.ReferencedTable, out List<StoredFieldRow>? parentRows) || parentRows.Count == 0)
        {
            return [];
        }

        TableDefinition parentTable = RelationalSchemaCatalog.GetTable(fk.ReferencedTable);
        int[] childKeyIndices = ResolveColumnIndices(table, fk.Columns);
        int[] parentKeyIndices = ResolveColumnIndices(parentTable, fk.ReferencedColumns);

        HashSet<string> presentChildKeys = new(StringComparer.Ordinal);
        foreach (StoredFieldRow childRow in childRows)
        {
            _ = presentChildKeys.Add(FormatStoredRowKey(childRow, childKeyIndices));
        }

        List<string> missing = [];
        foreach (StoredFieldRow parentRow in parentRows)
        {
            string key = FormatStoredRowKey(parentRow, parentKeyIndices);
            if (!presentChildKeys.Contains(key))
            {
                missing.Add(key);
            }
        }

        return missing;
    }

    private static int[] ResolveColumnIndices(TableDefinition table, IReadOnlyList<string> columnNames)
    {
        int[] indices = new int[columnNames.Count];
        for (int index = 0; index < columnNames.Count; index++)
        {
            string target = columnNames[index];
            int found = -1;
            for (int colIndex = 0; colIndex < table.Columns.Count; colIndex++)
            {
                if (string.Equals(table.Columns[colIndex].Name, target, StringComparison.Ordinal))
                {
                    found = colIndex;
                    break;
                }
            }

            if (found < 0)
            {
                throw new StoredDataException($"Column '{target}' not found on table '{table.Name}'.");
            }

            indices[index] = found;
        }

        return indices;
    }

    private static string FormatStoredRowKey(StoredFieldRow row, int[] keyIndices)
    {
        if (keyIndices.Length == 1)
        {
            return FormatStoredCellValue(row.Cells[keyIndices[0]]);
        }

        string[] parts = new string[keyIndices.Length];
        for (int index = 0; index < keyIndices.Length; index++)
        {
            parts[index] = FormatStoredCellValue(row.Cells[keyIndices[index]]);
        }

        return string.Join(":", parts);
    }

    private static string FormatStoredCellValue(StoredFieldCell cell) => cell.ColumnType switch
    {
        SqliteColumnType.SqliteText => cell.TextValue ?? string.Empty,
        SqliteColumnType.SqliteInteger => cell.IntegerValue.HasValue
            ? cell.IntegerValue.Value.ToString(CultureInfo.InvariantCulture)
            : string.Empty,
        SqliteColumnType.SqliteReal => cell.RealValue.HasValue
            ? cell.RealValue.Value.ToString(CultureInfo.InvariantCulture)
            : string.Empty,
        _ => string.Empty,
    };

    /// <inheritdoc />
    public StoredFieldsInventoryView StoredFieldsInventory(string sessionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string sessionMarker = SqlText.Bind(parameters, sessionKey);
        IReadOnlyList<TableDefinition> tables = RelationalSchemaCatalog.Tables;

        // The inventory's missing-parent-key computation reads key columns alone: a qualifying
        // child's own key columns and the parent keys such children reference. Key columns are
        // identifiers, so the inventory never reads a row value (decision D15).
        Dictionary<string, List<ColumnDefinition>> keyColumnsByTable = StoredFieldsKeyColumns(tables);
        Dictionary<string, int[]> keyCellIndicesByTable = new(tables.Count, StringComparer.Ordinal);
        foreach (TableDefinition table in tables)
        {
            keyCellIndicesByTable[table.Name] =
                ResolveColumnIndices(table, [.. keyColumnsByTable[table.Name].Select(static c => c.Name)]);
        }

        long[] counts = new long[tables.Count];
        Dictionary<string, List<StoredFieldRow>> keyRowsByTable = new(tables.Count, StringComparer.Ordinal);
        foreach (TableDefinition table in tables)
        {
            keyRowsByTable[table.Name] = [];
        }

        for (int tableIndex = 0; tableIndex < tables.Count; tableIndex++)
        {
            TableDefinition table = tables[tableIndex];
            string? whereClause = BuildStoredFieldsScopeWhere(table, sessionMarker);
            if (whereClause is null)
            {
                continue;
            }

            string countSql = $"SELECT COUNT(*) AS row_count FROM {table.Name} WHERE {whereClause}";
            IReadOnlyList<long> countRows = database.QueryRows<long>(countSql, parameters, static reader => reader.GetInt64(reader.GetOrdinal("row_count")));
            counts[tableIndex] = countRows.Count == 0 ? 0 : countRows[0];

            List<ColumnDefinition> keyColumns = keyColumnsByTable[table.Name];
            if (keyColumns.Count == 0)
            {
                continue;
            }

            string keySql =
                $"SELECT {string.Join(", ", keyColumns.Select(static column => column.Name))} " +
                $"FROM {table.Name} WHERE {whereClause} ORDER BY rowid ASC";
            IReadOnlyList<StoredFieldRow> keyRows = database.QueryRows<StoredFieldRow>(keySql, parameters, reader =>
            {
                StoredFieldCell[] cells = new StoredFieldCell[table.Columns.Count];
                for (int columnIndex = 0; columnIndex < table.Columns.Count; columnIndex++)
                {
                    ColumnDefinition every = table.Columns[columnIndex];
                    cells[columnIndex] = new StoredFieldCell(every.Name, every.Type);
                }

                int[] keyCellIndices = keyCellIndicesByTable[table.Name];
                for (int keyIndex = 0; keyIndex < keyColumns.Count; keyIndex++)
                {
                    cells[keyCellIndices[keyIndex]] = ReadStoredFieldCell(reader, keyColumns[keyIndex]);
                }

                return new StoredFieldRow(cells);
            });
            keyRowsByTable[table.Name].AddRange(keyRows);
        }

        List<StoredTableInventory> tableEntries = new(tables.Count);
        for (int tableIndex = 0; tableIndex < tables.Count; tableIndex++)
        {
            TableDefinition table = tables[tableIndex];
            List<string> columnNames = [.. table.Columns.Select(static c => c.Name)];
            List<string> missingParentKeys = ComputeStoredFieldsMissingParentKeys(table, keyRowsByTable[table.Name], keyRowsByTable);
            tableEntries.Add(new StoredTableInventory(table.Name, columnNames, counts[tableIndex], missingParentKeys));
        }

        return new StoredFieldsInventoryView(sessionKey, tableEntries);
    }

    /// <inheritdoc />
    public StoredTableRows? StoredFieldsRows(string sessionKey, string table, int page, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        // The route's table name is an allowlist key, never SQL: only a name the catalog lists
        // reaches the statement builder below.
        if (!RelationalSchemaCatalog.TryGetTable(table, out TableDefinition? definition) || definition is null)
        {
            return null;
        }

        List<string> columnNames = [.. definition.Columns.Select(static c => c.Name)];
        int offset = (int)Math.Clamp((long)(page - 1) * limit, 0L, int.MaxValue);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string sessionMarker = SqlText.Bind(parameters, sessionKey);
        string? whereClause = BuildStoredFieldsScopeWhere(definition, sessionMarker);
        if (whereClause is null)
        {
            // A table the session scope cannot bind answers an empty page, as the inventory's
            // zero count does for the same table.
            return new StoredTableRows(definition.Name, columnNames, 0, page, limit, offset, []);
        }

        string countSql = $"SELECT COUNT(*) AS row_count FROM {definition.Name} WHERE {whereClause}";
        IReadOnlyList<long> countRows = database.QueryRows<long>(countSql, parameters, static reader => reader.GetInt64(reader.GetOrdinal("row_count")));
        long totalRows = countRows.Count == 0 ? 0 : countRows[0];

        string limitMarker = SqlText.Bind(parameters, limit);
        string offsetMarker = SqlText.Bind(parameters, offset);
        string sql =
            $"SELECT {string.Join(", ", definition.Columns.Select(static column => column.Name))} " +
            $"FROM {definition.Name} WHERE {whereClause} ORDER BY rowid ASC LIMIT {limitMarker} OFFSET {offsetMarker}";
        IReadOnlyList<StoredFieldRow> rows = database.QueryRows<StoredFieldRow>(sql, parameters, reader => ReadStoredFieldRow(reader, definition));

        return new StoredTableRows(definition.Name, columnNames, totalRows, page, limit, offset, [.. rows]);
    }
}
