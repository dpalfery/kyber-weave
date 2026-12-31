using System.Globalization;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>The SQL that record statements share, and the code that reads the rows it selects.</summary>
internal static class RecordColumnSql
{
    /// <summary>The scalar record columns the full and content-free record reads select.</summary>
    internal const string HeaderColumns = """
        r.span_id, r.harness_id, r.op, r.kind, r.name, r.started_at_utc, r.status,
        rsl.session_key, rp.parent_span_id, rt.trace_id, rm.model_id, re.ended_at_utc, rrd.duration_ms,
        rrc.amount, rrc.currency, rai.agent_instance_id, rerr.message AS error_message,
        ref.failure_count, rcr.correction_rule, rdcw.declared_context_window,
        rrti.token_count AS reported_input, rrto.token_count AS reported_output,
        rrid.response_id, rqid.request_id,
        src.source_kind, src.harness_id AS source_harness_id, src.locator
        """;

    /// <summary>The joins <see cref="HeaderColumns"/> needs. A record always has a source, so that join drops no row.</summary>
    internal const string HeaderFrom = """
        FROM record r
        JOIN source src ON src.source_id = r.source_id
        LEFT JOIN record_response_id rrid ON rrid.span_id = r.span_id
        LEFT JOIN record_request_id rqid ON rqid.span_id = r.span_id
        LEFT JOIN record_session_link rsl ON rsl.span_id = r.span_id
        LEFT JOIN record_parent rp ON rp.span_id = r.span_id
        LEFT JOIN record_trace rt ON rt.span_id = r.span_id
        LEFT JOIN record_model rm ON rm.span_id = r.span_id
        LEFT JOIN record_end re ON re.span_id = r.span_id
        LEFT JOIN record_reported_duration rrd ON rrd.span_id = r.span_id
        LEFT JOIN record_reported_cost rrc ON rrc.span_id = r.span_id
        LEFT JOIN record_agent_instance rai ON rai.span_id = r.span_id
        LEFT JOIN record_error rerr ON rerr.span_id = r.span_id
        LEFT JOIN record_edit_failure ref ON ref.span_id = r.span_id
        LEFT JOIN record_correction_rule rcr ON rcr.span_id = r.span_id
        LEFT JOIN record_declared_context_window rdcw ON rdcw.span_id = r.span_id
        LEFT JOIN record_reported_total rrti ON rrti.span_id = r.span_id AND rrti.direction = 'input'
        LEFT JOIN record_reported_total rrto ON rrto.span_id = r.span_id AND rrto.direction = 'output'
        """;

    /// <summary>The record columns every session figure uses.</summary>
    internal const string FigureColumns = """
        r.span_id, r.harness_id, r.op, r.kind, r.name, r.started_at_utc, r.status,
        rsl.session_key, rp.parent_span_id, rm.model_id, rrc.amount, rrc.currency,
        rrti.token_count AS reported_input, rrto.token_count AS reported_output
        """;

    /// <summary>The joins <see cref="FigureColumns"/> needs. These figures read every record of every session named, so each join left out saves one lookup per record.</summary>
    internal const string FigureJoins = """
        JOIN record_session_link rsl ON rsl.span_id = r.span_id
        LEFT JOIN record_parent rp ON rp.span_id = r.span_id
        LEFT JOIN record_model rm ON rm.span_id = r.span_id
        LEFT JOIN record_reported_cost rrc ON rrc.span_id = r.span_id
        LEFT JOIN record_reported_total rrti ON rrti.span_id = r.span_id AND rrti.direction = 'input'
        LEFT JOIN record_reported_total rrto ON rrto.span_id = r.span_id AND rrto.direction = 'output'
        """;

    /// <summary>Selects the signals of the records that have any.</summary>
    internal const string SignalRows = """
        WITH candidate_spans(span_id) AS (
        SELECT span_id FROM record_error UNION
        SELECT span_id FROM record_edit_failure UNION
        SELECT span_id FROM record_correction UNION
        SELECT span_id FROM record_declared_context_window)
        SELECT sig.span_id, re.message, ref.failure_count, rcr.correction_rule, rdcw.declared_context_window
        FROM candidate_spans sig
        LEFT JOIN record_error re ON re.span_id = sig.span_id
        LEFT JOIN record_edit_failure ref ON ref.span_id = sig.span_id
        LEFT JOIN record_correction_rule rcr ON rcr.span_id = sig.span_id
        LEFT JOIN record_declared_context_window rdcw ON rdcw.span_id = sig.span_id
        """;

    /// <summary>Selects tool definitions with their server and tokenizer.</summary>
    internal const string ToolDefinitionRows = """
        SELECT td.span_id, td.position, td.tool_name, tds.server_name, td.schema_tokens,
        tdt.tokenizer, tdt.is_model_own
        FROM tool_definition td
        LEFT JOIN tool_definition_server tds ON tds.span_id = td.span_id AND tds.position = td.position
        LEFT JOIN tool_definition_tokenizer tdt ON tdt.span_id = td.span_id AND tdt.position = td.position
        """;

    /// <summary>The content part columns <see cref="ReadContentPartColumns"/> reads.</summary>
    internal const string ContentPartColumns = """
        cp.position, cp.bucket, cpt.part_text, cpw.utf8_bytes, cpw.characters, cpw.measured_tokens,
        cprt.token_count, cps.server_name, cpr.role_name, cpres.is_resident, cptr.original_utf8_bytes,
        cpwt.tokenizer, cpwt.is_model_own
        """;

    /// <summary>The joins <see cref="ContentPartColumns"/> needs.</summary>
    internal const string ContentPartFrom = """
        FROM content_part cp
        LEFT JOIN content_part_text cpt ON cpt.span_id = cp.span_id AND cpt.position = cp.position
        LEFT JOIN content_part_withheld cpw ON cpw.span_id = cp.span_id AND cpw.position = cp.position
        LEFT JOIN content_part_withheld_tokenizer cpwt ON cpwt.span_id = cp.span_id AND cpwt.position = cp.position
        LEFT JOIN content_part_reported_tokens cprt ON cprt.span_id = cp.span_id AND cprt.position = cp.position
        LEFT JOIN content_part_server cps ON cps.span_id = cp.span_id AND cps.position = cp.position
        LEFT JOIN content_part_role cpr ON cpr.span_id = cp.span_id AND cpr.position = cp.position
        LEFT JOIN content_part_residency cpres ON cpres.span_id = cp.span_id AND cpres.position = cp.position
        LEFT JOIN content_part_truncation cptr ON cptr.span_id = cp.span_id AND cptr.position = cp.position
        """;

    /// <summary>The tool call columns <see cref="ReadToolCallColumns"/> reads.</summary>
    internal const string ToolCallColumns = """
        tc.call_id, tc.tool_name, tcm.server_name, tcm.server_tool_name,
        tcis.utf8_bytes AS input_utf8_bytes, tcis.characters AS input_characters, tcit.text AS input_text,
        tcif.sha256 AS input_sha256, tcitrc.original_utf8_bytes AS input_original_utf8_bytes,
        tcrs.utf8_bytes AS result_utf8_bytes, tcrs.characters AS result_characters, tcrt.text AS result_text,
        tcrtrc.original_utf8_bytes AS result_original_utf8_bytes,
        tco.succeeded, tce.message AS error_message, tcec.code AS error_code, tcex.exit_code
        """;

    /// <summary>The same columns as <see cref="ToolCallColumns"/> with the input and result text left empty.</summary>
    internal const string ToolCallMetadataColumns = """
        tc.call_id, tc.tool_name, tcm.server_name, tcm.server_tool_name,
        tcis.utf8_bytes AS input_utf8_bytes, tcis.characters AS input_characters, NULL AS input_text,
        tcif.sha256 AS input_sha256, tcitrc.original_utf8_bytes AS input_original_utf8_bytes,
        tcrs.utf8_bytes AS result_utf8_bytes, tcrs.characters AS result_characters, NULL AS result_text,
        tcrtrc.original_utf8_bytes AS result_original_utf8_bytes,
        tco.succeeded, tce.message AS error_message, tcec.code AS error_code, tcex.exit_code
        """;

    /// <summary>The joins <see cref="ToolCallMetadataColumns"/> needs; none is a table that holds text.</summary>
    internal const string ToolCallMetadataFrom = """
        FROM tool_call tc
        LEFT JOIN tool_call_mcp tcm ON tcm.span_id = tc.span_id
        LEFT JOIN tool_call_input_size tcis ON tcis.span_id = tc.span_id
        LEFT JOIN tool_call_input_fingerprint tcif ON tcif.span_id = tc.span_id
        LEFT JOIN tool_call_input_truncation tcitrc ON tcitrc.span_id = tc.span_id
        LEFT JOIN tool_call_result_size tcrs ON tcrs.span_id = tc.span_id
        LEFT JOIN tool_call_result_truncation tcrtrc ON tcrtrc.span_id = tc.span_id
        LEFT JOIN tool_call_outcome tco ON tco.span_id = tc.span_id
        LEFT JOIN tool_call_error tce ON tce.span_id = tc.span_id
        LEFT JOIN tool_call_error_code tcec ON tcec.span_id = tc.span_id
        LEFT JOIN tool_call_exit_code tcex ON tcex.span_id = tc.span_id
        """;

    /// <summary>The joins <see cref="ToolCallColumns"/> needs.</summary>
    internal const string ToolCallFrom = $"""
        {ToolCallMetadataFrom}
        LEFT JOIN tool_call_input_text tcit ON tcit.span_id = tc.span_id
        LEFT JOIN tool_call_result_text tcrt ON tcrt.span_id = tc.span_id
        """;

    /// <summary>Selects agent invocations with the columns <see cref="ReadAgentInvocationColumns"/> reads.</summary>
    internal const string AgentInvocationRows = """
        SELECT ai.span_id, ai.agent_name, ais.spawning_record_id, aio.succeeded, aie.message AS error_message
        FROM agent_invocation ai
        LEFT JOIN agent_invocation_spawn ais ON ais.span_id = ai.span_id
        LEFT JOIN agent_invocation_outcome aio ON aio.span_id = ai.span_id
        LEFT JOIN agent_invocation_error aie ON aie.span_id = ai.span_id
        """;

    internal static CollectedContentPart ReadContentPartColumns(SqliteDataReader reader)
    {
        int position = reader.GetInt32(reader.GetOrdinal("position"));
        ContentBucket bucket = StoredVocabulary.ParseContentBucket(reader.GetString(reader.GetOrdinal("bucket")));
        string? plainText = SqlText.ReadNullableString(reader, "part_text");
        long? wBytes = SqlText.ReadNullableInt64(reader, "utf8_bytes");
        long? wChars = SqlText.ReadNullableInt64(reader, "characters");
        long? wTokens = SqlText.ReadNullableInt64(reader, "measured_tokens");
        string? wTokenizer = SqlText.ReadNullableString(reader, "tokenizer");
        long? wModelOwnRaw = SqlText.ReadNullableInt64(reader, "is_model_own");
        bool wModelOwn = wModelOwnRaw switch
        {
            null => false,
            0L => false,
            1L => true,
            _ => throw new StoredDataException($"Invalid boolean flag '{wModelOwnRaw.Value.ToString(CultureInfo.InvariantCulture)}' in content_part_withheld_tokenizer.is_model_own."),
        };
        if ((wTokenizer is null) != (wModelOwnRaw is null))
        {
            throw new StoredDataException("Partial content_part_withheld_tokenizer row returned.");
        }

        CollectedWithheldText? withheld = wBytes.HasValue && wChars.HasValue && wTokens.HasValue
            ? new CollectedWithheldText(wBytes.Value, wChars.Value, wTokens.Value, wTokenizer, wModelOwn)
            : wBytes.HasValue || wChars.HasValue || wTokens.HasValue
                ? throw new StoredDataException("Partial content_part_withheld row returned.")
                : null;
        long? reportedTokens = SqlText.ReadNullableInt64(reader, "token_count");
        string? server = SqlText.ReadNullableString(reader, "server_name");
        string? role = SqlText.ReadNullableString(reader, "role_name");
        long? residentRaw = SqlText.ReadNullableInt64(reader, "is_resident");
        bool? resident = residentRaw.HasValue
            ? residentRaw.Value switch
            {
                0L => false,
                1L => true,
                _ => throw new StoredDataException($"Invalid boolean flag '{residentRaw.Value.ToString(CultureInfo.InvariantCulture)}' in content_part_residency.is_resident."),
            }
            : null;
        long? originalBytes = SqlText.ReadNullableInt64(reader, "original_utf8_bytes");

        return new CollectedContentPart(position, bucket, plainText, withheld, reportedTokens, server, role, resident, originalBytes);
    }

    internal static CollectedToolCall ReadToolCallColumns(SqliteDataReader reader)
    {
        string callId = reader.GetString(reader.GetOrdinal("call_id"));
        string toolName = reader.GetString(reader.GetOrdinal("tool_name"));
        string? mcpServer = SqlText.ReadNullableString(reader, "server_name");
        string? mcpTool = SqlText.ReadNullableString(reader, "server_tool_name");

        long? inBytes = SqlText.ReadNullableInt64(reader, "input_utf8_bytes");
        long? inChars = SqlText.ReadNullableInt64(reader, "input_characters");
        string? inText = SqlText.ReadNullableString(reader, "input_text");
        string? inSha = SqlText.ReadNullableString(reader, "input_sha256");
        long? inTrunc = SqlText.ReadNullableInt64(reader, "input_original_utf8_bytes");
        CollectedToolContent? input = inBytes.HasValue && inChars.HasValue
            ? new CollectedToolContent(inText, inBytes.Value, inChars.Value, inSha, inTrunc)
            : null;

        long? resBytes = SqlText.ReadNullableInt64(reader, "result_utf8_bytes");
        long? resChars = SqlText.ReadNullableInt64(reader, "result_characters");
        string? resText = SqlText.ReadNullableString(reader, "result_text");
        long? resTrunc = SqlText.ReadNullableInt64(reader, "result_original_utf8_bytes");
        CollectedToolContent? result = resBytes.HasValue && resChars.HasValue
            ? new CollectedToolContent(resText, resBytes.Value, resChars.Value, null, resTrunc)
            : null;

        long? succeededRaw = SqlText.ReadNullableInt64(reader, "succeeded");
        bool? succeeded = succeededRaw.HasValue
            ? succeededRaw.Value switch
            {
                0L => false,
                1L => true,
                _ => throw new StoredDataException($"Invalid boolean flag '{succeededRaw.Value.ToString(CultureInfo.InvariantCulture)}' in tool_call_outcome.succeeded."),
            }
            : null;

        string? errorMsg = SqlText.ReadNullableString(reader, "error_message");
        string? errorCode = SqlText.ReadNullableString(reader, "error_code");
        CollectedError? error = errorMsg is not null ? new CollectedError(errorMsg, errorCode) : null;

        long? exitCode = SqlText.ReadNullableInt64(reader, "exit_code");
        return new CollectedToolCall(callId, toolName, mcpServer, mcpTool, input, result, succeeded, error, exitCode);
    }

    internal static CollectedAgentInvocation ReadAgentInvocationColumns(SqliteDataReader reader)
    {
        string agentName = reader.GetString(reader.GetOrdinal("agent_name"));
        string? spawnId = SqlText.ReadNullableString(reader, "spawning_record_id");
        long? succeededRaw = SqlText.ReadNullableInt64(reader, "succeeded");
        bool? succeeded = succeededRaw.HasValue
            ? succeededRaw.Value switch
            {
                0L => false,
                1L => true,
                _ => throw new StoredDataException($"Invalid boolean flag '{succeededRaw.Value.ToString(CultureInfo.InvariantCulture)}' in agent_invocation_outcome.succeeded."),
            }
            : null;
        string? error = SqlText.ReadNullableString(reader, "error_message");
        return new CollectedAgentInvocation(agentName, spawnId, succeeded, error);
    }
}
