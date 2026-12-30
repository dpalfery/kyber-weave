using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Docs.Scaffolding;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Squad.Deployment;
using YamlDotNet.Core;

namespace KyberWeave.Application.Arbiter;

/// <summary>
/// Reads <c>arbiter.disabled-targets</c>, the harnesses the Arbiter is off for in one scope. Their dispatch hooks
/// stay installed and only insert the task prompt.
/// </summary>
public static class ArbiterDisabledTargets
{
    /// <summary>Whether the list names a harness, given as a hook token such as <c>copilot-cli</c> or a Squad target.</summary>
    /// <param name="disabled">The configured list.</param>
    /// <param name="harnessOrTarget">A hook harness token or a Squad target token.</param>
    public static bool Contains(IReadOnlyList<string> disabled, string harnessOrTarget)
    {
        ArgumentNullException.ThrowIfNull(disabled);
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessOrTarget);

        string wanted = SquadToken(harnessOrTarget);
        return disabled.Any(entry => !string.IsNullOrWhiteSpace(entry)
            && string.Equals(SquadToken(entry), wanted, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The list in one config file; empty when the file is missing, unreadable or malformed.</summary>
    /// <param name="files">Reads the config file.</param>
    /// <param name="configPath">The project or user <c>kyber-weave.yml</c>.</param>
    public static IReadOnlyList<string> Read(IFileSystem files, string configPath) => Read(files, configPath, out _);

    private static List<string> Read(IFileSystem files, string configPath, out string? unreadable)
    {
        unreadable = null;
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);

        try
        {
            if (!files.FileExists(configPath))
            {
                return [];
            }

            return KyberWeaveYamlParser.Parse(files.ReadAllText(configPath)).Arbiter?.DisabledTargets
                ?.Where(entry => !string.IsNullOrWhiteSpace(entry))
                .ToList() ?? [];
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is YamlException or InvalidOperationException)
        {
            unreadable = $"'{configPath}' cannot be read ({WorkerGuardRules.OneLine(ex.Message)})";
            return [];
        }
    }

    /// <summary>
    /// Whether the Arbiter is off for a harness in the repository a hook event names, as the agent-file guards ask it.
    /// Anything that cannot be read is not off, so the guard's answer stands, and the log says why: an unreadable
    /// project may turn the Arbiter on, which overrides the user list. An event with no working directory names no
    /// project, so the user list alone decides.
    /// </summary>
    /// <param name="files">Reads the user config.</param>
    /// <param name="hostConfig">Loads the project config.</param>
    /// <param name="workingDirectory">The event's working directory, or null.</param>
    /// <param name="home">The operator's home.</param>
    /// <param name="harnessOrTarget">A hook harness token or a Squad target token.</param>
    /// <param name="log">Receives the reason the Arbiter stays on despite an unreadable file.</param>
    public static bool IsOffForEvent(
        IFileSystem files,
        IHostConfigLoader hostConfig,
        string? workingDirectory,
        string home,
        string harnessOrTarget,
        TextWriter log)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(hostConfig);
        ArgumentNullException.ThrowIfNull(log);

        try
        {
            HostConfigLoadResult? loaded =
                string.IsNullOrWhiteSpace(workingDirectory) ? null : hostConfig.TryLoad(workingDirectory);
            if (loaded is { Success: false })
            {
                if (IsOff(files, project: null, home, harnessOrTarget))
                {
                    Note(log, $"the project configuration cannot be read ({WorkerGuardRules.OneLine(loaded.Error ?? "unknown error")})");
                }

                return false;
            }

            bool off = IsOff(files, loaded?.Config?.Arbiter, home, harnessOrTarget, out string? unreadable);
            if (unreadable is not null)
            {
                Note(log, unreadable);
            }

            return off;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
        {
            Note(log, WorkerGuardRules.OneLine(ex.Message));
            return false;
        }
    }

    private static void Note(TextWriter log, string why)
    {
        try
        {
            log.WriteLine($"{HookCommand.FailClosedCode}: the Arbiter stays on for this call: {why}.");
        }
        // slopwatch-ignore: SW003 a diagnostic is best effort; the guard's answer is already decided
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The log stream is the only place to report to, so a failure to write it has nowhere to go.
        }
    }

    /// <summary>The config file a project's Arbiter reads: the default path, else the legacy root one.</summary>
    /// <param name="files">Answers whether a file exists.</param>
    /// <param name="root">The project root.</param>
    public static string ProjectConfigPath(IFileSystem files, string root)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        string preferred = Path.Combine(root, UserStatePaths.DirectoryName, "kyber-weave.yml");
        string legacy = Path.Combine(root, "kyber-weave.yml");
        return !files.FileExists(preferred) && files.FileExists(legacy) ? legacy : preferred;
    }

    /// <summary>
    /// Whether the Arbiter is off for a harness where an agent-file hook runs: the project lists it, or the user config
    /// lists it and the project does not turn the Arbiter on itself.
    /// </summary>
    /// <param name="files">Reads the user config.</param>
    /// <param name="project">The project's Arbiter section, or null when none loads.</param>
    /// <param name="home">The operator's home.</param>
    /// <param name="harnessOrTarget">A hook harness token such as <c>copilot-cli</c>, or a Squad target token.</param>
    public static bool IsOff(IFileSystem files, ArbiterConfig? project, string home, string harnessOrTarget) =>
        IsOff(files, project, home, harnessOrTarget, out _);

    // As above, also saying why the user list could not be read, when it was the list that would have decided.
    private static bool IsOff(
        IFileSystem files, ArbiterConfig? project, string home, string harnessOrTarget, out string? unreadable)
    {
        unreadable = null;
        ArgumentNullException.ThrowIfNull(files);

        if (project is not null && Contains(project.DisabledTargets, harnessOrTarget))
        {
            return true;
        }

        return project?.ExplicitlyEnabled != true
            && !string.IsNullOrWhiteSpace(home)
            && Contains(Read(files, UserHostConfigPath.Of(home), out unreadable), harnessOrTarget);
    }

    /// <summary>
    /// Adds or removes a target in one config file. A missing file is left missing unless the caller asks for it.
    /// </summary>
    /// <param name="files">Reads and writes the config file.</param>
    /// <param name="configPath">The project or user <c>kyber-weave.yml</c>.</param>
    /// <param name="target">The Squad target token.</param>
    /// <param name="disabled">Whether the Arbiter is to be off for the target.</param>
    /// <param name="createIfMissing">Whether turning the Arbiter off writes a file that is not there.</param>
    /// <exception cref="InvalidDataException">The file cannot be edited as text.</exception>
    public static void Set(
        IWritableFileSystem files, string configPath, string target, bool disabled, bool createIfMissing = false)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        bool exists = files.FileExists(configPath);
        if (!exists)
        {
            if (!disabled || !createIfMissing)
            {
                return;
            }

            files.CreateDirectory(Path.GetDirectoryName(configPath)
                ?? throw new IOException($"'{configPath}' has no folder."));
        }

        string yaml = exists ? files.ReadAllText(configPath) : string.Empty;
        string updated = With(yaml, target, disabled);
        if (!string.Equals(yaml, updated, StringComparison.Ordinal))
        {
            files.WriteAllTextAtomic(configPath, updated);
        }
    }

    /// <summary>The config text with a target added to or removed from the list.</summary>
    /// <param name="yaml">The config text.</param>
    /// <param name="target">The Squad target token.</param>
    /// <param name="disabled">Whether the Arbiter is to be off for the target.</param>
    public static string With(string yaml, string target, bool disabled)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        List<string> targets;
        try
        {
            // A blank entry names no target, and the editor refuses to write one back.
            targets = KyberWeaveYamlParser.Parse(yaml).Arbiter?.DisabledTargets
                ?.Where(entry => !string.IsNullOrWhiteSpace(entry))
                .ToList() ?? [];
        }
        catch (YamlException ex)
        {
            throw new InvalidDataException($"The host configuration is not valid YAML: {ex.Message}", ex);
        }

        if (Contains(targets, target) == disabled)
        {
            return yaml;
        }

        if (disabled)
        {
            targets.Add(SquadToken(target));
        }
        else
        {
            targets.RemoveAll(entry => string.Equals(SquadToken(entry), SquadToken(target), StringComparison.OrdinalIgnoreCase));
        }

        return HostConfigYaml.WithArbiterDisabledTargets(yaml, targets);
    }

    private static string SquadToken(string token) =>
        HarnessRegistry.ByToken(token)?.SquadToken
        ?? (SquadTargetCatalog.TryResolve(token, out SquadTarget target)
            ? SquadTargetCatalog.GetToken(target)
            : token);
}
