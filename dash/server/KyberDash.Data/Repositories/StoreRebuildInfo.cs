namespace KyberDash.Data.Repositories;

/// <summary>
/// Summary of an automatic destructive rebuild performed when opening an incompatible older
/// relational store schema.
/// </summary>
/// <param name="DatabasePath">Full path to the rebuilt SQLite database file.</param>
/// <param name="OldSchemaVersion">Schema version discovered in the pre-existing store.</param>
/// <param name="NewSchemaVersion">Current schema version stamped after rebuild.</param>
/// <param name="SettingsResetToDefaults">Whether operator settings were reset to defaults.</param>
/// <param name="UnrecoverableHistoryClasses">History classes that could not be preserved across the rebuild.</param>
/// <param name="ReingestTriggered">Whether source re-ingestion was triggered after rebuild.</param>
public record StoreRebuildInfo(
    string DatabasePath,
    int OldSchemaVersion,
    int NewSchemaVersion,
    bool SettingsResetToDefaults,
    IReadOnlyList<string> UnrecoverableHistoryClasses,
    bool ReingestTriggered);
