using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Reads the status of the model catalog.</summary>
[StoreSql("SELECT status FROM context_window_catalog_state WHERE singleton_id = 1;")]
internal sealed record ModelCatalogStatus : IStoreStatement;

/// <summary>Reads the vendors of the model catalog, in storage order.</summary>
[StoreSql("""
    SELECT v.vendor, v.status, vr.last_refresh_at_utc, ve.last_error
    FROM model_context_window_catalog_vendor v
    LEFT JOIN model_context_window_catalog_vendor_refresh vr ON vr.vendor = v.vendor
    LEFT JOIN model_context_window_catalog_vendor_error ve ON ve.vendor = v.vendor
    ORDER BY v.rowid ASC;
    """)]
internal sealed record ModelCatalogVendors : IStoreStatement;

/// <summary>Reads the models of the catalog, in storage order.</summary>
[StoreSql("""
    SELECT e.lookup_id, e.canonical_model_id, e.context_window, e.vendor, e.documentation_url,
    e.retrieved_at_utc, r.source_revision
    FROM model_context_window_catalog e
    LEFT JOIN model_context_window_source_revision r ON r.lookup_id = e.lookup_id
    ORDER BY e.rowid ASC;
    """)]
internal sealed record ModelCatalogEntries : IStoreStatement;

/// <summary>Saves the status of the model catalog.</summary>
[StoreSql("INSERT OR REPLACE INTO context_window_catalog_state (singleton_id, status) VALUES (1, $status);")]
internal sealed record ReplaceModelCatalogStatus : IStoreStatement
{
    /// <summary>The status.</summary>
    public required string Status { get; init => field = StoreValue.NonEmptyText("context_window_catalog_state", "status", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$status", SqliteType.Text).Value = Status;
}

/// <summary>Deletes the vendors of the model catalog and, by cascade, their details.</summary>
[StoreSql("DELETE FROM model_context_window_catalog_vendor;")]
internal sealed record ClearModelCatalogVendors : IStoreStatement;

/// <summary>Stores a vendor of the model catalog.</summary>
[StoreSql("INSERT INTO model_context_window_catalog_vendor (vendor, status) VALUES ($vendor, $status);")]
internal sealed record InsertModelCatalogVendor : IStoreStatement
{
    /// <summary>The vendor.</summary>
    public required string Vendor { get; init => field = StoreValue.NonEmptyText("model_context_window_catalog_vendor", "vendor", value); }

    /// <summary>How its last refresh ended.</summary>
    public required string Status { get; init => field = StoreValue.NonEmptyText("model_context_window_catalog_vendor", "status", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$vendor", SqliteType.Text).Value = Vendor;
        parameters.Add("$status", SqliteType.Text).Value = Status;
    }
}

/// <summary>Stores when a vendor was last refreshed.</summary>
[StoreSql("INSERT INTO model_context_window_catalog_vendor_refresh (vendor, last_refresh_at_utc) VALUES ($vendor, $lastRefreshAtUtc);")]
internal sealed record InsertModelCatalogVendorRefresh : IStoreStatement
{
    /// <summary>The vendor.</summary>
    public required string Vendor { get; init => field = StoreValue.NonEmptyText("model_context_window_catalog_vendor_refresh", "vendor", value); }

    /// <summary>The time, as stored text.</summary>
    public required string LastRefreshAtUtc { get; init => field = StoreValue.NonEmptyText("model_context_window_catalog_vendor_refresh", "last_refresh_at_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$vendor", SqliteType.Text).Value = Vendor;
        parameters.Add("$lastRefreshAtUtc", SqliteType.Text).Value = LastRefreshAtUtc;
    }
}

/// <summary>Stores the last error of a vendor.</summary>
[StoreSql("INSERT INTO model_context_window_catalog_vendor_error (vendor, last_error) VALUES ($vendor, $lastError);")]
internal sealed record InsertModelCatalogVendorError : IStoreStatement
{
    /// <summary>The vendor.</summary>
    public required string Vendor { get; init => field = StoreValue.NonEmptyText("model_context_window_catalog_vendor_error", "vendor", value); }

    /// <summary>The error.</summary>
    public required string LastError { get; init => field = StoreValue.NonEmptyText("model_context_window_catalog_vendor_error", "last_error", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$vendor", SqliteType.Text).Value = Vendor;
        parameters.Add("$lastError", SqliteType.Text).Value = LastError;
    }
}

/// <summary>Deletes the models of the catalog and, by cascade, their details.</summary>
[StoreSql("DELETE FROM model_context_window_catalog;")]
internal sealed record ClearModelCatalogEntries : IStoreStatement;

/// <summary>Stores a model of the catalog.</summary>
[StoreSql("""
    INSERT INTO model_context_window_catalog (lookup_id, canonical_model_id, context_window, vendor, documentation_url, retrieved_at_utc)
    VALUES ($lookupId, $canonicalModelId, $contextWindow, $vendor, $documentationUrl, $retrievedAtUtc);
    """)]
internal sealed record InsertModelCatalogEntry : IStoreStatement
{
    /// <summary>Id the model is found by.</summary>
    public required string LookupId { get; init => field = StoreValue.NonEmptyText("model_context_window_catalog", "lookup_id", value); }

    /// <summary>The vendor's id of the model.</summary>
    public required string CanonicalModelId { get; init => field = StoreValue.NonEmptyText("model_context_window_catalog", "canonical_model_id", value); }

    /// <summary>Tokens the model can hold.</summary>
    public required int ContextWindow { get; init => field = StoreValue.PositiveInteger("model_context_window_catalog", "context_window", value); }

    /// <summary>Vendor of the model.</summary>
    public required string Vendor { get; init => field = StoreValue.NonEmptyText("model_context_window_catalog", "vendor", value); }

    /// <summary>Page the size comes from.</summary>
    public required string DocumentationUrl { get; init => field = StoreValue.NonEmptyText("model_context_window_catalog", "documentation_url", value); }

    /// <summary>When the page was read, as stored text.</summary>
    public required string RetrievedAtUtc { get; init => field = StoreValue.NonEmptyText("model_context_window_catalog", "retrieved_at_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$lookupId", SqliteType.Text).Value = LookupId;
        parameters.Add("$canonicalModelId", SqliteType.Text).Value = CanonicalModelId;
        parameters.Add("$contextWindow", SqliteType.Integer).Value = ContextWindow;
        parameters.Add("$vendor", SqliteType.Text).Value = Vendor;
        parameters.Add("$documentationUrl", SqliteType.Text).Value = DocumentationUrl;
        parameters.Add("$retrievedAtUtc", SqliteType.Text).Value = RetrievedAtUtc;
    }
}

/// <summary>Stores the revision of the page a model's size comes from.</summary>
[StoreSql("INSERT INTO model_context_window_source_revision (lookup_id, source_revision) VALUES ($lookupId, $sourceRevision);")]
internal sealed record InsertModelCatalogSourceRevision : IStoreStatement
{
    /// <summary>Id the model is found by.</summary>
    public required string LookupId { get; init => field = StoreValue.NonEmptyText("model_context_window_source_revision", "lookup_id", value); }

    /// <summary>The revision.</summary>
    public required string SourceRevision { get; init => field = StoreValue.NonEmptyText("model_context_window_source_revision", "source_revision", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$lookupId", SqliteType.Text).Value = LookupId;
        parameters.Add("$sourceRevision", SqliteType.Text).Value = SourceRevision;
    }
}
