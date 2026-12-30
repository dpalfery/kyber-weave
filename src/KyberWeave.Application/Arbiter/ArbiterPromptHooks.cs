using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;

namespace KyberWeave.Application.Arbiter;

/// <summary>
/// Reads whether an installed hook runs the Arbiter program to give a worker its task prompt. Such a hook needs the
/// program whether or not the Arbiter is enabled.
/// </summary>
public static class ArbiterPromptHooks
{
    private static readonly string[] ShellFields = ["bash", "powershell"];

    // The guard is rendered for every tool. A matcher that selects none of the common ones never runs it in practice.
    private static readonly string[] GuardedTools = ["bash", "powershell", "view", "create", "edit", "task"];

    // A shared file or an agent body holds the command line. A plugin shim spawns the program by arguments instead:
    // "kyber-weave-arbiter", "hook" for Bun, and "kyber-weave-arbiter", ["hook" for Node.
    private static readonly Regex RunsDispatchHook = new(
        """kyber-weave-arbiter hook|['"`]kyber-weave-arbiter['"`]\s*,\s*\[?\s*['"`]hook['"`]""",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Whether the user-level Copilot hook file at <paramref name="hookPath"/> runs the global hook before a
    /// <c>task</c> dispatch. A file that is missing, unreadable or malformed reads as no hook.
    /// </summary>
    /// <param name="files">Reads the hook file.</param>
    /// <param name="environment">Names the host's operating system, which picks the shell field Copilot runs.</param>
    /// <param name="hookPath">The user-level hook file.</param>
    public static bool UserCopilotHookInsertsPrompt(
        IWritableFileSystem files, IProcessEnvironment environment, string hookPath)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrWhiteSpace(hookPath);

        try
        {
            return files.FileExists(hookPath)
                && RunsBeforeDispatch(
                    files.ReadAllText(hookPath),
                    environment.OperatingSystem == OperatingSystemKind.Windows ? "powershell" : "bash",
                    ArbiterHookWiring.HookCommandLine(HarnessRegistry.CopilotCli.Token, SquadDeploymentScope.Global));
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
                if (FileRunsDispatchHook(files, Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar))))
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

    // One file that cannot be read must not hide a hook in another.
    private static bool FileRunsDispatchHook(IWritableFileSystem files, string path)
    {
        try
        {
            if (!files.FileExists(path))
            {
                return false;
            }

            string text = files.ReadAllText(path);
            // A commented-out spawn line in a plugin shim is not a hook. The other owned files are not TypeScript.
            return RunsDispatchHook.IsMatch(
                path.EndsWith(".ts", StringComparison.Ordinal) ? ProjectDispatchHookProbe.WithoutComments(text) : text);
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>Whether the global Squad receipt owns the user-level Copilot hook file.</summary>
    /// <param name="receipt">The global receipt, or null when there is none.</param>
    public static bool OwnsGlobalCopilotHook(SquadReceipt? receipt) =>
        receipt is not null && receipt.Files.Any(file =>
            string.Equals(file.Target, SquadTargetCatalog.GetToken(SquadTarget.Copilot), StringComparison.Ordinal)
            && string.Equals(file.RelativePath, "hooks/kyber-arbiter.json", StringComparison.Ordinal));

    /// <summary>
    /// Whether a Copilot hook file runs the worker guard on <c>preToolUse</c>, so it was rendered with the Arbiter on.
    /// A command that only mentions the guard, and a file that is not hook JSON, do not run it.
    /// </summary>
    /// <param name="content">The hook file's text.</param>
    public static bool CopilotHookRunsWorkerGuard(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        try
        {
            string[] guard = Words(ArbiterHookWiring.WorkerGuardCommandLine(HarnessRegistry.CopilotCli.Token));
            return PreToolUseEntries(content).Any(entry =>
                GuardedTools.Any(tool => MatchesWholeToolName(entry["matcher"], tool))
                && ShellFields.Any(field => Text(entry[field]) is { } command && RunsCommand(command, guard)));
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return false;
        }
    }

    // Whether any command of a shell line starts with these words. What follows them (a redirect, a comment) changes
    // nothing about which command runs.
    private static bool RunsCommand(string line, string[] expected) =>
        line.Split([';', '\n', '\r', '&', '|'], StringSplitOptions.RemoveEmptyEntries)
            .Select(Words)
            .Any(words => words.Length >= expected.Length
                && string.Equals(ProgramName(words[0]), expected[0], StringComparison.Ordinal)
                && words.Skip(1).Take(expected.Length - 1).SequenceEqual(expected.Skip(1), StringComparer.Ordinal));

    private static string[] Words(string command) =>
        command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    // The program may be spelled with its folder, quotes or the Windows extension.
    private static string ProgramName(string word)
    {
        string name = word.Trim('"', '\'');
        name = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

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
