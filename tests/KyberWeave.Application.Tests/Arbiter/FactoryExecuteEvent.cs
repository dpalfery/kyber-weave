using System.Text.Json;

namespace KyberWeave.Tests.Arbiter;

/// <summary>The PreToolUse event Factory sends before it runs a shell command.</summary>
internal static class FactoryExecuteEvent
{
    /// <summary>The event for <paramref name="command"/>, run by the session named <paramref name="sessionId"/>.</summary>
    internal static string Json(string command, string sessionId) => JsonSerializer.Serialize(new
    {
        session_id = sessionId,
        hook_event_name = "PreToolUse",
        tool_name = "Execute",
        tool_input = new { command, summary = "run", riskLevel = "low" },
        cwd = "/kw/repo",
    });
}
