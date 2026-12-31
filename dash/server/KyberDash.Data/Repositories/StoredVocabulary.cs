using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>The word the store keeps for each value of a closed set, in both directions.</summary>
internal static class StoredVocabulary
{
    internal static string FormatSourceKind(SourceKind kind) => kind switch
    {
        SourceKind.File => "file",
        SourceKind.Otlp => "otlp",
        _ => throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, $"Unsupported SourceKind '{kind}'."),
    };

    internal static string FormatRecordOp(RecordOp op) => op switch
    {
        RecordOp.LlmInvoke => "llm.invoke",
        RecordOp.ToolInvoke => "tool.invoke",
        RecordOp.AgentInvoke => "agent.invoke",
        RecordOp.Unspecified => "unspecified",
        _ => throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, $"Unsupported RecordOp '{op}'."),
    };

    internal static string FormatRecordKind(RecordKind kind) => kind switch
    {
        RecordKind.Unspecified => "unspecified",
        RecordKind.Internal => "internal",
        RecordKind.Server => "server",
        RecordKind.Client => "client",
        RecordKind.Producer => "producer",
        RecordKind.Consumer => "consumer",
        _ => throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, $"Unsupported RecordKind '{kind}'."),
    };

    internal static string FormatRecordStatus(RecordStatus status) => status switch
    {
        RecordStatus.Unset => "unset",
        RecordStatus.Ok => "ok",
        RecordStatus.Error => "error",
        RecordStatus.Unspecified => "unspecified",
        _ => throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, $"Unsupported RecordStatus '{status}'."),
    };

    internal static string FormatTokenClass(TokenClass tokenClass) => tokenClass switch
    {
        TokenClass.Input => "input",
        TokenClass.CacheRead => "cache_read",
        TokenClass.CacheWrite => "cache_write",
        TokenClass.Output => "output",
        TokenClass.Reasoning => "reasoning",
        TokenClass.Total => "total",
        _ => throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, $"Unsupported TokenClass '{tokenClass}'."),
    };

    internal static string FormatContentBucket(ContentBucket bucket) => bucket switch
    {
        ContentBucket.SystemPrompt => "system_prompt",
        ContentBucket.ToolDefinitions => "tool_definitions",
        ContentBucket.ToolDefinition => "tool_definition",
        ContentBucket.InstructionContext => "instruction_context",
        ContentBucket.ConversationHistory => "conversation_history",
        ContentBucket.ToolResultContent => "tool_result_content",
        ContentBucket.UserPrompt => "user_prompt",
        ContentBucket.UserMessage => "user_message",
        ContentBucket.Reasoning => "reasoning",
        _ => throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, $"Unsupported ContentBucket '{bucket}'."),
    };

    internal static SourceKind ParseSourceKind(string value) => value switch
    {
        "file" => SourceKind.File,
        "otlp" => SourceKind.Otlp,
        _ => throw new StoredDataException($"Unrecognized source_kind '{value}'."),
    };

    internal static RecordOp ParseRecordOp(string value) => value switch
    {
        "llm.invoke" => RecordOp.LlmInvoke,
        "tool.invoke" => RecordOp.ToolInvoke,
        "agent.invoke" => RecordOp.AgentInvoke,
        "unspecified" => RecordOp.Unspecified,
        _ => throw new StoredDataException($"Unrecognized record.op '{value}'."),
    };

    internal static RecordKind ParseRecordKind(string value) => value switch
    {
        "unspecified" => RecordKind.Unspecified,
        "internal" => RecordKind.Internal,
        "server" => RecordKind.Server,
        "client" => RecordKind.Client,
        "producer" => RecordKind.Producer,
        "consumer" => RecordKind.Consumer,
        _ => throw new StoredDataException($"Unrecognized record.kind '{value}'."),
    };

    internal static RecordStatus ParseRecordStatus(string value) => value switch
    {
        "unset" => RecordStatus.Unset,
        "ok" => RecordStatus.Ok,
        "error" => RecordStatus.Error,
        "unspecified" => RecordStatus.Unspecified,
        _ => throw new StoredDataException($"Unrecognized record.status '{value}'."),
    };

    internal static TokenClass ParseTokenClass(string value) => value switch
    {
        "input" => TokenClass.Input,
        "cache_read" => TokenClass.CacheRead,
        "cache_write" => TokenClass.CacheWrite,
        "output" => TokenClass.Output,
        "reasoning" => TokenClass.Reasoning,
        "total" => TokenClass.Total,
        _ => throw new StoredDataException($"Unrecognized token_class '{value}'."),
    };

    internal static ContentBucket ParseContentBucket(string value) => value switch
    {
        "system_prompt" => ContentBucket.SystemPrompt,
        "tool_definitions" => ContentBucket.ToolDefinitions,
        "tool_definition" => ContentBucket.ToolDefinition,
        "instruction_context" => ContentBucket.InstructionContext,
        "conversation_history" => ContentBucket.ConversationHistory,
        "tool_result_content" => ContentBucket.ToolResultContent,
        "user_prompt" => ContentBucket.UserPrompt,
        "user_message" => ContentBucket.UserMessage,
        "reasoning" => ContentBucket.Reasoning,
        _ => throw new StoredDataException($"Unrecognized content_part.bucket '{value}'."),
    };

    internal static string FormatReportedDirection(ReportedTotalDirection direction) => direction switch
    {
        ReportedTotalDirection.Input => "input",
        ReportedTotalDirection.Output => "output",
        _ => throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, $"Unsupported ReportedTotalDirection '{direction}'."),
    };

    internal static ReportedTotalDirection ParseReportedDirection(string value) => value switch
    {
        "input" => ReportedTotalDirection.Input,
        "output" => ReportedTotalDirection.Output,
        _ => throw new StoredDataException($"Unrecognized record_reported_total.direction '{value}'."),
    };

    internal static string FormatProblemSeverity(ProblemSeverity severity) => severity switch
    {
        ProblemSeverity.Error => "error",
        ProblemSeverity.Warning => "warning",
        _ => throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, $"Unsupported ProblemSeverity '{severity}'."),
    };

    internal static ProblemSeverity ParseProblemSeverityValue(string value)
    {
        if (string.Equals(value, "error", StringComparison.OrdinalIgnoreCase))
        {
            return ProblemSeverity.Error;
        }

        if (string.Equals(value, "warning", StringComparison.OrdinalIgnoreCase))
        {
            return ProblemSeverity.Warning;
        }

        throw new StoredDataException($"Unrecognized ingest_problem.severity '{value}'.");
    }
}
