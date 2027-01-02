using KyberDash.Data.Collector.Sources;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Harnesses.Cursor;

/// <summary>
/// Lists the composers. A composer id is the text between the first and second <c>:</c> of a bubble key.
/// <c>context_reading</c> is the composer's context meter, its size and the tokens in use, either of which can be missing.
/// </summary>
[HarnessSql("""
    SELECT composer_id, bubble_count, max_rowid,
           (SELECT CASE WHEN json_valid(value)
                        THEN nullif(ifnull(json_extract(value, '$.contextTokenLimit'), '') || '-' ||
                                    ifnull(json_extract(value, '$.contextTokensUsed'), ''), '-')
                   END
            FROM cursorDiskKV
            WHERE key = 'composerData:' || composer_id) AS context_reading
    FROM (SELECT substr(key, 10, instr(substr(key, 10), ':') - 1) AS composer_id,
                 COUNT(*) AS bubble_count,
                 MAX(rowid) AS max_rowid
          FROM cursorDiskKV
          WHERE key >= 'bubbleId:' AND key < 'bubbleId;' AND instr(substr(key, 10), ':') > 1
          GROUP BY composer_id)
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

/// <summary>
/// Reads a composer's bubbles in time order, each with what the composer's own row says about its model and
/// context meter. The rowid is no order: Cursor writes a message again under a new one.
/// </summary>
[HarnessSql("""
    WITH conversation AS MATERIALIZED (
        SELECT CASE WHEN json_type(value, '$.subagentInfo') = 'object'
                    THEN json_extract(value, '$.modelConfig.modelName')
               END AS subagent_model,
               json_extract(value, '$.contextTokenLimit') AS context_limit,
               json_extract(value, '$.contextTokensUsed') AS context_used
        FROM cursorDiskKV
        WHERE key = 'composerData:' || $composerId AND json_valid(value)
    )
    SELECT bubble.key AS bubble_key,
           json_extract(bubble.value, '$.tokenCount.inputTokens') AS input_tokens,
           json_extract(bubble.value, '$.tokenCount.outputTokens') AS output_tokens,
           json_extract(bubble.value, '$.modelInfo.modelName') AS model,
           json_extract(bubble.value, '$.createdAt') AS created_at,
           json_extract(bubble.value, '$.requestId') AS request_id,
           substr(json_extract(bubble.value, '$.text'), 1, 500) AS user_text,
           length(json_extract(bubble.value, '$.text')) AS text_length,
           json_extract(bubble.value, '$.type') AS bubble_type,
           json_extract(bubble.value, '$.isSimulatedMsg') AS simulated,
           json_extract(bubble.value, '$.contextWindowStatusAtCreation.tokenLimit') AS opening_context_limit,
           json_extract(bubble.value, '$.contextWindowStatusAtCreation.tokensUsed') AS opening_context_used,
           conversation.subagent_model AS subagent_model,
           conversation.context_limit AS conversation_context_limit,
           conversation.context_used AS conversation_context_used
    FROM cursorDiskKV AS bubble
    LEFT JOIN conversation ON TRUE
    WHERE bubble.key >= 'bubbleId:' || $composerId || ':' AND bubble.key < 'bubbleId:' || $composerId || ';'
    ORDER BY created_at, bubble.rowid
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
