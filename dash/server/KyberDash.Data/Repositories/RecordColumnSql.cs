using System.Globalization;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>The column lists for tool calls, content parts and agent invocations, each beside the code that reads its row.</summary>
internal static class RecordColumnSql
{
    /// <summary>Builds the predicate keeping the rows of one session's records.</summary>
    /// <param name="alias">Alias of a table with a <c>span_id</c> column.</param>
    /// <param name="sessionMarker">Marker the session key is bound to.</param>
    /// <returns>The predicate.</returns>
    /// <remarks>
    /// <c>IN</c> lets SQLite start from the session's index entries. The equivalent correlated
    /// <c>EXISTS</c> visits every record in the store to find one session's.
    /// </remarks>
    internal static string InSession(string alias, string sessionMarker) =>
        $"{alias}.span_id IN (SELECT rsl.span_id FROM record_session_link rsl WHERE rsl.session_key = {sessionMarker})";

    internal static string BuildContentPartColumns(string alias) =>
        $"{alias}.position, {alias}.bucket, " +
        "cpt.part_text, " +
        "cpw.utf8_bytes, " +
        "cpw.characters, " +
        "cpw.measured_tokens, " +
        "cprt.token_count, " +
        "cps.server_name, " +
        "cpr.role_name, " +
        "cpres.is_resident, " +
        "cptr.original_utf8_bytes, " +
        "cpwt.tokenizer, " +
        "cpwt.is_model_own";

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

    internal static string BuildToolCallColumns(string alias) =>
        $"{alias}.call_id, {alias}.tool_name, " +
        "tcm.server_name, " +
        "tcm.server_tool_name, " +
        "tcis.utf8_bytes AS input_utf8_bytes, " +
        "tcis.characters AS input_characters, " +
        "tcit.text AS input_text, " +
        "tcif.sha256 AS input_sha256, " +
        "tcitrc.original_utf8_bytes AS input_original_utf8_bytes, " +
        "tcrs.utf8_bytes AS result_utf8_bytes, " +
        "tcrs.characters AS result_characters, " +
        "tcrt.text AS result_text, " +
        "tcrtrc.original_utf8_bytes AS result_original_utf8_bytes, " +
        "tco.succeeded, " +
        "tce.message AS error_message, " +
        "tcec.code AS error_code, " +
        "tcex.exit_code";

    /// <summary>
    /// Tool-call columns without the two content-bearing text expressions, in the same shape as
    /// <see cref="BuildToolCallColumns"/> so both parses share one reader.
    /// </summary>
    internal static string BuildToolCallMetadataColumns(string alias) =>
        $"{alias}.call_id, {alias}.tool_name, " +
        "tcm.server_name, " +
        "tcm.server_tool_name, " +
        "tcis.utf8_bytes AS input_utf8_bytes, " +
        "tcis.characters AS input_characters, " +
        "NULL AS input_text, " +
        "tcif.sha256 AS input_sha256, " +
        "tcitrc.original_utf8_bytes AS input_original_utf8_bytes, " +
        "tcrs.utf8_bytes AS result_utf8_bytes, " +
        "tcrs.characters AS result_characters, " +
        "NULL AS result_text, " +
        "tcrtrc.original_utf8_bytes AS result_original_utf8_bytes, " +
        "tco.succeeded, " +
        "tce.message AS error_message, " +
        "tcec.code AS error_code, " +
        "tcex.exit_code";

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

    internal static string BuildAgentInvocationColumns(string alias) =>
        $"{alias}.agent_name, " +
        "ais.spawning_record_id, " +
        "aio.succeeded, " +
        "aie.message AS error_message";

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
