using System.Text.Json;
using KyberDash.Data.Collector.Sources;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Harnesses.Warp;

/// <summary>Lists the conversations that have a query.</summary>
[HarnessSql("""
    SELECT conversation_id, last_modified_at FROM agent_conversations AS c
    WHERE EXISTS (SELECT 1 FROM ai_queries AS q WHERE q.conversation_id = c.conversation_id)
    ORDER BY conversation_id ASC
    """)]
internal sealed record WarpConversations : IHarnessQuery
{
    /// <inheritdoc />
    public string Name => "warp.conversations";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
    }
}

/// <summary>Reads one conversation.</summary>
[HarnessSql("""
    SELECT conversation_id, conversation_data, last_modified_at FROM agent_conversations WHERE conversation_id = $conversationId
    """)]
internal sealed record WarpConversation : IHarnessQuery
{
    /// <summary>Conversation to read.</summary>
    public required string ConversationId { get; init; }

    /// <inheritdoc />
    public string Name => "warp.conversation";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$conversationId", SqliteType.Text).Value = ConversationId;
}

/// <summary>Reads a conversation's queries, the oldest first.</summary>
[HarnessSql("""
    SELECT exchange_id, conversation_id, start_ts, input, working_directory, output_status,
    model_id, planning_model_id, coding_model_id FROM ai_queries WHERE conversation_id = $conversationId
    ORDER BY start_ts ASC
    """)]
internal sealed record WarpQueries : IHarnessQuery
{
    /// <summary>Conversation to read.</summary>
    public required string ConversationId { get; init; }

    /// <inheritdoc />
    public string Name => "warp.queries";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$conversationId", SqliteType.Text).Value = ConversationId;
}

/// <summary>Counts the blocks whose conversation id is not text.</summary>
[HarnessSql("""
    SELECT COUNT(*) AS skipped FROM blocks WHERE ai_metadata IS NOT NULL AND ai_metadata <> ''
    AND json_type(ai_metadata, '$.conversation_id') NOT IN ('text', 'null')
    """)]
internal sealed record WarpUnattributedBlocks : IHarnessQuery
{
    /// <inheritdoc />
    public string Name => "warp.unattributed-blocks";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
    }
}

/// <summary>Lists every block with its conversation, the oldest first.</summary>
[HarnessSql("""
    SELECT json_extract(ai_metadata, '$.conversation_id') AS conversation_id, block_id
    FROM blocks WHERE ai_metadata IS NOT NULL AND ai_metadata <> '' ORDER BY start_ts ASC, block_id ASC
    """)]
internal sealed record WarpBlocks : IHarnessQuery
{
    /// <inheritdoc />
    public string Name => "warp.blocks";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
    }
}

/// <summary>Reads the named blocks, the oldest first.</summary>
[HarnessSql("""
    SELECT block_id, start_ts, stylized_command FROM blocks
    WHERE block_id IN (SELECT value FROM json_each($blockIds)) ORDER BY start_ts ASC, block_id ASC
    """)]
internal sealed record WarpBlockRows : IHarnessQuery
{
    /// <summary>Blocks to read.</summary>
    public required IReadOnlyCollection<string> BlockIds { get; init; }

    /// <inheritdoc />
    public string Name => "warp.block-rows";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$blockIds", SqliteType.Text).Value = JsonSerializer.Serialize(BlockIds);
}

/// <summary>Reads the path of the file that is open.</summary>
[HarnessSql("""
    SELECT file FROM pragma_database_list WHERE name = 'main'
    """)]
internal sealed record WarpDatabaseFile : IHarnessQuery
{
    /// <inheritdoc />
    public string Name => "warp.database-file";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
    }
}
