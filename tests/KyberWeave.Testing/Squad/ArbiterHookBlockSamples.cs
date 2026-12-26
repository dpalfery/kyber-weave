using System.Text.Json.Nodes;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;

namespace KyberWeave.Testing.Squad;

/// <summary>The Arbiter hook entries and blocks the owned-block tests install, spelled out rather than rendered.</summary>
internal static class ArbiterHookBlockSamples
{
    /// <summary>One flat Cursor entry.</summary>
    /// <param name="command">The command the hook runs.</param>
    /// <param name="matcher">The tools it matches.</param>
    /// <returns>The entry.</returns>
    internal static JsonObject CursorEntry(string command, string matcher = "Task") =>
        new()
        {
            ["command"] = command,
            ["matcher"] = matcher,
            ["timeout"] = 5,
            ["failClosed"] = true,
        };

    /// <summary>One matcher group, the shape every harness but Cursor uses.</summary>
    /// <param name="command">The command the hook runs.</param>
    /// <param name="matcher">The tools it matches; null omits the key, as Factory's SubagentStop group does.</param>
    /// <returns>The group.</returns>
    internal static JsonObject MatcherGroup(string command, string? matcher = "Task")
    {
        JsonObject group = new();
        if (matcher is not null)
        {
            group["matcher"] = matcher;
        }

        group["hooks"] = new JsonArray(
            new JsonObject
            {
                ["type"] = "command",
                ["command"] = command,
                ["timeout"] = 5,
            });
        return group;
    }

    /// <summary>
    /// A project Cursor block whose marker rides the matcher, so two markers differ in content while both entries keep
    /// the command that proves ownership.
    /// </summary>
    /// <param name="marker">The text that tells one version of the block from another.</param>
    /// <returns>The block.</returns>
    internal static SquadRenderedBlock CursorBlock(string marker) =>
        CursorBlock(CursorEntry("kyber-weave-arbiter hook --harness cursor", $"probe-{marker}"));

    /// <summary>A project Cursor block whose marker rides the command, so a test can find and drift the entry by it.</summary>
    /// <param name="marker">The probe argument the command carries.</param>
    /// <returns>The block.</returns>
    internal static SquadRenderedBlock CursorBlockWithProbeCommand(string marker) =>
        CursorBlock(CursorEntry($"kyber-weave-arbiter hook --harness cursor --probe {marker}"));

    /// <summary>A project Codex block whose marker rides the matcher.</summary>
    /// <param name="marker">The text that tells one version of the block from another.</param>
    /// <returns>The block.</returns>
    internal static SquadRenderedBlock CodexBlock(string marker) =>
        new(
            "codex",
            ".codex/hooks.json",
            SquadHookBlockFormat.Codex,
            [new SquadRenderedBlockEntry("PreToolUse", MatcherGroup("kyber-weave-arbiter hook --harness codex", $"probe-{marker}"))]);

    private static SquadRenderedBlock CursorBlock(JsonObject entry) =>
        new("cursor", ".cursor/hooks.json", SquadHookBlockFormat.Cursor, [new SquadRenderedBlockEntry("preToolUse", entry)]);
}
