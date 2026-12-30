using System.Text.Json.Nodes;

namespace KyberWeave.Arbiter.Hooks;

/// <summary>The decision documents several Arbiter surfaces share, so one harness's deny shape is written once.</summary>
internal static class HookDecisionDocuments
{
    /// <summary>
    /// The <c>PreToolUse</c> deny Claude Code, Codex, Copilot in VS Code and Factory all read: a
    /// <c>hookSpecificOutput</c> object carrying the event name, the decision and its reason. A plain allow writes
    /// nothing, because an explicit allow would auto-approve the call.
    /// </summary>
    internal static string PreToolUsePermissionDeny(string reason) =>
        new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PreToolUse",
                ["permissionDecision"] = "deny",
                ["permissionDecisionReason"] = reason,
            },
        }.ToJsonString();

    /// <summary>
    /// The same answer with <c>systemMessage</c> added where the harness reads <c>hookSpecificOutput</c>: there
    /// <c>permissionDecisionReason</c> reaches the model only, and <c>systemMessage</c> is what the user sees. Any
    /// other shape is returned as it is.
    /// </summary>
    /// <param name="document">A decision document.</param>
    /// <param name="message">What the user should see.</param>
    internal static string WithUserMessage(string document, string message)
    {
        if (JsonNode.Parse(document) is not JsonObject answer || !answer.ContainsKey("hookSpecificOutput"))
        {
            return document;
        }

        answer["systemMessage"] = message;
        return answer.ToJsonString();
    }

    /// <summary>The <c>PreToolUse</c> allow that replaces the call's complete input.</summary>
    /// <param name="updatedInput">The input to run instead, every field included.</param>
    internal static string PreToolUseAllow(JsonObject updatedInput) =>
        new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PreToolUse",
                ["permissionDecision"] = "allow",
                ["updatedInput"] = updatedInput,
            },
        }.ToJsonString();

    /// <summary>The <c>PreToolUse</c> allow that carries a visible note, and the replaced input when there is one.</summary>
    /// <param name="note">The note.</param>
    /// <param name="updatedInput">The input to run instead, or null to leave the call as it is.</param>
    internal static string PreToolUseAllowNote(string note, JsonObject? updatedInput)
    {
        JsonObject output = new()
        {
            ["hookEventName"] = "PreToolUse",
            ["permissionDecision"] = "allow",
            ["permissionDecisionReason"] = note,
        };
        if (updatedInput is not null)
        {
            output["updatedInput"] = updatedInput;
        }

        return new JsonObject { ["hookSpecificOutput"] = output }.ToJsonString();
    }

    /// <summary>The <c>PostToolUse</c> answer that adds a note to what the dispatching agent reads.</summary>
    /// <param name="note">The note.</param>
    internal static string PostToolUseContext(string note) =>
        new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PostToolUse",
                ["additionalContext"] = note,
            },
        }.ToJsonString();

    /// <summary>The top-level block with its reason.</summary>
    /// <param name="reason">Why the call is blocked.</param>
    internal static string Block(string reason) =>
        new JsonObject
        {
            ["decision"] = "block",
            ["reason"] = reason,
        }.ToJsonString();

    /// <summary>The flat permission deny the Copilot CLI schema reads.</summary>
    /// <param name="reason">Why the call is denied.</param>
    internal static string PermissionDeny(string reason) =>
        new JsonObject
        {
            ["permissionDecision"] = "deny",
            ["permissionDecisionReason"] = reason,
        }.ToJsonString();
}
