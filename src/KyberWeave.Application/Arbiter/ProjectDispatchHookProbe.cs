using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KyberWeave.Application.Arbiter;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Parsing;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using YamlDotNet.Core;

namespace KyberWeave.Core.Arbiter;

/// <summary>
/// Reads the project-scope Arbiter hook a project declares for a harness, so the user-level hook knows
/// whether to defer a dispatch or to answer it itself.
/// </summary>
/// <remarks>
/// Every harness but Claude has a project hook file this probe reads. Antigravity keeps a <c>PreToolUse</c> matcher
/// group for <c>invoke_subagent</c> in <c>.agents/hooks.json</c>. Factory keeps its event map in
/// <c>.factory/hooks.json</c>, falling back to the <c>hooks</c> key of <c>.factory/settings.json</c> when that
/// file is absent, and dispatches on <c>Task</c>. Cursor keeps a <c>hooks.preToolUse</c> list in
/// <c>.cursor/hooks.json</c>, also dispatching on <c>Task</c>. A JSON harness is covered when a matching
/// entry's command runs the project-scope hook. The JSON files are read as JSONC: a comment or a trailing
/// comma must not hide a hook the file declares. Codex keeps <c>.codex/hooks.json</c> and dispatches on
/// <c>spawn_agent</c>, Devin <c>.devin/hooks.v1.json</c> on <c>run_subagent</c>, and Kilo the plugin shim at
/// <c>.kilo/plugin/kyber-arbiter.ts</c>. OpenCode keeps the plugin shim at
/// <c>.opencode/plugins/kyber-arbiter.ts</c>, Pi at <c>.pi/extensions/kyber-arbiter.ts</c>, and Command
/// Code its project mod at <c>.commandcode/mods/kyber-arbiter.ts</c>. Copilot CLI keeps
/// <c>.github/hooks/kyber-arbiter.json</c> and runs the field named for the host's shell. Copilot in VS Code declares
/// the hook in the calling agent's frontmatter, <c>.github/agents/&lt;caller&gt;.agent.md</c>, so a call that names no
/// agent is not covered. A Copilot command counts only when it is exactly the line Squad renders for the project: a
/// line that merely mentions the hook does not run it. Claude and an
/// unknown harness report true, which keeps today's deferral. A missing or malformed file is not a project hook.
/// A file that is present but cannot be read throws. The hook host logs that failure and still inserts the
/// task prompt, because it could not prove a project hook and a bare allow would leave only the header lines.
/// </remarks>
/// <param name="files">The file system the project hook files are read through.</param>
/// <param name="environment">Names the host's operating system, which picks the shell field Copilot CLI runs.</param>
public sealed class ProjectDispatchHookProbe(IFileSystem files, IProcessEnvironment environment)
    : IProjectDispatchHookProbe
{
    private const string AntigravityToken = HarnessRegistry.AntigravityToken;
    private const string FactoryToken = HarnessRegistry.FactoryToken;
    private const string CursorToken = HarnessRegistry.CursorToken;
    private const string OpenCodeToken = HarnessRegistry.OpenCodeToken;
    private const string PiToken = HarnessRegistry.PiToken;
    private const string CommandCodeToken = HarnessRegistry.CommandCodeToken;
    private const string CopilotCliToken = HarnessRegistry.CopilotCliToken;
    private const string CopilotVsCodeToken = HarnessRegistry.CopilotVsCodeToken;
    private const string CopilotCliHookPath = ".github/hooks/kyber-arbiter.json";
    private const string CopilotAgentsPath = ".github/agents";
    private const string AntigravityHookPath = ".agents/hooks.json";
    private const string FactoryHookPath = ".factory/hooks.json";
    private const string FactorySettingsPath = ".factory/settings.json";
    private const string FactorySettingsHooksKey = "hooks";
    private const string CursorHookPath = ".cursor/hooks.json";
    private const string CodexHookPath = ".codex/hooks.json";
    private const string DevinHookPath = ".devin/hooks.v1.json";
    private const string KiloShimPath = ".kilo/plugin/kyber-arbiter.ts";
    private const string CodexDispatchTool = "spawn_agent";
    private const string DevinDispatchTool = "run_subagent";
    private const string CodexCommandMarker = $"kyber-weave-arbiter hook --harness {HarnessRegistry.CodexToken}";
    private const string DevinCommandMarker = $"kyber-weave-arbiter hook --harness {HarnessRegistry.DevinToken}";
    private const string OpenCodeShimPath = ".opencode/plugins/kyber-arbiter.ts";
    private const string PiShimPath = ".pi/extensions/kyber-arbiter.ts";
    private const string CommandCodeModPath = ".commandcode/mods/kyber-arbiter.ts";
    private const string AntigravityDispatchTool = "invoke_subagent";
    private const string FactoryDispatchTool = "Task";
    private const string CursorDispatchTool = "Task";
    private const string ClaudeDispatchTool = "Agent";
    private const string AntigravityCommandMarker = $"kyber-weave-arbiter hook --harness {HarnessRegistry.AntigravityToken}";
    private const string FactoryCommandMarker = $"kyber-weave-arbiter hook --harness {HarnessRegistry.FactoryToken}";
    private const string CursorCommandMarker = $"kyber-weave-arbiter hook --harness {HarnessRegistry.CursorToken}";
    private const string ScopeFlag = "--scope";
    private const string ScopeEqualsGlobal = "--scope=global";
    private const string GlobalScopeValue = "global";

    // A matcher is a .NET regex in this check. A pattern that stalls must not stall the dispatch.
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    private static readonly Regex ShimNamesArbiter = new(
        """['"`]kyber-weave-arbiter['"`]""",
        RegexOptions.CultureInvariant,
        MatchTimeout);

    // The hook host compares the scope value case-insensitively, so GLOBAL is the same flag.
    private static readonly Regex ShimGlobalScope = new(
        """['"`]--scope['"`]\s*,\s*['"`]global['"`]|['"`]--scope=global['"`]""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        MatchTimeout);

    // A comment or a trailing comma must not hide a declared hook. Factory already tolerates JSONC;
    // Antigravity and Cursor files are read the same way.
    private static readonly JsonDocumentOptions HookJsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <inheritdoc />
    public bool CoversHarness(string projectRoot, string harnessToken, string? caller = null)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        ArgumentNullException.ThrowIfNull(harnessToken);

        if (string.Equals(harnessToken, AntigravityToken, StringComparison.Ordinal))
        {
            return AntigravityCovers(projectRoot);
        }

        if (string.Equals(harnessToken, FactoryToken, StringComparison.Ordinal))
        {
            return FactoryCovers(projectRoot);
        }

        if (string.Equals(harnessToken, CursorToken, StringComparison.Ordinal))
        {
            return CursorCovers(projectRoot);
        }

        if (string.Equals(harnessToken, HarnessRegistry.CodexToken, StringComparison.Ordinal))
        {
            return CodexCovers(projectRoot);
        }

        if (string.Equals(harnessToken, HarnessRegistry.DevinToken, StringComparison.Ordinal))
        {
            return DevinCovers(projectRoot);
        }

        if (string.Equals(harnessToken, HarnessRegistry.KiloToken, StringComparison.Ordinal))
        {
            return ShimCovers(projectRoot, KiloShimPath);
        }

        if (string.Equals(harnessToken, OpenCodeToken, StringComparison.Ordinal))
        {
            return ShimCovers(projectRoot, OpenCodeShimPath);
        }

        if (string.Equals(harnessToken, PiToken, StringComparison.Ordinal))
        {
            return ShimCovers(projectRoot, PiShimPath);
        }

        if (string.Equals(harnessToken, CommandCodeToken, StringComparison.Ordinal))
        {
            return ShimCovers(projectRoot, CommandCodeModPath);
        }

        if (string.Equals(harnessToken, CopilotCliToken, StringComparison.Ordinal))
        {
            return CopilotCliCovers(projectRoot);
        }

        if (string.Equals(harnessToken, CopilotVsCodeToken, StringComparison.Ordinal))
        {
            return CopilotVsCodeCovers(projectRoot, caller);
        }

        return true;
    }

    private bool CopilotCliCovers(string projectRoot)
    {
        if (ReadIfPresent(Path.Combine(projectRoot, CopilotCliHookPath)) is not { } text)
        {
            return false;
        }

        try
        {
            return ArbiterPromptHooks.ProjectCopilotHookInsertsPrompt(text, environment);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // The conductor guard's lowercase preToolUse entry is a different key, so it does not count.
    private bool CopilotVsCodeCovers(string projectRoot, string? caller)
    {
        if (string.IsNullOrWhiteSpace(caller))
        {
            return false;
        }

        string expected;
        try
        {
            expected = ArbiterHookWiring.HookCommandLine(CopilotVsCodeToken, caller, SquadDeploymentScope.Project);
        }
        catch (ArgumentException)
        {
            // Not a plain agent name, so no rendered hook names it and it is not safe to read a file by.
            return false;
        }

        if (ReadIfPresent(Path.Combine(projectRoot, CopilotAgentsPath, $"{caller}.agent.md")) is not { } text)
        {
            return false;
        }

        try
        {
            FrontmatterReadResult agent = MarkdownFrontmatterReader.Read(text);
            return MarkdownFrontmatterReader.Deserializer.Deserialize<object?>(agent.Yaml)
                    is IDictionary<object, object> frontmatter
                && frontmatter.TryGetValue("hooks", out object? hooks)
                && hooks is IDictionary<object, object> events
                && events.TryGetValue("PreToolUse", out object? entries)
                && entries is IList<object> list
                && list.OfType<IDictionary<object, object>>().Any(entry =>
                    entry.TryGetValue("command", out object? command)
                    && command is string line
                    && string.Equals(line.Trim(), expected, StringComparison.Ordinal));
        }
        catch (YamlException)
        {
            return false;
        }
    }

    private bool AntigravityCovers(string projectRoot)
    {
        if (ReadIfPresent(Path.Combine(projectRoot, AntigravityHookPath)) is not { } text
            || ParseObject(text) is not { } root)
        {
            return false;
        }

        foreach (KeyValuePair<string, JsonNode?> property in root)
        {
            if (property.Value is JsonObject group
                && EventMapCoversDispatchTool(group, AntigravityDispatchTool, AntigravityCommandMarker))
            {
                return true;
            }
        }

        return false;
    }

    private bool FactoryCovers(string projectRoot)
    {
        if (ReadIfPresent(Path.Combine(projectRoot, FactoryHookPath)) is { } hooksText)
        {
            return ParseObject(hooksText) is { } events
                && EventMapCoversDispatchTool(events, FactoryDispatchTool, FactoryCommandMarker);
        }

        // Factory reads the settings hooks key only when hooks.json is absent, so hooks.json wins.
        return ReadIfPresent(Path.Combine(projectRoot, FactorySettingsPath)) is { } settingsText
            && ParseObject(settingsText) is { } settings
            && settings[FactorySettingsHooksKey] is JsonObject fallback
            && EventMapCoversDispatchTool(fallback, FactoryDispatchTool, FactoryCommandMarker);
    }

    private bool CodexCovers(string projectRoot) =>
        ReadIfPresent(Path.Combine(projectRoot, CodexHookPath)) is { } text
        && ParseObject(text) is { } root
        && root["hooks"] is JsonObject events
        && EventMapCoversDispatchTool(events, CodexDispatchTool, CodexCommandMarker);

    // Devin keeps its events at the top level of the file.
    private bool DevinCovers(string projectRoot) =>
        ReadIfPresent(Path.Combine(projectRoot, DevinHookPath)) is { } text
        && ParseObject(text) is { } events
        && EventMapCoversDispatchTool(events, DevinDispatchTool, DevinCommandMarker);

    private bool CursorCovers(string projectRoot) =>
        ReadIfPresent(Path.Combine(projectRoot, CursorHookPath)) is { } text
        && ParseObject(text) is { } root
        && CursorRuns(root, command => IsProjectHook(command, CursorCommandMarker));

    private static bool CursorRuns(JsonObject root, Func<string, bool> isHook)
    {
        if (root["hooks"] is not JsonObject hooks || hooks["preToolUse"] is not JsonArray entries)
        {
            return false;
        }

        foreach (JsonNode? node in entries)
        {
            if (node is not JsonObject entry)
            {
                continue;
            }

            // Cursor treats an entry with no matcher as matching every tool.
            if (!MatcherTakes(entry["matcher"], CursorDispatchTool, matcherRequired: false))
            {
                continue;
            }

            if (Text(entry["command"]) is { } command && isHook(command))
            {
                return true;
            }
        }

        return false;
    }

    private bool ShimCovers(string projectRoot, string relativePath)
    {
        if (ReadIfPresent(Path.Combine(projectRoot, relativePath)) is not { } shim)
        {
            return false;
        }

        string code = WithoutComments(shim);
        return ShimNamesArbiter.IsMatch(code) && !ShimGlobalScope.IsMatch(code);
    }

    // WithoutComments keeps strings, so a match is asked where it begins: one that begins inside a string only spells
    // code, as an example does, and runs nothing.
    internal static bool MatchesInCode(Regex pattern, string code)
    {
        char quote = '\0';
        int position = 0;
        foreach (Match match in pattern.Matches(code))
        {
            for (; position < match.Index; position++)
            {
                char current = code[position];
                if (quote == '\0')
                {
                    quote = current is '"' or '\'' or '`' ? current : '\0';
                }
                else if (current == '\\')
                {
                    position++;
                }
                else if (current == quote)
                {
                    quote = '\0';
                }
            }

            if (quote == '\0')
            {
                return true;
            }
        }

        return false;
    }

    // A commented-out spawn line is not a hook. Strings are left intact so a quote inside a command is not a comment.
    internal static string WithoutComments(string source)
    {
        StringBuilder code = new(source.Length);
        bool inLine = false;
        bool inBlock = false;
        char quote = '\0';
        for (int index = 0; index < source.Length; index++)
        {
            char current = source[index];
            char next = index + 1 < source.Length ? source[index + 1] : '\0';
            if (inLine)
            {
                if (current == '\n')
                {
                    inLine = false;
                    code.Append(current);
                }

                continue;
            }

            if (inBlock)
            {
                if (current == '*' && next == '/')
                {
                    inBlock = false;
                    index++;
                }

                continue;
            }

            if (quote != '\0')
            {
                code.Append(current);
                if (current == '\\' && next != '\0')
                {
                    code.Append(next);
                    index++;
                    continue;
                }

                if (current == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (current == '/' && next == '/')
            {
                inLine = true;
                index++;
                continue;
            }

            if (current == '/' && next == '*')
            {
                inBlock = true;
                index++;
                continue;
            }

            if (current is '"' or '\'' or '`')
            {
                quote = current;
            }

            code.Append(current);
        }

        return code.ToString();
    }

    /// <summary>
    /// The file's text, or null when the path is absent. A present file that cannot be read is not absent:
    /// the exception propagates so the hook host logs it.
    /// </summary>
    private string? ReadIfPresent(string path)
    {
        try
        {
            return files.ReadAllText(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static JsonObject? ParseObject(string text)
    {
        try
        {
            return JsonNode.Parse(text, documentOptions: HookJsonOptions) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether one harness's event map carries a <c>PreToolUse</c> group for its dispatch tool.</summary>
    // The user-level twin of the per-harness checks above, for the shared hook files: the global dispatch hook, under
    // the event the harness runs before a dispatch and a matcher that takes its dispatch tool.
    internal static bool UserFileRunsDispatchHook(SquadTarget target, string text)
    {
        if (ParseObject(text) is not { } root)
        {
            return false;
        }

        string marker = $"kyber-weave-arbiter hook --harness {SquadTargetCatalog.GetToken(target)}";
        bool IsUserHook(string command) => RunsHook(command, marker) && HasGlobalScope(command);

        return target switch
        {
            // Claude reads a group with no matcher as matching every tool.
            SquadTarget.Claude => root["hooks"] is JsonObject claude
                && EventMapRuns(claude, ClaudeDispatchTool, IsUserHook, matcherRequired: false),
            SquadTarget.Codex => root["hooks"] is JsonObject codex
                && EventMapRuns(codex, CodexDispatchTool, IsUserHook),
            SquadTarget.Devin => EventMapRuns(root, DevinDispatchTool, IsUserHook),
            SquadTarget.Factory => EventMapRuns(root, FactoryDispatchTool, IsUserHook),
            SquadTarget.Antigravity => root.Any(property => property.Value is JsonObject group
                && EventMapRuns(group, AntigravityDispatchTool, IsUserHook)),
            SquadTarget.Cursor => CursorRuns(root, IsUserHook),
            _ => false,
        };
    }

    private static bool EventMapCoversDispatchTool(JsonObject eventMap, string dispatchTool, string commandMarker) =>
        EventMapRuns(eventMap, dispatchTool, command => IsProjectHook(command, commandMarker));

    private static bool EventMapRuns(
        JsonObject eventMap, string dispatchTool, Func<string, bool> isHook, bool matcherRequired = true)
    {
        if (eventMap["PreToolUse"] is not JsonArray entries)
        {
            return false;
        }

        foreach (JsonNode? node in entries)
        {
            if (node is not JsonObject entry
                || !MatcherTakes(entry["matcher"], dispatchTool, matcherRequired)
                || entry["hooks"] is not JsonArray actions)
            {
                continue;
            }

            foreach (JsonNode? action in actions)
            {
                if (action is JsonObject hook
                    && Text(hook["command"]) is { } command
                    && isHook(command))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Only an absent matcher can select every tool; one that is not text selects none.
    private static bool MatcherTakes(JsonNode? matcher, string tool, bool matcherRequired) =>
        matcher is null ? !matcherRequired : Text(matcher) is { } pattern && HookMatcher.Matches(pattern, tool);

    // The command runs the program: a line that only mentions it, such as an echo, or names a longer harness, does not.
    private static bool RunsHook(string command, string commandMarker)
    {
        string line = command.TrimStart();
        return line.StartsWith(commandMarker, StringComparison.Ordinal)
            && (line.Length == commandMarker.Length || char.IsWhiteSpace(line[commandMarker.Length]));
    }

    private static bool IsProjectHook(string command, string commandMarker) =>
        RunsHook(command, commandMarker) && !HasGlobalScope(command);

    // The hook host accepts a separate --scope token or --scope=global. Any whitespace between
    // --scope and global is the same flag; a substring check misses the double-space form.
    private static bool HasGlobalScope(string command)
    {
        string[] tokens = command.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        for (int index = 0; index < tokens.Length; index++)
        {
            if (tokens[index].Equals(ScopeEqualsGlobal, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (tokens[index].Equals(ScopeFlag, StringComparison.OrdinalIgnoreCase)
                && index + 1 < tokens.Length
                && tokens[index + 1].Equals(GlobalScopeValue, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
}
