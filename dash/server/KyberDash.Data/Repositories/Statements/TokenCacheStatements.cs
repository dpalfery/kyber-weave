using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Reads the token count of a text by its hash.</summary>
[StoreSql("SELECT token_count FROM token_cache WHERE hash = $hash;")]
internal sealed record CachedTokenCount : IStoreStatement
{
    /// <summary>Hash of the text.</summary>
    public required string Hash { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$hash", SqliteType.Text).Value = Hash;
}

/// <summary>Deletes a cached token count and, by cascade, its model.</summary>
[StoreSql("DELETE FROM token_cache WHERE hash = $hash;")]
internal sealed record DeleteTokenCache : IStoreStatement
{
    /// <summary>Hash of the text.</summary>
    public required string Hash { get; init => field = StoreValue.NonEmptyText("token_cache", "hash", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$hash", SqliteType.Text).Value = Hash;
}

/// <summary>Stores the token count of a text.</summary>
[StoreSql("INSERT INTO token_cache (hash, token_count) VALUES ($hash, $tokenCount);")]
internal sealed record InsertTokenCache : IStoreStatement
{
    /// <summary>Hash of the text.</summary>
    public required string Hash { get; init => field = StoreValue.NonEmptyText("token_cache", "hash", value); }

    /// <summary>Tokens of the text.</summary>
    public required long TokenCount { get; init => field = StoreValue.NonNegativeInteger("token_cache", "token_count", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$hash", SqliteType.Text).Value = Hash;
        parameters.Add("$tokenCount", SqliteType.Integer).Value = TokenCount;
    }
}

/// <summary>Stores the model a token count was made for.</summary>
[StoreSql("INSERT INTO token_cache_model (hash, model_id) VALUES ($hash, $modelId);")]
internal sealed record InsertTokenCacheModel : IStoreStatement
{
    /// <summary>Hash of the text.</summary>
    public required string Hash { get; init => field = StoreValue.NonEmptyText("token_cache_model", "hash", value); }

    /// <summary>The model.</summary>
    public required string ModelId { get; init => field = StoreValue.NonEmptyText("token_cache_model", "model_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$hash", SqliteType.Text).Value = Hash;
        parameters.Add("$modelId", SqliteType.Text).Value = ModelId;
    }
}
