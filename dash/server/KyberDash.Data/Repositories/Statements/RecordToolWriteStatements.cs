using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Stores a tool call.</summary>
[StoreSql("INSERT INTO tool_call (span_id, call_id, tool_name) VALUES ($spanId, $callId, $toolName);")]
internal sealed record InsertToolCall : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call", "span_id", value); }

    /// <summary>Id of the call.</summary>
    public required string CallId { get; init => field = StoreValue.Text("tool_call", "call_id", value); }

    /// <summary>Name of the tool.</summary>
    public required string ToolName { get; init => field = StoreValue.Text("tool_call", "tool_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$callId", SqliteType.Text).Value = CallId;
        parameters.Add("$toolName", SqliteType.Text).Value = ToolName;
    }
}

/// <summary>Stores the server a tool call went to.</summary>
[StoreSql("INSERT INTO tool_call_mcp (span_id, server_name, server_tool_name) VALUES ($spanId, $serverName, $serverToolName);")]
internal sealed record InsertToolCallMcp : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_mcp", "span_id", value); }

    /// <summary>Name of the server.</summary>
    public required string ServerName { get; init => field = StoreValue.Text("tool_call_mcp", "server_name", value); }

    /// <summary>Name of the tool on that server.</summary>
    public required string ServerToolName { get; init => field = StoreValue.Text("tool_call_mcp", "server_tool_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$serverName", SqliteType.Text).Value = ServerName;
        parameters.Add("$serverToolName", SqliteType.Text).Value = ServerToolName;
    }
}

/// <summary>Stores the size of a tool call's input.</summary>
[StoreSql("INSERT INTO tool_call_input_size (span_id, utf8_bytes, characters) VALUES ($spanId, $utf8Bytes, $characters);")]
internal sealed record InsertToolCallInputSize : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_input_size", "span_id", value); }

    /// <summary>Size in bytes.</summary>
    public required long Utf8Bytes { get; init; }

    /// <summary>Size in characters.</summary>
    public required long Characters { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$utf8Bytes", SqliteType.Integer).Value = Utf8Bytes;
        parameters.Add("$characters", SqliteType.Integer).Value = Characters;
    }
}

/// <summary>Stores the hash of a tool call's input.</summary>
[StoreSql("INSERT INTO tool_call_input_fingerprint (span_id, sha256) VALUES ($spanId, $sha256);")]
internal sealed record InsertToolCallInputFingerprint : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_input_fingerprint", "span_id", value); }

    /// <summary>SHA-256 of the whole text.</summary>
    public required string Sha256 { get; init => field = StoreValue.Text("tool_call_input_fingerprint", "sha256", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$sha256", SqliteType.Text).Value = Sha256;
    }
}

/// <summary>Stores the text of a tool call's input.</summary>
[StoreSql("INSERT INTO tool_call_input_text (span_id, text) VALUES ($spanId, $text);")]
internal sealed record InsertToolCallInputText : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_input_text", "span_id", value); }

    /// <summary>The text.</summary>
    public required string Text { get; init => field = StoreValue.Text("tool_call_input_text", "text", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$text", SqliteType.Text).Value = Text;
    }
}

/// <summary>Stores the size of a tool call's input before it was cut.</summary>
[StoreSql("INSERT INTO tool_call_input_truncation (span_id, original_utf8_bytes) VALUES ($spanId, $originalUtf8Bytes);")]
internal sealed record InsertToolCallInputTruncation : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_input_truncation", "span_id", value); }

    /// <summary>Size in bytes before the cut.</summary>
    public required long OriginalUtf8Bytes { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$originalUtf8Bytes", SqliteType.Integer).Value = OriginalUtf8Bytes;
    }
}

/// <summary>Stores the size of a tool call's result.</summary>
[StoreSql("INSERT INTO tool_call_result_size (span_id, utf8_bytes, characters) VALUES ($spanId, $utf8Bytes, $characters);")]
internal sealed record InsertToolCallResultSize : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_result_size", "span_id", value); }

    /// <summary>Size in bytes.</summary>
    public required long Utf8Bytes { get; init; }

    /// <summary>Size in characters.</summary>
    public required long Characters { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$utf8Bytes", SqliteType.Integer).Value = Utf8Bytes;
        parameters.Add("$characters", SqliteType.Integer).Value = Characters;
    }
}

/// <summary>Stores the text of a tool call's result.</summary>
[StoreSql("INSERT INTO tool_call_result_text (span_id, text) VALUES ($spanId, $text);")]
internal sealed record InsertToolCallResultText : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_result_text", "span_id", value); }

    /// <summary>The text.</summary>
    public required string Text { get; init => field = StoreValue.Text("tool_call_result_text", "text", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$text", SqliteType.Text).Value = Text;
    }
}

/// <summary>Stores the size of a tool call's result before it was cut.</summary>
[StoreSql("INSERT INTO tool_call_result_truncation (span_id, original_utf8_bytes) VALUES ($spanId, $originalUtf8Bytes);")]
internal sealed record InsertToolCallResultTruncation : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_result_truncation", "span_id", value); }

    /// <summary>Size in bytes before the cut.</summary>
    public required long OriginalUtf8Bytes { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$originalUtf8Bytes", SqliteType.Integer).Value = OriginalUtf8Bytes;
    }
}

/// <summary>Stores whether a tool call succeeded.</summary>
[StoreSql("INSERT INTO tool_call_outcome (span_id, succeeded) VALUES ($spanId, $succeeded);")]
internal sealed record InsertToolCallOutcome : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_outcome", "span_id", value); }

    /// <summary>Whether it succeeded.</summary>
    public required bool Succeeded { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$succeeded", SqliteType.Integer).Value = Succeeded;
    }
}

/// <summary>Stores the error of a tool call.</summary>
[StoreSql("INSERT INTO tool_call_error (span_id, message) VALUES ($spanId, $message);")]
internal sealed record InsertToolCallError : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_error", "span_id", value); }

    /// <summary>The error message.</summary>
    public required string Message { get; init => field = StoreValue.Text("tool_call_error", "message", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$message", SqliteType.Text).Value = Message;
    }
}

/// <summary>Stores the error code of a tool call.</summary>
[StoreSql("INSERT INTO tool_call_error_code (span_id, code) VALUES ($spanId, $code);")]
internal sealed record InsertToolCallErrorCode : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_error_code", "span_id", value); }

    /// <summary>The error code.</summary>
    public required string Code { get; init => field = StoreValue.Text("tool_call_error_code", "code", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$code", SqliteType.Text).Value = Code;
    }
}

/// <summary>Stores the exit code of a tool call.</summary>
[StoreSql("INSERT INTO tool_call_exit_code (span_id, exit_code) VALUES ($spanId, $exitCode);")]
internal sealed record InsertToolCallExitCode : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_call_exit_code", "span_id", value); }

    /// <summary>The exit code.</summary>
    public required long ExitCode { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$exitCode", SqliteType.Integer).Value = ExitCode;
    }
}

/// <summary>Stores the start of another agent.</summary>
[StoreSql("INSERT INTO agent_invocation (span_id, agent_name) VALUES ($spanId, $agentName);")]
internal sealed record InsertAgentInvocation : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("agent_invocation", "span_id", value); }

    /// <summary>Name of the agent.</summary>
    public required string AgentName { get; init => field = StoreValue.Text("agent_invocation", "agent_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$agentName", SqliteType.Text).Value = AgentName;
    }
}

/// <summary>Stores the call that started an agent.</summary>
[StoreSql("INSERT INTO agent_invocation_spawn (span_id, spawning_record_id) VALUES ($spanId, $spawningRecordId);")]
internal sealed record InsertAgentInvocationSpawn : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("agent_invocation_spawn", "span_id", value); }

    /// <summary>Id of the call.</summary>
    public required string SpawningRecordId { get; init => field = StoreValue.Text("agent_invocation_spawn", "spawning_record_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$spawningRecordId", SqliteType.Text).Value = SpawningRecordId;
    }
}

/// <summary>Stores whether an agent succeeded.</summary>
[StoreSql("INSERT INTO agent_invocation_outcome (span_id, succeeded) VALUES ($spanId, $succeeded);")]
internal sealed record InsertAgentInvocationOutcome : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("agent_invocation_outcome", "span_id", value); }

    /// <summary>Whether it succeeded.</summary>
    public required bool Succeeded { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$succeeded", SqliteType.Integer).Value = Succeeded;
    }
}

/// <summary>Stores the error of an agent.</summary>
[StoreSql("INSERT INTO agent_invocation_error (span_id, message) VALUES ($spanId, $message);")]
internal sealed record InsertAgentInvocationError : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("agent_invocation_error", "span_id", value); }

    /// <summary>The error message.</summary>
    public required string Message { get; init => field = StoreValue.Text("agent_invocation_error", "message", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$message", SqliteType.Text).Value = Message;
    }
}
