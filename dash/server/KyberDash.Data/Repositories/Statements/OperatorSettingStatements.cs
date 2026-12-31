using KyberDash.Core.Repositories;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Reads the operator's settings, each with its default when it was never saved.</summary>
[StoreSql("""
    SELECT
    COALESCE((SELECT scheduled FROM operator_setting_folder_import WHERE singleton_id = 1), 0) AS scheduled,
    COALESCE((SELECT paused FROM operator_setting_jobs WHERE singleton_id = 1), 0) AS paused,
    COALESCE((SELECT minutes FROM operator_setting_refresh_cadence WHERE singleton_id = 1), 5) AS minutes,
    COALESCE((SELECT hosted FROM operator_setting_receiver WHERE singleton_id = 1), 0) AS hosted,
    COALESCE((SELECT port FROM operator_setting_dashboard WHERE singleton_id = 1), 4747) AS port,
    COALESCE((SELECT enabled FROM operator_setting_text_retention WHERE singleton_id = 1), 0) AS text_deletion_enabled,
    COALESCE((SELECT days FROM operator_setting_text_retention WHERE singleton_id = 1), 14) AS text_retention_days;
    """)]
internal sealed record OperatorSettings : IStoreStatement;

/// <summary>Saves whether folders are imported on a schedule.</summary>
[StoreSql("INSERT OR REPLACE INTO operator_setting_folder_import (singleton_id, scheduled) VALUES (1, $scheduled);")]
internal sealed record SaveFolderImportSetting : IStoreStatement
{
    /// <summary>Whether the import is scheduled.</summary>
    public required bool Scheduled { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$scheduled", SqliteType.Integer).Value = Scheduled;
}

/// <summary>Saves whether background jobs are paused.</summary>
[StoreSql("INSERT OR REPLACE INTO operator_setting_jobs (singleton_id, paused) VALUES (1, $paused);")]
internal sealed record SaveJobsSetting : IStoreStatement
{
    /// <summary>Whether jobs are paused.</summary>
    public required bool Paused { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$paused", SqliteType.Integer).Value = Paused;
}

/// <summary>Saves how often the dashboard refreshes.</summary>
[StoreSql("INSERT OR REPLACE INTO operator_setting_refresh_cadence (singleton_id, minutes) VALUES (1, $minutes);")]
internal sealed record SaveRefreshCadenceSetting : IStoreStatement
{
    /// <summary>Minutes between refreshes.</summary>
    public required int Minutes { get; init => field = StoreValue.IntegerInRange("operator_setting_refresh_cadence", "minutes", value, 1, 1440); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$minutes", SqliteType.Integer).Value = Minutes;
}

/// <summary>Saves whether the dashboard hosts the telemetry receiver.</summary>
[StoreSql("INSERT OR REPLACE INTO operator_setting_receiver (singleton_id, hosted) VALUES (1, $hosted);")]
internal sealed record SaveReceiverSetting : IStoreStatement
{
    /// <summary>Whether the receiver is hosted.</summary>
    public required bool Hosted { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$hosted", SqliteType.Integer).Value = Hosted;
}

/// <summary>Saves the port of the dashboard.</summary>
[StoreSql("INSERT OR REPLACE INTO operator_setting_dashboard (singleton_id, port) VALUES (1, $port);")]
internal sealed record SaveDashboardSetting : IStoreStatement
{
    /// <summary>Port to listen on.</summary>
    public required int Port { get; init => field = StoreValue.IntegerInRange("operator_setting_dashboard", "port", value, 1, 65535); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$port", SqliteType.Integer).Value = Port;
}

/// <summary>Saves whether old captured text is deleted, and after how many days.</summary>
[StoreSql("INSERT OR REPLACE INTO operator_setting_text_retention (singleton_id, enabled, days) VALUES (1, $enabled, $days);")]
internal sealed record SaveTextRetentionSetting : IStoreStatement
{
    /// <summary>Whether old text is deleted.</summary>
    public required bool Enabled { get; init; }

    /// <summary>Days text is kept.</summary>
    public required int Days
    {
        get;
        init => field = StoreValue.IntegerInRange(
            "operator_setting_text_retention",
            "days",
            value,
            SettingsView.MinTextRetentionDays,
            SettingsView.MaxTextRetentionDays);
    }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$enabled", SqliteType.Integer).Value = Enabled;
        parameters.Add("$days", SqliteType.Integer).Value = Days;
    }
}
