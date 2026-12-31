using KyberDash.Core.Repositories;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the skill load statements share.</summary>
internal static class SkillLoadSql
{
    /// <summary>The tool names a skill load is recorded under when its server was not split off (D17).</summary>
    internal const string UnsplitNames = """
        'mcp__kw-docs__load_skill', 'mcp__kw_docs__load_skill', 'kw-docs_load_skill', 'kw-docs__load_skill',
        'kw-docs/load_skill', 'mcp__kyber-weave__load_skill', 'mcp__kyber_weave__load_skill'
        """;

    /// <summary>The joins <see cref="Loads"/> reads.</summary>
    internal const string From = """
        FROM tool_call tc
        JOIN record r ON r.span_id = tc.span_id
        JOIN source src ON src.source_id = r.source_id
        LEFT JOIN tool_call_mcp tcm ON tcm.span_id = tc.span_id
        """;

    /// <summary>
    /// Keeps the skill loads of a session: a <c>load_skill</c> of the kw-docs server, which is also registered as
    /// kyber-weave. Another server's <c>load_skill</c> is not one (D17).
    /// </summary>
    /// <remarks>
    /// <c>$droidFromFile</c> says which copy counts for a Droid session that both its transcript and its plugin
    /// recorded; it is null when only one did. For any other call that both a file and OTLP recorded under one
    /// call id, the file's copy counts (ADR 0009, decision 4), if that copy is itself a load that counts.
    /// </remarks>
    internal const string Loads = $"""
        WHERE tc.span_id IN (SELECT rsl.span_id FROM record_session_link rsl WHERE rsl.session_key = $sessionKey)
        AND (((tcm.server_name IS NOT NULL OR tcm.server_tool_name IS NOT NULL)
        AND LOWER(REPLACE(COALESCE(tcm.server_name, ''), '_', '-')) IN ('kw-docs', 'kyber-weave')
        AND tcm.server_tool_name = 'load_skill')
        OR (tcm.server_name IS NULL AND tcm.server_tool_name IS NULL AND tc.tool_name IN ({UnsplitNames})))
        AND ($droidFromFile IS NULL OR (r.harness_id = '{ToolCallSourceRule.DroidHarnessId}' AND (src.source_kind = 'file') = $droidFromFile))
        AND NOT (src.source_kind = 'otlp' AND tc.call_id <> '' AND EXISTS (
        SELECT 1 FROM tool_call ptc
        JOIN record pr ON pr.span_id = ptc.span_id
        JOIN source psrc ON psrc.source_id = pr.source_id
        LEFT JOIN tool_call_mcp ptcm ON ptcm.span_id = ptc.span_id
        JOIN record_session_link prsl ON prsl.span_id = ptc.span_id
        WHERE prsl.session_key = $sessionKey AND ptc.call_id = tc.call_id AND psrc.source_kind = 'file'
        AND ($droidFromFile IS NULL OR (pr.harness_id = '{ToolCallSourceRule.DroidHarnessId}' AND (psrc.source_kind = 'file') = $droidFromFile))
        AND (((ptcm.server_name IS NOT NULL OR ptcm.server_tool_name IS NOT NULL)
        AND LOWER(REPLACE(COALESCE(ptcm.server_name, ''), '_', '-')) IN ('kw-docs', 'kyber-weave')
        AND ptcm.server_tool_name = 'load_skill')
        OR (ptcm.server_name IS NULL AND ptcm.server_tool_name IS NULL AND ptc.tool_name IN ({UnsplitNames})))))
        """;

    /// <summary>
    /// A page of skill loads, up to the direction of its order. It reads the start of each reply, where the
    /// skill is named, for the rows of the page only.
    /// </summary>
    internal const string Page = $"""
        SELECT tc.span_id, tc.tool_name, tcm.server_name, tcm.server_tool_name,
        substr(tcrt.text, 1, 1024) AS reply_head, r.started_at_utc
        {From}
        LEFT JOIN tool_call_result_text tcrt ON tcrt.span_id = tc.span_id
        {Loads}
        ORDER BY r.started_at_utc
        """;
}

/// <summary>Counts a Droid session's records by the source that recorded them.</summary>
[StoreSql($"""
    SELECT
    (SELECT COUNT(*) FROM record_session_link frl
    JOIN record fr ON fr.span_id = frl.span_id JOIN source frsrc ON frsrc.source_id = fr.source_id
    WHERE frl.session_key = $sessionKey AND fr.harness_id = '{ToolCallSourceRule.DroidHarnessId}' AND frsrc.source_kind = 'file') AS file_records,
    (SELECT COUNT(*) FROM record_session_link orrl
    JOIN record orr ON orr.span_id = orrl.span_id JOIN source orrsrc ON orrsrc.source_id = orr.source_id
    WHERE orrl.session_key = $sessionKey AND orr.harness_id = '{ToolCallSourceRule.DroidHarnessId}' AND orrsrc.source_kind = 'otlp') AS otlp_records,
    (SELECT COUNT(*) FROM record_session_link trl
    JOIN record tr ON tr.span_id = trl.span_id JOIN source trsrc ON trsrc.source_id = tr.source_id
    WHERE trl.session_key = $sessionKey AND tr.harness_id = '{ToolCallSourceRule.DroidHarnessId}' AND trsrc.source_kind = 'file' AND tr.op = 'tool.invoke') AS file_tool_records
    """)]
internal sealed record DroidSourceCounts : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads the harness of a session.</summary>
[StoreSql("SELECT s.harness_id FROM session s WHERE s.session_id = $sessionKey")]
internal sealed record SessionHarnessId : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads the model of a session's first model call that names one.</summary>
[StoreSql("""
    SELECT rm.model_id FROM record_session_link rsl JOIN record r ON r.span_id = rsl.span_id
    JOIN record_model rm ON rm.span_id = r.span_id
    WHERE rsl.session_key = $sessionKey AND +r.op = 'llm.invoke'
    ORDER BY r.started_at_utc ASC, r.span_id ASC LIMIT 1
    """)]
internal sealed record SessionFirstModel : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads a session's tool calls with their outcome and source.</summary>
[StoreSql("""
    SELECT tc.call_id, tc.tool_name, oco.succeeded, terr.message, r.harness_id, src.source_kind FROM tool_call tc
    JOIN record_session_link rsl ON rsl.span_id = tc.span_id AND rsl.session_key = $sessionKey
    JOIN record r ON r.span_id = tc.span_id
    JOIN source src ON src.source_id = r.source_id
    LEFT JOIN tool_call_outcome oco ON oco.span_id = tc.span_id
    LEFT JOIN tool_call_error terr ON terr.span_id = tc.span_id ORDER BY tc.rowid ASC
    """)]
internal sealed record SessionToolCallOutcomes : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads a session's tool definitions in storage order.</summary>
[StoreSql("""
    SELECT td.span_id, td.tool_name, td.schema_tokens, tds.server_name FROM tool_definition td
    JOIN record_session_link rsl ON rsl.span_id = td.span_id AND rsl.session_key = $sessionKey
    JOIN record r ON r.span_id = td.span_id
    LEFT JOIN tool_definition_server tds ON tds.span_id = td.span_id AND tds.position = td.position
    ORDER BY r.rowid ASC, td.position ASC
    """)]
internal sealed record SessionToolDefinitionSizes : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads the projected tool costs of a session.</summary>
[StoreSql("""
    SELECT t.position, t.tool_name, t.cost_tokens, t.invoked, s.server_name
    FROM session_schema_ranked_tool t
    LEFT JOIN session_schema_ranked_tool_server s ON s.session_id = t.session_id AND s.position = t.position
    WHERE t.session_id = $sessionKey ORDER BY t.position ASC
    """)]
internal sealed record SessionSchemaRankedTools : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads the projected server costs of a session.</summary>
[StoreSql("SELECT t.server_name, t.tokens FROM session_schema_server t WHERE t.session_id = $sessionKey ORDER BY t.rowid ASC")]
internal sealed record SessionSchemaServers : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads the projected tool schema totals of a session.</summary>
[StoreSql("""
    SELECT t.invocation_count, t.turn_count, u.token_residencies FROM session_schema t
    LEFT JOIN session_schema_unused u ON u.session_id = t.session_id WHERE t.session_id = $sessionKey
    """)]
internal sealed record SessionSchemaTotals : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads why a session's tool schema could not be measured.</summary>
[StoreSql("SELECT r.reason FROM session_schema_unmeasurable r WHERE r.session_id = $sessionKey")]
internal sealed record SessionSchemaUnmeasurableReason : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads the skills listed to a session, with the turn each belongs to or -1.</summary>
[StoreSql("""
    SELECT rsk.span_id, rsk.skill_name, COALESCE(st.position, -1) AS turn_position
    FROM record_skill_listing rsk
    JOIN record_session_link rsl ON rsl.span_id = rsk.span_id
    JOIN record r ON r.span_id = rsk.span_id
    LEFT JOIN session_turn st ON st.span_id = rsk.span_id AND st.session_id = $sessionKey
    WHERE rsl.session_key = $sessionKey ORDER BY r.rowid ASC, rsk.position ASC
    """)]
internal sealed record SessionSkillListingRows : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads a page of a session's skill loads, the oldest first.</summary>
[StoreSql($"{SkillLoadSql.Page} ASC, tc.rowid ASC {PageWindow.Sql}")]
internal sealed record SessionSkillLoadsAscending : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Whether only a Droid session's file rows count, only its other rows, or, when null, every row.</summary>
    public required bool? DroidFromFile { get; init; }

    /// <summary>Rows to return.</summary>
    public required PageWindow Page { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        parameters.Add("$droidFromFile", SqliteType.Integer).Value = StoreValue.OrNull(DroidFromFile);
        Page.Bind(parameters);
    }
}

/// <summary>Reads a page of a session's skill loads, the newest first.</summary>
[StoreSql($"{SkillLoadSql.Page} DESC, tc.rowid DESC {PageWindow.Sql}")]
internal sealed record SessionSkillLoadsDescending : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Whether only a Droid session's file rows count, only its other rows, or, when null, every row.</summary>
    public required bool? DroidFromFile { get; init; }

    /// <summary>Rows to return.</summary>
    public required PageWindow Page { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        parameters.Add("$droidFromFile", SqliteType.Integer).Value = StoreValue.OrNull(DroidFromFile);
        Page.Bind(parameters);
    }
}

/// <summary>Counts a session's skill loads.</summary>
[StoreSql($"""
    SELECT COUNT(*) AS page_total
    {SkillLoadSql.From}
    {SkillLoadSql.Loads}
    """)]
internal sealed record CountSessionSkillLoads : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Whether only a Droid session's file rows count, only its other rows, or, when null, every row.</summary>
    public required bool? DroidFromFile { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        parameters.Add("$droidFromFile", SqliteType.Integer).Value = StoreValue.OrNull(DroidFromFile);
    }
}
