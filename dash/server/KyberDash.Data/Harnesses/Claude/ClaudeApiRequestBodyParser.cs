using System.Text.Json;
using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Data.Harnesses.Claude;

/// <summary>
/// One request content piece the Claude Code API request body carries, before it is measured.
/// </summary>
/// <param name="Bucket">Canonical content bucket the piece supplies.</param>
/// <param name="Text">The piece's text or placeholder.</param>
/// <param name="Role">Message role when the sender labelled one (<c>system</c>, <c>user</c>, <c>assistant</c>).</param>
/// <param name="Server">MCP server the sender attributed to a tool definition, when present.</param>
public record ClaudeRequestBodyPart(
    ContentBucket Bucket,
    string Text,
    string? Role = null,
    string? Server = null);

/// <summary>
/// The parsed content of a Claude Code <c>api_request_body</c> event.
/// </summary>
/// <param name="Parts">System-prompt, conversation and tool-result pieces the body carries, in request order.</param>
/// <param name="ToolDefinitions">The tool schemas the body advertised, measured from their own JSON text.</param>
/// <param name="FailureReason">
/// Why the body yielded no parts when the failure is the sender's, or <see langword="null"/> when the body
/// parsed (including a well-formed body that legitimately carries nothing).
/// </param>
public record ClaudeApiRequestBody(
    IReadOnlyList<ClaudeRequestBodyPart> Parts,
    IReadOnlyList<CollectedToolDefinition> ToolDefinitions,
    string? FailureReason);

/// <summary>
/// Parses a Claude Code API request body into system-prompt, conversation, tool-result and tool-definition
/// content. The raw body is treated as an opaque boundary: only the observed <c>system</c>, <c>tools</c> and
/// <c>messages</c> fields are interpreted.
/// </summary>
public static class ClaudeApiRequestBodyParser
{
    private const string TruncatedReason =
        "The Claude Code request body was likely truncated at the sender limit. Set CLAUDE_CODE_OTEL_CONTENT_MAX_LENGTH to raise it.";

    private const string MalformedReason =
        "The Claude Code request body did not parse as JSON — the sender emitted something that was never a request document, so there is nothing to reassemble.";

    /// <summary>Parses <paramref name="body"/> and measures its tool schemas under <paramref name="model"/>.</summary>
    /// <param name="body">The raw request JSON, when the sender emitted it inline.</param>
    /// <param name="model">Model the request was sent to, or <see langword="null"/> when unknown.</param>
    /// <returns>The parsed content, or a sender-failure reason.</returns>
    public static ClaudeApiRequestBody Parse(string? body, string? model)
    {
        JsonElement root = ParseRoot(body, out string? failure);
        if (failure is not null)
        {
            return new ClaudeApiRequestBody([], [], failure);
        }

        List<ClaudeRequestBodyPart> parts = [];
        List<CollectedToolDefinition> tools = [];

        ReadSystem(root, parts);
        ReadTools(root, model, tools);
        ReadMessages(root, parts);

        return new ClaudeApiRequestBody(parts, tools, null);
    }

    /// <summary>
    /// Classifies a body that failed to parse: a body cut at the sender limit parses once its open
    /// strings and brackets are closed, while garbage shaped like a document never does.
    /// </summary>
    /// <param name="body">The raw request body text.</param>
    /// <returns>The sender-failure reason for a body that does not parse; malformed when it never could.</returns>
    public static string MalformedBodyReason(string body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return ParsesWithClosersRestored(body.Trim()) ? TruncatedReason : MalformedReason;
    }

    private static JsonElement ParseRoot(string? body, out string? failure)
    {
        failure = null;
        if (string.IsNullOrWhiteSpace(body))
        {
            failure = "The Claude Code api_request_body event carried no request body.";
            return default;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement.Clone();
            if (root.ValueKind != JsonValueKind.Object)
            {
                failure = MalformedReason;
            }

            return root;
        }
        catch (JsonException)
        {
            failure = MalformedBodyReason(body);
            return default;
        }
    }

    private static void ReadSystem(JsonElement root, List<ClaudeRequestBodyPart> parts)
    {
        if (!root.TryGetProperty("system", out JsonElement system))
        {
            return;
        }

        if (system.ValueKind == JsonValueKind.String)
        {
            AddPart(parts, ContentBucket.SystemPrompt, system.GetString());
            return;
        }

        if (system.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (JsonElement block in system.EnumerateArray())
        {
            if (block.ValueKind == JsonValueKind.Object && ReadString(block, "text") is { } text)
            {
                AddPart(parts, ContentBucket.SystemPrompt, text);
            }
        }
    }

    private static void ReadTools(JsonElement root, string? model, List<CollectedToolDefinition> tools)
    {
        if (!root.TryGetProperty("tools", out JsonElement advertised) || advertised.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (JsonElement tool in advertised.EnumerateArray())
        {
            if (tool.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            // The store refuses blank and JSON-shaped names, and one refused tool would fail the whole attach.
            if (HarnessJson.SafeOptionalText(ReadString(tool, "name")) is not { } name)
            {
                continue;
            }

            string? server = HarnessJson.SafeOptionalText(ReadString(tool, "server"))
                ?? ClaudeTranscriptMapper.ParseMcpToolNames(name).ServerName;
            tools.Add(ClaudeToolDefinitions.Measure(tools.Count, name, tool.GetRawText(), server, model));
        }
    }

    private static void ReadMessages(JsonElement root, List<ClaudeRequestBodyPart> parts)
    {
        if (!root.TryGetProperty("messages", out JsonElement messages) || messages.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (JsonElement message in messages.EnumerateArray())
        {
            if (message.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? role = MessageRole(ReadString(message, "role"));
            if (!message.TryGetProperty("content", out JsonElement content))
            {
                continue;
            }

            if (content.ValueKind == JsonValueKind.String)
            {
                AddPart(parts, ContentBucket.ConversationHistory, content.GetString(), role);
                continue;
            }

            if (content.ValueKind != JsonValueKind.Array)
            {
                // A message with no readable content list is still turn evidence: keep it verbatim.
                AddPart(parts, ContentBucket.ConversationHistory, message.GetRawText(), role);
                continue;
            }

            foreach (JsonElement block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? text = ContentBlockText(block);
                if (text is null)
                {
                    continue;
                }

                ContentBucket bucket = ReadString(block, "type") == "tool_result"
                    ? ContentBucket.ToolResultContent
                    : ContentBucket.ConversationHistory;
                AddPart(parts, bucket, text, role);
            }
        }
    }

    /// <summary>
    /// The text one message content block contributes, or <see langword="null"/> when it contributes none.
    /// Thinking blocks contribute nothing; an image or document collapses to its placeholder because the
    /// bytes are payload, never content.
    /// </summary>
    private static string? ContentBlockText(JsonElement block)
    {
        string? type = ReadString(block, "type");
        if (type is "thinking" or "redacted_thinking")
        {
            return null;
        }

        if (type is "image" or "document")
        {
            return $"[{type} block]";
        }

        if (ReadString(block, "text") is { } text)
        {
            return text;
        }

        if (block.TryGetProperty("content", out JsonElement content))
        {
            if (content.ValueKind == JsonValueKind.String)
            {
                return content.GetString();
            }

            if (content.ValueKind == JsonValueKind.Array)
            {
                List<string> nested = [];
                foreach (JsonElement sub in content.EnumerateArray())
                {
                    if (sub.ValueKind == JsonValueKind.Object && ContentBlockText(sub) is { } nestedText)
                    {
                        nested.Add(nestedText);
                    }
                }

                if (nested.Count > 0)
                {
                    return string.Join('\n', nested);
                }
            }
        }

        if (block.TryGetProperty("source", out JsonElement source)
            && source.ValueKind == JsonValueKind.Object
            && source.TryGetProperty("data", out JsonElement sourceData)
            && sourceData.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            return $"[{(type is null || string.IsNullOrWhiteSpace(type) ? "binary" : type)} block]";
        }

        return block.GetRawText();
    }

    private static string? MessageRole(string? role) =>
        role is "system" or "user" or "assistant" ? role : null;

    private static void AddPart(List<ClaudeRequestBodyPart> parts, ContentBucket bucket, string? text, string? role = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        parts.Add(new ClaudeRequestBodyPart(bucket, text, role));
    }

    private static string? ReadString(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out JsonElement el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static bool ParsesWithClosersRestored(string body)
    {
        List<char> closers = [];
        bool inString = false;
        bool escaped = false;
        foreach (char ch in body)
        {
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (ch == '\\')
                {
                    escaped = true;
                }
                else if (ch == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (ch == '"')
            {
                inString = true;
            }
            else if (ch is '{' or '[')
            {
                closers.Add(ch == '{' ? '}' : ']');
            }
            else if (ch is '}' or ']')
            {
                if (closers.Count == 0)
                {
                    return false;
                }

                closers.RemoveAt(closers.Count - 1);
            }
        }

        if (closers.Count == 0 && !inString)
        {
            return false;
        }

        string completed = inString ? body + '"' : body;
        for (int i = closers.Count - 1; i >= 0; i--)
        {
            completed += closers[i];
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(completed);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
