using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the reads and writes of metric points share.</summary>
internal static class MetricPointSql
{
    /// <summary>Selects metric points with their optional details.</summary>
    internal const string Rows = """
        SELECT mp.point_key, mp.name, mp.kind, mpu.unit, mpt.aggregation_temporality,
        mpti.time_unix_nano, mpst.start_time_unix_nano, mpts.timestamp_utc, mpv.value,
        mpc.point_count, mpsu.point_sum, mpso.source
        FROM metric_point mp
        LEFT JOIN metric_point_unit mpu ON mpu.point_id = mp.point_id
        LEFT JOIN metric_point_temporality mpt ON mpt.point_id = mp.point_id
        LEFT JOIN metric_point_time mpti ON mpti.point_id = mp.point_id
        LEFT JOIN metric_point_start_time mpst ON mpst.point_id = mp.point_id
        LEFT JOIN metric_point_timestamp mpts ON mpts.point_id = mp.point_id
        LEFT JOIN metric_point_value mpv ON mpv.point_id = mp.point_id
        LEFT JOIN metric_point_count mpc ON mpc.point_id = mp.point_id
        LEFT JOIN metric_point_sum mpsu ON mpsu.point_id = mp.point_id
        LEFT JOIN metric_point_source mpso ON mpso.point_id = mp.point_id
        """;

    /// <summary>The id of the point with a key.</summary>
    internal const string PointId = "(SELECT point_id FROM metric_point WHERE point_key = $pointKey)";
}

/// <summary>Reads metric points, in the order they were first stored.</summary>
[StoreSql($"""
    {MetricPointSql.Rows}
    ORDER BY mp.point_id ASC
    {PageWindow.Sql};
    """)]
internal sealed record AllMetricPoints : IStoreStatement
{
    /// <summary>Rows to read.</summary>
    public required PageWindow Window { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        Window.Bind(parameters);
}

/// <summary>Reads the points of one metric, in the order they were first stored.</summary>
[StoreSql($"""
    {MetricPointSql.Rows}
    WHERE mp.name = $name
    ORDER BY mp.point_id ASC
    {PageWindow.Sql};
    """)]
internal sealed record MetricPointsByName : IStoreStatement
{
    /// <summary>Metric to read.</summary>
    public required string Name { get; init => field = StoreValue.Key(value); }

    /// <summary>Rows to read.</summary>
    public required PageWindow Window { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$name", SqliteType.Text).Value = Name;
        Window.Bind(parameters);
    }
}

/// <summary>Stores a metric point, or updates the one with the same key.</summary>
[StoreSql("""
    INSERT INTO metric_point (point_key, name, kind)
    VALUES ($pointKey, $name, $kind)
    ON CONFLICT(point_key) DO UPDATE SET name = excluded.name, kind = excluded.kind;
    """)]
internal sealed record UpsertMetricPoint : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <summary>Name of the metric.</summary>
    public required string Name { get; init => field = StoreValue.NonEmptyText("metric_point", "name", value); }

    /// <summary>Kind of the metric.</summary>
    public required string Kind { get; init => field = StoreValue.NonEmptyText("metric_point", "kind", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
        parameters.Add("$name", SqliteType.Text).Value = Name;
        parameters.Add("$kind", SqliteType.Text).Value = Kind;
    }
}

/// <summary>Deletes the unit of a metric point.</summary>
[StoreSql($"DELETE FROM metric_point_unit WHERE point_id = {MetricPointSql.PointId};")]
internal sealed record DeleteMetricPointUnit : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
}

/// <summary>Deletes the temporality of a metric point.</summary>
[StoreSql($"DELETE FROM metric_point_temporality WHERE point_id = {MetricPointSql.PointId};")]
internal sealed record DeleteMetricPointTemporality : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
}

/// <summary>Deletes the time of a metric point.</summary>
[StoreSql($"DELETE FROM metric_point_time WHERE point_id = {MetricPointSql.PointId};")]
internal sealed record DeleteMetricPointTime : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
}

/// <summary>Deletes the start time of a metric point.</summary>
[StoreSql($"DELETE FROM metric_point_start_time WHERE point_id = {MetricPointSql.PointId};")]
internal sealed record DeleteMetricPointStartTime : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
}

/// <summary>Deletes the timestamp of a metric point.</summary>
[StoreSql($"DELETE FROM metric_point_timestamp WHERE point_id = {MetricPointSql.PointId};")]
internal sealed record DeleteMetricPointTimestamp : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
}

/// <summary>Deletes the value of a metric point.</summary>
[StoreSql($"DELETE FROM metric_point_value WHERE point_id = {MetricPointSql.PointId};")]
internal sealed record DeleteMetricPointValue : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
}

/// <summary>Deletes the count of a metric point.</summary>
[StoreSql($"DELETE FROM metric_point_count WHERE point_id = {MetricPointSql.PointId};")]
internal sealed record DeleteMetricPointCount : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
}

/// <summary>Deletes the sum of a metric point.</summary>
[StoreSql($"DELETE FROM metric_point_sum WHERE point_id = {MetricPointSql.PointId};")]
internal sealed record DeleteMetricPointSum : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
}

/// <summary>Deletes the source of a metric point.</summary>
[StoreSql($"DELETE FROM metric_point_source WHERE point_id = {MetricPointSql.PointId};")]
internal sealed record DeleteMetricPointSource : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
}

/// <summary>Stores the unit of a metric point.</summary>
[StoreSql("""
    INSERT INTO metric_point_unit (point_id, unit)
    SELECT point_id, $unit FROM metric_point WHERE point_key = $pointKey;
    """)]
internal sealed record InsertMetricPointUnit : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <summary>The unit.</summary>
    public required string Unit { get; init => field = StoreValue.NonEmptyText("metric_point_unit", "unit", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
        parameters.Add("$unit", SqliteType.Text).Value = Unit;
    }
}

/// <summary>Stores the temporality of a metric point.</summary>
[StoreSql("""
    INSERT INTO metric_point_temporality (point_id, aggregation_temporality)
    SELECT point_id, $aggregationTemporality FROM metric_point WHERE point_key = $pointKey;
    """)]
internal sealed record InsertMetricPointTemporality : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <summary>The temporality, by its OpenTelemetry number.</summary>
    public required int AggregationTemporality { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
        parameters.Add("$aggregationTemporality", SqliteType.Integer).Value = AggregationTemporality;
    }
}

/// <summary>Stores the time of a metric point.</summary>
[StoreSql("""
    INSERT INTO metric_point_time (point_id, time_unix_nano)
    SELECT point_id, $timeUnixNano FROM metric_point WHERE point_key = $pointKey;
    """)]
internal sealed record InsertMetricPointTime : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <summary>Nanoseconds since 1970, as text.</summary>
    public required string TimeUnixNano { get; init => field = StoreValue.NonEmptyText("metric_point_time", "time_unix_nano", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
        parameters.Add("$timeUnixNano", SqliteType.Text).Value = TimeUnixNano;
    }
}

/// <summary>Stores the start time of a metric point.</summary>
[StoreSql("""
    INSERT INTO metric_point_start_time (point_id, start_time_unix_nano)
    SELECT point_id, $startTimeUnixNano FROM metric_point WHERE point_key = $pointKey;
    """)]
internal sealed record InsertMetricPointStartTime : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <summary>Nanoseconds since 1970, as text.</summary>
    public required string StartTimeUnixNano { get; init => field = StoreValue.NonEmptyText("metric_point_start_time", "start_time_unix_nano", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
        parameters.Add("$startTimeUnixNano", SqliteType.Text).Value = StartTimeUnixNano;
    }
}

/// <summary>Stores the timestamp of a metric point.</summary>
[StoreSql("""
    INSERT INTO metric_point_timestamp (point_id, timestamp_utc)
    SELECT point_id, $timestampUtc FROM metric_point WHERE point_key = $pointKey;
    """)]
internal sealed record InsertMetricPointTimestamp : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <summary>The timestamp, as stored text.</summary>
    public required string TimestampUtc { get; init => field = StoreValue.NonEmptyText("metric_point_timestamp", "timestamp_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
        parameters.Add("$timestampUtc", SqliteType.Text).Value = TimestampUtc;
    }
}

/// <summary>Stores the value of a metric point.</summary>
[StoreSql("""
    INSERT INTO metric_point_value (point_id, value)
    SELECT point_id, $value FROM metric_point WHERE point_key = $pointKey;
    """)]
internal sealed record InsertMetricPointValue : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <summary>The value.</summary>
    public required double Value { get; init => field = StoreValue.Finite("metric_point_value", "value", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
        parameters.Add("$value", SqliteType.Real).Value = Value;
    }
}

/// <summary>Stores the count of a metric point.</summary>
[StoreSql("""
    INSERT INTO metric_point_count (point_id, point_count)
    SELECT point_id, $pointCount FROM metric_point WHERE point_key = $pointKey;
    """)]
internal sealed record InsertMetricPointCount : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <summary>The count.</summary>
    public required long PointCount { get; init => field = StoreValue.NonNegativeInteger("metric_point_count", "point_count", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
        parameters.Add("$pointCount", SqliteType.Integer).Value = PointCount;
    }
}

/// <summary>Stores the sum of a metric point.</summary>
[StoreSql("""
    INSERT INTO metric_point_sum (point_id, point_sum)
    SELECT point_id, $pointSum FROM metric_point WHERE point_key = $pointKey;
    """)]
internal sealed record InsertMetricPointSum : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <summary>The sum.</summary>
    public required double PointSum { get; init => field = StoreValue.Finite("metric_point_sum", "point_sum", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
        parameters.Add("$pointSum", SqliteType.Real).Value = PointSum;
    }
}

/// <summary>Stores the source of a metric point.</summary>
[StoreSql("""
    INSERT INTO metric_point_source (point_id, source)
    SELECT point_id, $source FROM metric_point WHERE point_key = $pointKey;
    """)]
internal sealed record InsertMetricPointSource : IStoreStatement
{
    /// <summary>Key of the point.</summary>
    public required string PointKey { get; init => field = StoreValue.NonEmptyText("metric_point", "point_key", value); }

    /// <summary>The source.</summary>
    public required string Source { get; init => field = StoreValue.NonEmptyText("metric_point_source", "source", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$pointKey", SqliteType.Text).Value = PointKey;
        parameters.Add("$source", SqliteType.Text).Value = Source;
    }
}
