using System.Text.Json;

namespace KyberWeave.Arbiter.Hooks;

/// <summary>Reads the fields every harness's hook event carries, tolerating a payload that is not shaped as documented.</summary>
internal static class HookEventFields
{
    /// <summary>The string value of <paramref name="name"/>, or null when the element is no object or the field no string.</summary>
    internal static string? GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out JsonElement value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// The non-empty string value of <paramref name="name"/>, or null. The element must be an object: unlike
    /// <see cref="GetString"/>, any other kind throws, which the caller answers as a malformed event.
    /// </summary>
    internal static string? RequireObjectText(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value)
        && value.ValueKind == JsonValueKind.String
        && value.GetString() is { Length: > 0 } text
            ? text
            : null;

    /// <summary>The string value of a <c>tool_input</c> field, or null when the event carries no tool input object.</summary>
    internal static string? ToolInputString(JsonElement payload, string name) =>
        payload.TryGetProperty("tool_input", out JsonElement toolInput)
            ? GetString(toolInput, name)
            : null;

    /// <summary>The working directory the event names, or <paramref name="processDirectory"/> when it names none.</summary>
    internal static string RepoRootOf(JsonElement payload, string processDirectory)
    {
        string? cwd = GetString(payload, "cwd");
        return string.IsNullOrWhiteSpace(cwd) ? processDirectory : cwd;
    }
}
