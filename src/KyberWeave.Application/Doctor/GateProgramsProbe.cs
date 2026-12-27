using System.ComponentModel;
using System.Text.Json;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Processes;
using KyberWeave.Domain.Doctor;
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
    /// <param name="files">Reads the tool manifest and finds a script inside the repository.</param>
    /// <param name="programs">Finds a program on the path and starts a pinned .NET tool.</param>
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

        List<string> missing =
        [
            .. applicable
                .Where(command => !IsPresent(repositoryRoot, command, files, programs))
                .GroupBy(command => command.Run[0], StringComparer.Ordinal)
                .Select(group => Describe(group.Key, group)),
        ];

        HashSet<string> pinned = PinnedDotnetTools(repositoryRoot, files);
        List<string> unrestored = [];
        foreach (IGrouping<string, GateCommand> tool in applicable
                     .Where(command => DotnetTool(command.Run) is { } name && pinned.Contains(name) && programs.FindOnPath("dotnet") is not null)
                     .GroupBy(command => DotnetTool(command.Run)!, StringComparer.Ordinal))
        {
            if (!await StartsAsync(tool.Key, repositoryRoot, programs, cancellationToken).ConfigureAwait(false))
                unrestored.Add(Describe("dotnet " + tool.Key, tool));
        }

        if (missing.Count == 0 && unrestored.Count == 0)
            return [];

        List<string> problems = [];
        if (missing.Count > 0)
            problems.Add($"review gates start programs this machine does not have: {string.Join(", ", missing)}; install each and put it on PATH");
        if (unrestored.Count > 0)
            problems.Add($"review gates start pinned .NET tools that do not run here: {string.Join(", ", unrestored)}; from the repository root, run: {RestoreCommand}");

        return [new DoctorCheck(CheckId, true, "warning: " + string.Join(". ", problems), unrestored.Count > 0 ? RestoreCommand : null)];
    }

    private static string Describe(string program, IEnumerable<GateCommand> gates) =>
        $"'{program}' ({string.Join(", ", gates.Select(gate => gate.GateId).Distinct(StringComparer.Ordinal))})";

    private static bool IsPresent(string repositoryRoot, GateCommand command, IDoctorFileSystem files, IProcessRunner programs)
    {
        string program = command.Run[0];
        return programs.FindOnPath(program) is not null
               || (program.AsSpan().ContainsAny('/', '\\')
                   && files.FileExists(Path.Combine(repositoryRoot, command.WorkingDirectory ?? string.Empty, program)));
    }

    /// <summary>The tool a <c>dotnet &lt;tool&gt;</c> or <c>dotnet tool run &lt;tool&gt;</c> command starts, or null for another program.</summary>
    private static string? DotnetTool(IReadOnlyList<string> run) => run switch
    {
        ["dotnet", "tool", "run", var name, ..] => name,
        ["dotnet", var name, ..] => name,
        _ => null,
    };

    /// <summary>The commands the repository's .NET tool manifest pins; empty when it is missing or cannot be read.</summary>
    private static HashSet<string> PinnedDotnetTools(string repositoryRoot, IDoctorFileSystem files)
    {
        string manifest = Path.Combine(repositoryRoot, ".config", "dotnet-tools.json");
        HashSet<string> names = new(StringComparer.Ordinal);
        if (!files.FileExists(manifest))
            return names;

        try
        {
            using JsonDocument document = JsonDocument.Parse(files.ReadAllText(manifest));
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("tools", out JsonElement tools)
                || tools.ValueKind != JsonValueKind.Object)
            {
                return names;
            }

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

            return names;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // An unreadable manifest pins nothing this check can name; dotnet reports the file itself when a gate runs.
            return names;
        }
    }

    /// <summary>
    ///     Whether the pinned tool runs here. Only dotnet's own refusal counts: a restored tool may reject
    ///     <c>--version</c>. The refusal names the restore command in every language dotnet speaks.
    /// </summary>
    private static async Task<bool> StartsAsync(
        string tool, string repositoryRoot, IProcessRunner programs, CancellationToken cancellationToken)
    {
        ProcessRunRequest request = new()
        {
            Program = "dotnet",
            Arguments = ["tool", "run", tool, "--version"],
            WorkingDirectory = repositoryRoot,
            Timeout = ToolTimeout,
            MaxOutputBytes = ProcessRunRequest.DefaultMaxOutputBytes,
        };

        try
        {
            ProcessRunResult result = await programs.RunAsync(request, cancellationToken).ConfigureAwait(false);
            return !result.TimedOut
                   && (result.ExitCode == 0
                       || !(result.StandardOutput + result.StandardError).Contains(RestoreCommand, StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or TimeoutException)
        {
            return false;
        }
    }
}
