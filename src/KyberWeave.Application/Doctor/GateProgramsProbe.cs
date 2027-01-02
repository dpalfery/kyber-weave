using System.ComponentModel;
using System.Text.Json;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Processes;
using KyberWeave.Domain.Doctor;
using KyberWeave.Domain.Host;
using KyberWeave.Domain.Processes;
using KyberWeave.Kernel.FileSystem;

namespace KyberWeave.Application.Doctor;

/// <summary>Advisory doctor check: whether this machine has the programs the repository's review gates start.</summary>
/// <remarks>
///     A missing program otherwise shows up only as a gate failure at the end of a task. The finding is a warning only:
///     it passes, so it never changes the exit code of any doctor mode. A .NET tool pinned in the repository's tool
///     manifest starts through <c>dotnet</c>, which is present either way, so that tool is started once to find out
///     whether it was restored; <c>dotnet</c> refuses an unrestored tool and downloads nothing.
/// </remarks>
public static class GateProgramsProbe
{
    /// <summary>The check id, in the dotted style of the other doctor checks.</summary>
    public const string CheckId = "review.gate-programs";

    /// <summary>The command that installs every .NET tool the repository pins.</summary>
    public const string RestoreCommand = "dotnet tool restore";

    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Runs the check.</summary>
    /// <param name="repositoryRoot">The repository root.</param>
    /// <param name="commands">The commands the repository's gates start.</param>
    /// <param name="operatingSystem">This machine's operating system, which leaves out gates declared for another.</param>
    /// <param name="files">Reads the tool manifests.</param>
    /// <param name="programs">Finds a program by name or path and starts a pinned .NET tool.</param>
    /// <param name="cancellationToken">Cancels a started tool.</param>
    /// <returns>One check naming everything missing, or none when nothing is.</returns>
    public static async Task<IReadOnlyList<DoctorCheck>> RunAsync(
        string repositoryRoot,
        IReadOnlyList<GateCommand> commands,
        OperatingSystemKind operatingSystem,
        IDoctorFileSystem files,
        IProcessRunner programs,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(programs);

        string currentOs = operatingSystem == OperatingSystemKind.Windows ? "windows" : "unix";
        List<GateCommand> applicable = [.. commands.Where(command => command.Run.Count > 0 && (command.Os is null || command.Os == currentOs))];

        // A relative path names a different file in each directory; a bare name is the same program everywhere.
        List<IGrouping<(string Program, string Directory), GateCommand>> missing =
        [
            .. applicable
                .Where(command => !IsPresent(repositoryRoot, command, programs))
                .GroupBy(command => (
                    Program: command.Run[0],
                    Directory: IsRelativePath(command.Run[0]) ? command.WorkingDirectory ?? string.Empty : string.Empty)),
        ];
        string missingNames = Missing(byPath: false);
        string missingPaths = Missing(byPath: true);

        // dotnet reads the manifest from the directory a gate starts in, so one tool can be restored in one and not another.
        List<IGrouping<(string Directory, string Tool), GateCommand>> tools = Find(programs, "dotnet") is null
            ? []
            : [.. applicable
                .Select(command => (Command: command, Directory: command.WorkingDirectory ?? string.Empty))
                .Select(entry => (entry.Command, entry.Directory, Tool: PinnedTool(entry.Command.Run, PinnedDotnetTools(repositoryRoot, entry.Directory, files))))
                .Where(entry => entry.Tool is not null)
                .GroupBy(entry => (entry.Directory, Tool: entry.Tool!), entry => entry.Command)];

        // Started together, so the whole check waits for one timeout at most however many tools are pinned.
        ToolState[] states = await Task.WhenAll(tools.Select(tool => StateAsync(
            tool.Key.Tool, Path.Combine(repositoryRoot, tool.Key.Directory), programs, cancellationToken))).ConfigureAwait(false);

        List<string> problems = [];
        if (missingNames.Length > 0)
            problems.Add($"review gates start programs this machine does not have: {missingNames}; install each and put it on PATH");
        if (missingPaths.Length > 0)
            problems.Add(
                $"review gates start files that are not there or cannot be run: {missingPaths}; correct each path in the gate, " +
                "and write a relative one from the gate's working-directory (the repository root when it declares none); " +
                "if the path is right, on Unix, make the file executable");
        List<IGrouping<string, IGrouping<(string Directory, string Tool), GateCommand>>> unrestored =
            [.. In(ToolState.NotRestored).GroupBy(tool => tool.Key.Directory, StringComparer.Ordinal)];
        problems.AddRange(unrestored.Select(directory =>
            $"review gates start pinned .NET tools that are not restored here: {Named(directory)}; " +
            $"from {(directory.Key.Length == 0 ? "the repository root" : $"'{directory.Key}'")}, run: {RestoreCommand}"));
        // The bare command restores only the manifests at and above where it is run; the reason names the other directories.
        bool restoreFromRoot = unrestored.Count > 0 && unrestored.TrueForAll(directory => directory.Key.Length == 0);
        List<IGrouping<(string Directory, string Tool), GateCommand>> unknown = [.. In(ToolState.Unknown)];
        if (unknown.Count > 0)
            problems.Add($"these pinned .NET tools did not answer --version, so they could not be checked: {Named(unknown)}");

        return problems.Count == 0
            ? []
            : [new DoctorCheck(CheckId, true, "warning: " + string.Join(". ", problems), restoreFromRoot ? RestoreCommand : null)];

        string Missing(bool byPath) => string.Join(", ", missing
            .Where(program => ProcessRunner.ContainsDirectorySeparator(program.Key.Program) == byPath)
            .Select(program => Describe(program.Key.Program, program, program.Key.Directory)));

        IEnumerable<IGrouping<(string Directory, string Tool), GateCommand>> In(ToolState state) =>
            tools.Where((_, index) => states[index] == state);

        static string Named(IEnumerable<IGrouping<(string Directory, string Tool), GateCommand>> named) =>
            string.Join(", ", named.Select(tool => Describe("dotnet " + tool.Key.Tool, tool)));
    }

    private static string Describe(string program, IEnumerable<GateCommand> gates, string directory = "")
    {
        string from = directory.Length == 0 ? string.Empty : $" from '{directory}'";
        return $"'{program}'{from} ({string.Join(", ", gates.Select(gate => gate.GateId).Distinct(StringComparer.Ordinal))})";
    }

    /// <summary>Whether the program would start. A relative path is looked up where the gate run starts it: in the gate's working directory.</summary>
    private static bool IsPresent(string repositoryRoot, GateCommand gate, IProcessRunner programs)
    {
        string program = gate.Run[0];
        if (!ProcessRunner.ContainsDirectorySeparator(program))
            return Find(programs, program) is not null;

        try
        {
            string directory = Path.GetFullPath(Path.Combine(repositoryRoot, gate.WorkingDirectory ?? string.Empty));
            return Find(programs, Path.GetFullPath(program, directory)) is not null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // Words no path can be made of name nothing a gate could start.
            return false;
        }
    }

    private static bool IsRelativePath(string program) =>
        ProcessRunner.ContainsDirectorySeparator(program) && !Path.IsPathRooted(program);

    private static string? Find(IProcessRunner programs, string program)
    {
        try
        {
            return programs.FindOnPath(program);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file removed between the existence test and the permission read is not there to start.
            return null;
        }
    }

    /// <summary>
    ///     The pinned command a <c>dotnet &lt;tool&gt;</c> or <c>dotnet tool run &lt;tool&gt;</c> gate starts, or null when it
    ///     starts none. As dotnet does, the short form also finds a command named <c>dotnet-&lt;tool&gt;</c>.
    /// </summary>
    private static string? PinnedTool(IReadOnlyList<string> run, HashSet<string> pinned) => run switch
    {
        [var program, "tool", "run", var name, ..] when IsDotnet(program) => pinned.Contains(name) ? name : null,
        [var program, var name, ..] when IsDotnet(program) =>
            pinned.Contains("dotnet-" + name) ? "dotnet-" + name : pinned.Contains(name) ? name : null,
        _ => null,
    };

    /// <summary>Whether a gate's program is dotnet itself, by name or by path, with or without Windows' <c>.exe</c>.</summary>
    private static bool IsDotnet(string program)
    {
        string name = Path.GetFileName(program);
        return name.Equals("dotnet", StringComparison.OrdinalIgnoreCase) || name.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     The commands pinned by the .NET tool manifests dotnet reads for a gate: in its directory and each one above it up
    ///     to the repository root or a manifest marked <c>isRoot</c>, in either place; empty when there is none.
    /// </summary>
    private static HashSet<string> PinnedDotnetTools(string repositoryRoot, string workingDirectory, IDoctorFileSystem files)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        for (string directory = workingDirectory; ; directory = Path.GetDirectoryName(directory) ?? string.Empty)
        {
            string full = Path.Combine(repositoryRoot, directory);
            if (AddManifestCommands(Path.Combine(full, ".config", "dotnet-tools.json"), files, names)
                || AddManifestCommands(Path.Combine(full, "dotnet-tools.json"), files, names)
                || directory.Length == 0)
            {
                return names;
            }
        }
    }

    /// <summary>Adds the commands one manifest pins; true when it is marked as the root, where dotnet stops searching.</summary>
    private static bool AddManifestCommands(string manifest, IDoctorFileSystem files, HashSet<string> names)
    {
        if (!files.FileExists(manifest))
            return false;

        try
        {
            using JsonDocument document = JsonDocument.Parse(files.ReadAllText(manifest));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            bool isRoot = document.RootElement.TryGetProperty("isRoot", out JsonElement root) && root.ValueKind == JsonValueKind.True;
            if (!document.RootElement.TryGetProperty("tools", out JsonElement tools) || tools.ValueKind != JsonValueKind.Object)
                return isRoot;

            foreach (JsonProperty tool in tools.EnumerateObject())
            {
                if (tool.Value.ValueKind != JsonValueKind.Object
                    || !tool.Value.TryGetProperty("commands", out JsonElement commands)
                    || commands.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                names.UnionWith(commands.EnumerateArray()
                    .Where(command => command.ValueKind == JsonValueKind.String)
                    .Select(command => command.GetString()!));
            }

            return isRoot;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // An unreadable manifest pins nothing this check can name; dotnet reports the file itself when a gate runs.
            return false;
        }
    }

    /// <summary>
    ///     Whether the pinned tool was restored. Only dotnet's own refusal counts against it: a restored tool may reject
    ///     <c>--version</c>. The refusal names the restore command in every language dotnet speaks.
    /// </summary>
    private static async Task<ToolState> StateAsync(
        string tool, string workingDirectory, IProcessRunner programs, CancellationToken cancellationToken)
    {
        ProcessRunRequest request = new()
        {
            Program = "dotnet",
            Arguments = ["tool", "run", tool, "--version"],
            WorkingDirectory = workingDirectory,
            Timeout = ToolTimeout,
            MaxOutputBytes = ProcessRunRequest.DefaultMaxOutputBytes,
        };

        try
        {
            ProcessRunResult result = await programs.RunAsync(request, cancellationToken).ConfigureAwait(false);
            if (result.TimedOut)
                return ToolState.Unknown;

            return result.ExitCode != 0 && (result.StandardOutput + result.StandardError).Contains(RestoreCommand, StringComparison.Ordinal)
                ? ToolState.NotRestored
                : ToolState.Restored;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or TimeoutException)
        {
            return ToolState.Unknown;
        }
    }

    private enum ToolState
    {
        Restored,
        NotRestored,
        Unknown,
    }
}
