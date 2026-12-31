using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;

namespace KyberDash.Data.Repositories;

/// <summary>The statements that store a record's tool call and the agent it started.</summary>
internal static class RecordToolSql
{
    internal static void AppendToolCall(List<IStoreStatement> batch, string spanId, CollectedToolCall? tool)
    {
        if (tool is null)
        {
            return;
        }

        batch.Add(new InsertToolCall { SpanId = spanId, CallId = tool.CallId, ToolName = tool.ToolName });
        SqlText.RequireMatchedPair(
            tool.McpServerName is not null,
            tool.McpToolName is not null,
            "tool_call_mcp",
            "server_name",
            "server_tool_name");
        if (tool.McpServerName is not null && tool.McpToolName is not null)
        {
            batch.Add(new InsertToolCallMcp { SpanId = spanId, ServerName = tool.McpServerName, ServerToolName = tool.McpToolName });
        }

        AppendInput(batch, spanId, tool.Input);
        AppendResult(batch, spanId, tool.Result);
        if (tool.Succeeded is bool succeeded)
        {
            batch.Add(new InsertToolCallOutcome { SpanId = spanId, Succeeded = succeeded });
        }

        if (tool.Error is not null)
        {
            batch.Add(new InsertToolCallError { SpanId = spanId, Message = tool.Error.Message });
            if (tool.Error.Code is not null)
            {
                batch.Add(new InsertToolCallErrorCode { SpanId = spanId, Code = tool.Error.Code });
            }
        }

        if (tool.ExitCode is long exitCode)
        {
            batch.Add(new InsertToolCallExitCode { SpanId = spanId, ExitCode = exitCode });
        }
    }

    internal static void AppendAgentInvocation(List<IStoreStatement> batch, string spanId, CollectedAgentInvocation? agent)
    {
        if (agent is null)
        {
            return;
        }

        batch.Add(new InsertAgentInvocation { SpanId = spanId, AgentName = agent.AgentName });
        if (agent.SpawningCallId is not null)
        {
            batch.Add(new InsertAgentInvocationSpawn { SpanId = spanId, SpawningRecordId = agent.SpawningCallId });
        }

        if (agent.Succeeded is bool succeeded)
        {
            batch.Add(new InsertAgentInvocationOutcome { SpanId = spanId, Succeeded = succeeded });
        }

        if (agent.Error is not null)
        {
            batch.Add(new InsertAgentInvocationError { SpanId = spanId, Message = agent.Error });
        }
    }

    private static void AppendInput(List<IStoreStatement> batch, string spanId, CollectedToolContent? input)
    {
        if (input is null)
        {
            return;
        }

        batch.Add(new InsertToolCallInputSize { SpanId = spanId, Utf8Bytes = input.Utf8Bytes, Characters = input.Characters });
        if (input.Sha256Fingerprint is not null)
        {
            batch.Add(new InsertToolCallInputFingerprint { SpanId = spanId, Sha256 = input.Sha256Fingerprint });
        }

        if (input.PlainText is not null)
        {
            batch.Add(new InsertToolCallInputText { SpanId = spanId, Text = input.PlainText });
        }

        if (input.OriginalUtf8BytesWhenTruncated is long originalBytes)
        {
            batch.Add(new InsertToolCallInputTruncation { SpanId = spanId, OriginalUtf8Bytes = originalBytes });
        }
    }

    private static void AppendResult(List<IStoreStatement> batch, string spanId, CollectedToolContent? result)
    {
        if (result is null)
        {
            return;
        }

        batch.Add(new InsertToolCallResultSize { SpanId = spanId, Utf8Bytes = result.Utf8Bytes, Characters = result.Characters });
        if (result.PlainText is not null)
        {
            batch.Add(new InsertToolCallResultText { SpanId = spanId, Text = result.PlainText });
        }

        if (result.OriginalUtf8BytesWhenTruncated is long originalBytes)
        {
            batch.Add(new InsertToolCallResultTruncation { SpanId = spanId, OriginalUtf8Bytes = originalBytes });
        }
    }
}
