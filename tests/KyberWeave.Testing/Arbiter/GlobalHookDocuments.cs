using System.Text;
using System.Text.Json.Nodes;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// The agent files and dispatch payloads of the user-level hook tests, shared by the in-memory scenario and the one
/// that runs the real command.
/// </summary>
internal static class GlobalHookDocuments
{
    /// <summary>An agent or skill file whose frontmatter carries the given hook entries.</summary>
    internal static string HookDocument(string name, string command, params (string Event, string Matcher)[] entries)
    {
        StringBuilder document = new();
        document.Append("---\n");
        document.Append("name: ").Append(name).Append('\n');
        document.Append("description: Fixture for the user-level Arbiter hook.\n");
        document.Append("hooks:\n");
        foreach (IGrouping<string, (string Event, string Matcher)> group in entries.GroupBy(entry => entry.Event, StringComparer.Ordinal))
        {
            document.Append("  ").Append(group.Key).Append(":\n");
            foreach ((string Event, string Matcher) entry in group)
            {
                document.Append("    - matcher: \"").Append(entry.Matcher).Append("\"\n");
                document.Append("      hooks:\n");
                document.Append("        - type: command\n");
                document.Append("          command: \"").Append(command).Append("\"\n");
            }
        }

        document.Append("---\n\nFixture body.\n");
        return document.ToString();
    }

    /// <summary>A hook payload fixture placed in the project at <paramref name="root"/>, with the row's own edits applied.</summary>
    /// <param name="fixture">The fixture's JSON.</param>
    /// <param name="root">The project the event reports as its working directory.</param>
    /// <param name="edit">Sets the fields a row needs changed.</param>
    internal static string Payload(string fixture, string root, Action<JsonObject> edit)
    {
        JsonObject payload = JsonNode.Parse(fixture)!.AsObject();
        payload["cwd"] = root;
        payload["transcript_path"] = Path.Combine(root, "transcript.jsonl");
        edit(payload);
        return payload.ToJsonString();
    }

    /// <summary>Turns a dispatch payload into the named dispatch. A null agent type is the main thread.</summary>
    internal static void ApplyDispatch(JsonObject payload, string toolUseId, string? agentType, string subagentType, string prompt)
    {
        if (agentType is null)
        {
            payload.Remove("agent_type");
        }
        else
        {
            payload["agent_type"] = agentType;
        }

        payload["tool_use_id"] = toolUseId;
        JsonObject toolInput = payload["tool_input"]!.AsObject();
        toolInput["subagent_type"] = subagentType;
        toolInput["prompt"] = prompt;
    }
}
