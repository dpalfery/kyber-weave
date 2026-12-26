using System.Text.Json;
using System.Text.Json.Nodes;

namespace KyberWeave.Arbiter.Hooks;

/// <summary>
/// The dispatch input a hook answers with: a copy of the event's <c>tool_input</c>, or the engine's rewrite of it,
/// with one field replaced and every other field kept in place.
/// </summary>
internal static class HookToolInput
{
    /// <summary>The event's <c>tool_input</c> object; an event without one is malformed.</summary>
    /// <param name="payload">The hook event.</param>
    /// <param name="harness">The harness name the message gives.</param>
    internal static JsonElement Require(JsonElement payload, string harness)
    {
        if (payload.TryGetProperty("tool_input", out JsonElement toolInput)
            && toolInput.ValueKind == JsonValueKind.Object)
        {
            return toolInput;
        }

        throw new InvalidOperationException(
            $"Malformed {harness} hook event: the tool event carries no tool_input object.");
    }

    /// <summary>A copy of <paramref name="toolInput"/> with <paramref name="field"/> set to <paramref name="value"/>.</summary>
    /// <param name="toolInput">The dispatch's tool input.</param>
    /// <param name="harness">The harness name a malformed input's message gives.</param>
    /// <param name="field">The field to replace.</param>
    /// <param name="value">The text to write.</param>
    internal static JsonObject With(JsonElement toolInput, string harness, string field, string value)
    {
        JsonObject updated = JsonNode.Parse(toolInput.GetRawText()) as JsonObject
            ?? throw new InvalidOperationException(
                $"Malformed {harness} hook event: tool_input is not a JSON object.");
        updated[field] = value;
        return updated;
    }

    /// <summary>The input the engine rewrote, with the inserted prompt in place of the rewritten one when there is one.</summary>
    /// <param name="rewrittenInputJson">The engine's rewritten input.</param>
    /// <param name="insertedPrompt">The prompt the hook built, or null to keep the engine's.</param>
    /// <param name="promptField">The field the harness carries the prompt in.</param>
    internal static JsonObject FromRewrite(string rewrittenInputJson, string? insertedPrompt, string promptField)
    {
        JsonNode rewritten;
        try
        {
            rewritten = JsonNode.Parse(rewrittenInputJson)
                ?? throw new InvalidOperationException("Rewritten input parsed to null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"Hook engine returned invalid rewritten input JSON: {ex.Message}", ex);
        }

        if (rewritten is not JsonObject updated)
        {
            throw new InvalidOperationException(
                "Hook engine rewritten input must be a JSON object.");
        }

        if (insertedPrompt is not null)
        {
            updated[promptField] = insertedPrompt;
        }

        return updated;
    }
}
