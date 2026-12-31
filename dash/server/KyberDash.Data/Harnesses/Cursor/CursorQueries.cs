using KyberDash.Data.Collector.Sources;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Harnesses.Cursor;

/// <summary>Lists the composers. A composer id is the text between the first and second <c>:</c> of a bubble key.</summary>
[HarnessSql("""
    SELECT substr(key, 10, instr(substr(key, 10), ':') - 1) AS composer_id,
           COUNT(*) AS bubble_count,
           MAX(rowid) AS max_rowid
    FROM cursorDiskKV
    WHERE key >= 'bubbleId:' AND key < 'bubbleId;' AND instr(substr(key, 10), ':') > 1
    GROUP BY composer_id
    ORDER BY composer_id
    """)]
internal sealed record CursorComposers : IHarnessQuery
{
    /// <inheritdoc />
    public string Name => "cursor-composers";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
    }
}

/// <summary>Reads the list of composers a workspace database holds.</summary>
[HarnessSql("""
    SELECT value FROM ItemTable WHERE key = 'composer.composerData'
    """)]
internal sealed record CursorWorkspaceComposers : IHarnessQuery
{
    /// <inheritdoc />
    public string Name => "cursor-workspace-composers";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
    }
}

/// <summary>Reads a composer's bubbles in the order they were stored.</summary>
[HarnessSql("""
    SELECT key AS bubble_key,
           json_extract(value, '$.tokenCount.inputTokens') AS input_tokens,
           json_extract(value, '$.tokenCount.outputTokens') AS output_tokens,
           json_extract(value, '$.modelInfo.modelName') AS model,
           json_extract(value, '$.createdAt') AS created_at,
           json_extract(value, '$.requestId') AS request_id,
           substr(json_extract(value, '$.text'), 1, 500) AS user_text,
           length(json_extract(value, '$.text')) AS text_length,
           json_extract(value, '$.type') AS bubble_type,
           json_extract(value, '$.contextWindow') AS context_window,
           json_extract(value, '$.codeBlocks') AS code_blocks
    FROM cursorDiskKV
    WHERE key >= 'bubbleId:' || $composerId || ':' AND key < 'bubbleId:' || $composerId || ';'
    ORDER BY ROWID
    """)]
internal sealed record CursorBubbles : IHarnessQuery
{
    /// <summary>Composer to read.</summary>
    public required string ComposerId { get; init; }

    /// <inheritdoc />
    public string Name => "cursor-bubbles";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$composerId", SqliteType.Text).Value = ComposerId;
}
