using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Domain.Host;

namespace KyberWeave.Application.Arbiter;

/// <summary>
/// Reads whether an installed hook runs the Arbiter program to give a worker its task prompt. Such a hook needs the
/// program whether or not the Arbiter is enabled.
/// </summary>
public static class ArbiterPromptHooks
{
    private const string WorkerGuardVerb = "worker-guard";

    // A shared file or an agent body holds the command line. A plugin shim spawns the program by arguments instead:
    // "kyber-weave-arbiter", "hook" for Bun, and "kyber-weave-arbiter", ["hook" for Node.
    private static readonly Regex RunsDispatchHook = new(
        """kyber-weave-arbiter hook|['"`]kyber-weave-arbiter['"`]\s*,\s*\[?\s*['"`]hook['"`]""",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Whether a project's Copilot hook file runs the project hook before a <c>task</c> dispatch.
    /// </summary>
    /// <param name="content">The hook file's text.</param>
    /// <param name="environment">Names the host's operating system, which picks the shell field Copilot runs.</param>
    /// <exception cref="JsonException">The text is not JSON.</exception>
    internal static bool ProjectCopilotHookInsertsPrompt(string content, IProcessEnvironment environment) =>
        RunsBeforeDispatch(
            content,
            ShellField(environment),
            ArbiterHookWiring.HookCommandLine(HarnessRegistry.CopilotCli.Token, SquadDeploymentScope.Project));

    /// <summary>
    /// Whether the user-level hook or plugin at <paramref name="hookPath"/> runs the global hook before a dispatch. Each
    /// shared hook file is read as its harness reads it, by event, matcher and command, so a comment, another event or
    /// a string that only names the program is not a hook. A file that is missing, unreadable or malformed reads as none.
    /// </summary>
    /// <param name="files">Reads the hook file.</param>
    /// <param name="environment">Names the host's operating system, which picks the shell field Copilot runs.</param>
    /// <param name="target">The harness that reads the file.</param>
    /// <param name="hookPath">The user-level hook or plugin file.</param>
    public static bool UserHookRunsBeforeDispatch(
        IWritableFileSystem files, IProcessEnvironment environment, SquadTarget target, string hookPath)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrWhiteSpace(hookPath);

        if (hookPath.EndsWith(".ts", StringComparison.Ordinal))
        {
            return RunsGlobalPlugin(files, hookPath, target);
        }

        try
        {
            if (!files.FileExists(hookPath))
            {
                return false;
            }

            string text = files.ReadAllText(hookPath);
            return target == SquadTarget.Copilot
                ? RunsBeforeDispatch(
                    text,
                    ShellField(environment),
                    ArbiterHookWiring.HookCommandLine(HarnessRegistry.CopilotCli.Token, SquadDeploymentScope.Global))
                : ProjectDispatchHookProbe.UserFileRunsDispatchHook(target, text);
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether the project deployment carries the dispatch hook that expands a task id into the worker's prompt.
    /// </summary>
    /// <remarks>
    /// The hook is a command line, or a spawn call, inside whichever file the harness reads: an agent body on Claude and Copilot, a
    /// shared hook file on Cursor, Codex, Factory and Devin, a plugin shim on Pi, Kilo and OpenCode. The receipt names
    /// every file or block Squad owns, so the check reads those and asks whether the command is in one. A receipt that
    /// cannot be read is reported as a missing hook, as every other unreadable install fact is.
    /// </remarks>
    /// <param name="store">Reads the project receipt.</param>
    /// <param name="files">Reads the owned files.</param>
    /// <param name="root">The project root.</param>
    /// <param name="token">The harness to read, or <see langword="null"/> for any harness.</param>
    public static bool ProjectDispatchHookInstalled(
        ISquadStateStore store, IWritableFileSystem files, string root, string? token = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        try
        {
            SquadReceipt? receipt = store.ReadReceipt(root, SquadDeploymentScope.Project);
            if (receipt is null)
            {
                return false;
            }

            IEnumerable<string> paths = receipt.Files
                .Where(file => token is null || string.Equals(file.Target, token, StringComparison.Ordinal))
                .Select(file => file.RelativePath)
                .Concat(receipt.Blocks
                    .Where(block => token is null || string.Equals(block.Target, token, StringComparison.Ordinal))
                    .Select(block => block.RelativePath));
            foreach (string relative in paths.Distinct(StringComparer.Ordinal))
            {
                if (FileRunsDispatchHook(
                        files, Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)), RunsDispatchHook.IsMatch))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is JsonException or InvalidDataException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Whether any harness's user-level hook or plugin runs the dispatch hook, so the program has to be installed.</summary>
    /// <param name="files">Reads the user-level hook files.</param>
    /// <param name="environment">Names the host's operating system.</param>
    /// <param name="globalRoots">Resolves each harness's user folder.</param>
    /// <param name="home">The user's home directory.</param>
    public static bool UserDispatchHookInstalled(
        IWritableFileSystem files, IProcessEnvironment environment, ISquadGlobalRootResolver globalRoots, string home) =>
        Enum.GetValues<SquadTarget>().Any(target =>
            ArbiterGlobalHookPaths.Resolve(target, home, globalRoots) is { } path
            && UserHookRunsBeforeDispatch(files, environment, target, path));

    // A user-level plugin spawns the hook by arguments: the program, then this harness at global scope. A string that
    // only spells the command, such as the shim's own commandLine, is not a spawn.
    private static Regex GlobalPluginSpawn(SquadTarget target)
    {
        const string Next = """['"`]\s*,\s*\[?\s*['"`]""";
        string arguments = string.Join(
            Next,
            "kyber-weave-arbiter", "hook", "--harness", Regex.Escape(SquadTargetCatalog.GetToken(target)), "--scope", "global");
        return new Regex(
            """\bspawn(?:Sync)?\s*\(\s*\[?\s*['"`]""" + arguments + """['"`]""",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
    }

    // A user-level plugin counts when its code, not a string inside it, registers the harness's before-tool event and
    // spawns the global hook. The dispatch-tool filter is not asked for: Kilo and OpenCode plugins written before
    // Squad added it run the hook on every tool, a dispatch among them.
    private static bool RunsGlobalPlugin(IWritableFileSystem files, string path, SquadTarget target) =>
        BeforeToolRegistration(target) is { } registration
        && FileRunsDispatchHook(files, path, code =>
            ProjectDispatchHookProbe.MatchesInCode(registration, code)
            && ProjectDispatchHookProbe.MatchesInCode(GlobalPluginSpawn(target), code));

    private static Regex? BeforeToolRegistration(SquadTarget target)
    {
        string? pattern = target switch
        {
            SquadTarget.Kilo => """['"]tool\.execute\.before['"]\s*[:(]""",
            // OpenCode 2.x registers through ctx.tool.hook; earlier Squad plugins used the Kilo form.
            SquadTarget.OpenCode =>
                """['"]tool\.execute\.before['"]\s*[:(]|\.tool\.hook\s*\(\s*['"]execute\.before['"]""",
            SquadTarget.Pi => """\.on\s*\(\s*['"]tool_call['"]""",
            SquadTarget.CommandCode => """\bbeforeToolCall\s*[:(]""",
            _ => null,
        };
        return pattern is null ? null : new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    // One file that cannot be read must not hide a hook in another.
    private static bool FileRunsDispatchHook(IWritableFileSystem files, string path, Func<string, bool> runsHook)
    {
        try
        {
            if (!files.FileExists(path))
            {
                return false;
            }

            string text = files.ReadAllText(path);
            // A commented-out spawn line in a plugin shim is not a hook. The other owned files are not TypeScript.
            return runsHook(
                path.EndsWith(".ts", StringComparison.Ordinal) ? ProjectDispatchHookProbe.WithoutComments(text) : text);
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is RegexMatchTimeoutException)
        {
            return false;
        }
    }

    // The harnesses whose user-level hook is a whole file Squad owns, with that file's path under the global root.
    private static readonly (SquadTarget Target, string RelativePath)[] GlobalHookFiles =
    [
        (SquadTarget.Copilot, "hooks/kyber-arbiter.json"),
        (SquadTarget.Kilo, "plugin/kyber-arbiter.ts"),
        (SquadTarget.OpenCode, "plugins/kyber-arbiter.ts"),
        (SquadTarget.Pi, "extensions/kyber-arbiter.ts"),
        (SquadTarget.CommandCode, "mods/kyber-arbiter.ts"),
    ];

    /// <summary>The harnesses whose user-level hook file the global Squad receipt owns.</summary>
    /// <param name="receipt">The global receipt, or null when there is none.</param>
    public static IReadOnlyList<SquadTarget> OwnedGlobalHookFiles(SquadReceipt? receipt) =>
        receipt is null
            ? []
            :
            [
                .. GlobalHookFiles
                    .Where(hook => receipt.Files.Any(file =>
                        string.Equals(file.Target, SquadTargetCatalog.GetToken(hook.Target), StringComparison.Ordinal)
                        && NamesSameFile(file.RelativePath, hook.RelativePath)))
                    .Select(hook => hook.Target),
            ];

    // A receipt may spell its path with a redundant "./" or in another case, and still name the same file.
    private static bool NamesSameFile(string recorded, string expected) =>
        string.Equals(
            string.Join('/', recorded.Split('/').Where(segment => segment is not ("" or "."))),
            expected,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a Copilot hook file runs the worker guard as Squad renders it, so it gates something. The check is
    /// strict, so a report never claims a gate that does not run: the host's shell field is the rendered line, under the
    /// rendered matcher or none.
    /// </summary>
    /// <param name="content">The hook file's text.</param>
    /// <param name="environment">Names the host's operating system, which picks the shell field Copilot runs.</param>
    public static bool CopilotHookRunsWorkerGuard(string content, IProcessEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(environment);

        try
        {
            string field = ShellField(environment);
            string guard = ArbiterHookWiring.WorkerGuardCommandLine(HarnessRegistry.CopilotCli.Token);
            return PreToolUseEntries(content).Any(entry =>
                (entry["matcher"] is null || Text(entry["matcher"]) == ".*")
                && string.Equals(Text(entry[field])?.Trim(), guard, StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether a Copilot hook file names the worker guard at all, so a refresh keeps it. The check is lenient, so a
    /// refresh never removes a guard someone edited by hand; it rewrites the whole file in the rendered form.
    /// </summary>
    /// <param name="content">The hook file's text.</param>
    public static bool CopilotHookCarriesWorkerGuard(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        // Just the command's name: any spelling of the program, its flags or its quoting still counts.
        return content.Contains(WorkerGuardVerb, StringComparison.Ordinal);
    }

    // The fields a Copilot hook entry may name its command in.
    private static readonly string[] CommandFields = ["bash", "powershell", "command"];

    /// <summary>
    /// The Copilot hook file without its worker guard entries, which are the Arbiter's: those whose every command is
    /// the guard command Squad renders. Every other entry is kept, so the file still inserts the task prompt, and one
    /// that only mentions the guard is left alone. A file that loses an entry is rewritten as compact JSON, the form
    /// Squad renders it in.
    /// </summary>
    /// <param name="content">The hook file's text.</param>
    /// <returns>The same text when it carries no worker guard.</returns>
    /// <exception cref="JsonException">The text is not JSON.</exception>
    public static string WithoutCopilotWorkerGuard(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (JsonNode.Parse(content) is not JsonObject root || root["hooks"] is not JsonObject hooks)
        {
            return content;
        }

        string guard = ArbiterHookWiring.WorkerGuardCommandLine(HarnessRegistry.CopilotCli.Token);
        bool removed = false;
        foreach (JsonArray entries in hooks.Select(pair => pair.Value).OfType<JsonArray>())
        {
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                if (entries[index] is JsonObject entry && RunsOnly(entry, guard))
                {
                    entries.RemoveAt(index);
                    removed = true;
                }
            }
        }

        return removed ? root.ToJsonString() : content;
    }

    private static bool RunsOnly(JsonObject entry, string command)
    {
        List<string> commands = [.. CommandFields.Select(field => Text(entry[field])).OfType<string>()];
        return commands.Count > 0
            && commands.TrueForAll(text => string.Equals(text.Trim(), command, StringComparison.Ordinal));
    }

    private static string ShellField(IProcessEnvironment environment) =>
        environment.OperatingSystem == OperatingSystemKind.Windows ? "powershell" : "bash";

    private static IEnumerable<JsonObject> PreToolUseEntries(string content) =>
        JsonNode.Parse(content) is JsonObject root
        && root["hooks"] is JsonObject hooks
        && hooks["preToolUse"] is JsonArray entries
            ? entries.OfType<JsonObject>()
            : [];

    /// <summary>
    /// Whether a Copilot hook file runs <paramref name="command"/> on <c>preToolUse</c> for the <c>task</c> tool, the
    /// one event that can still change the dispatch.
    /// </summary>
    /// <remarks>
    /// Copilot reads a matcher as <c>^(?:matcher)$</c> and runs the field named for the host's shell, so the check
    /// does both.
    /// </remarks>
    private static bool RunsBeforeDispatch(string content, string shellField, string command) =>
        PreToolUseEntries(content).Any(entry =>
            MatchesWholeToolName(entry["matcher"], "task")
            && string.Equals(Text(entry[shellField])?.Trim(), command, StringComparison.Ordinal));

    // Only an absent matcher selects every tool; one that is not text selects none.
    private static bool MatchesWholeToolName(JsonNode? matcher, string toolName) =>
        matcher is null
        || (Text(matcher) is string pattern && HookMatcher.Matches($"^(?:{pattern})$", toolName));

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
}
