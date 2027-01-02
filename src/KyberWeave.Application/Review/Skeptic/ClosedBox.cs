using System.Globalization;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Processes;
using KyberWeave.Domain.Host;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Runs scripts that a model wrote, without a network, without the home folder, and against a copy of the code.</summary>
/// <param name="disk">Makes and removes the box.</param>
/// <param name="programs">Runs the system's own sandbox.</param>
/// <param name="environment">Names the system and the home folder.</param>
/// <remarks>
/// The system's sandbox does the closing: <c>sandbox-exec</c> on macOS and <c>bwrap</c> on Linux. Where there is none, or
/// where it cannot start because this program already runs inside one, no script runs at all.
/// </remarks>
public sealed class ClosedBox(IWritableFileSystem disk, IProcessRunner programs, IProcessEnvironment environment)
{
    private const string MacSandbox = "/usr/bin/sandbox-exec";
    private const string LinuxSandbox = "bwrap";
    private const long MostOutput = 256 * 1024;
    private const int KeptOutput = 2_000;

    // The first script also builds the code it calls.
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(5);

    private static readonly string[] Shown = ["SHOWN:", "NOT SHOWN:"];

    // What a compiler or an interpreter needs of the system. Everything else stays hidden, such as shared folders, other disks and databases.
    private static readonly string[] MacSystem =
    [
        "/usr", "/bin", "/sbin", "/opt", "/System", "/Applications", "/Library/Apple", "/Library/Developer", "/Library/Frameworks",
        "/Library/Preferences/com.apple.dt.Xcode.plist",
        "/private/etc", "/private/var/db/dyld", "/private/var/db/timezone", "/private/var/db/xcode_select_link", "/private/var/select",
        "/dev/null", "/dev/zero", "/dev/random", "/dev/urandom", "/dev/fd", "/dev/dtracehelper"
    ];

    // Package managers keep the data of installed servers here, inside the folders above.
    private static readonly string[] MacData = ["/opt/homebrew/var", "/usr/local/var"];

    private static readonly string[] LinuxSystem =
    [
        "/usr", "/bin", "/sbin", "/lib", "/lib32", "/lib64", "/opt", "/nix",
        "/etc/alternatives", "/etc/dotnet", "/etc/ld.so.cache", "/etc/ld.so.conf", "/etc/ld.so.conf.d", "/etc/localtime", "/etc/os-release", "/etc/pki", "/etc/ssl"
    ];

    /// <summary>Whether a script can run here.</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>Why none can, or null.</returns>
    internal async Task<string?> FindProblemAsync(CancellationToken cancellationToken)
    {
        ProcessRunRequest? probe = environment.OperatingSystem switch
        {
            OperatingSystemKind.MacOS => new ProcessRunRequest { Program = MacSandbox, Arguments = ["-p", "(version 1)(allow default)", "/usr/bin/true"] },
            OperatingSystemKind.Linux => new ProcessRunRequest { Program = LinuxSandbox, Arguments = ["--ro-bind", "/", "/", "--unshare-net", "true"] },
            _ => null
        };
        if (probe is null)
            return "this system has no sandbox that this check can use";

        try
        {
            ProcessRunResult result = await programs.RunAsync(probe with { Timeout = TimeSpan.FromSeconds(20) }, cancellationToken).ConfigureAwait(false);
            return result is { ExitCode: 0, TimedOut: false } ? null : $"the system's sandbox did not start ({Last(result.Output)})";
        }
        catch (Exception ex) when (GuardedFiles.ReasonOf(ex) is { } reason)
        {
            return $"the system's sandbox did not start, because {reason}";
        }
    }

    /// <summary>Runs the scripts one after the other, in one copy of the code.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="files">The repository's files.</param>
    /// <param name="scripts">The scripts: their names, which end in .cs, .py or .mjs, and their text.</param>
    /// <param name="notes">Receives a box that could not be removed.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<IReadOnlyList<ScriptRun>> RunAsync(
        string root, IReadOnlyList<string> files, IReadOnlyList<(string Name, string Text)> scripts, List<string> notes, CancellationToken cancellationToken)
    {
        string? box = null;
        List<ScriptRun> runs = [];
        try
        {
            box = disk.CreateTemporaryDirectory("kw-box-");

            // The scripts stand beside the copy, so that the copy's own build settings do not apply to them.
            string folder = Path.Combine(box, "proof");
            disk.CreateDirectory(folder);
            disk.CreateDirectory(Path.Combine(box, "home", "Library", "Application Support"));
            disk.CreateDirectory(Path.Combine(box, "tmp"));
            RepositoryCopy.Make(disk, root, files, Path.Combine(box, "copy"));

            // A script can put a link where the next one would be written, so this program writes nothing after the first one ran.
            foreach ((string name, string text) in scripts)
                disk.WriteAllText(Path.Combine(folder, name), text);

            foreach ((string name, _) in scripts)
                runs.Add(await RunAsync(box, folder, name, cancellationToken).ConfigureAwait(false));
            return runs;
        }
        catch (Exception ex) when (GuardedFiles.ReasonOf(ex) is { } reason)
        {
            return [.. runs, .. scripts.Skip(runs.Count).Select(script => new ScriptRun(script.Name, reason, HasRun: false))];
        }
        finally
        {
            GuardedFiles.RemoveTemporary(disk, box, "the scripts", notes);
        }
    }

    private async Task<ScriptRun> RunAsync(string box, string folder, string name, CancellationToken cancellationToken)
    {
        string[] command = Path.GetExtension(name) switch
        {
            // Build settings given here win over the ones in the project files. Trimming, audits and analyzers need the network or say nothing about the code.
            ".cs" => ["dotnet", "run", "-p:RunAnalyzers=false", "-p:TreatWarningsAsErrors=false", "-p:PublishAot=false", "-p:NuGetAudit=false", name],
            ".py" => ["python3", "-I", name],
            ".mjs" => ["node", name],
            _ => []
        };
        if (command.Length == 0 || programs.FindOnPath(command[0]) is not { } program)
            return new ScriptRun(name, command.Length == 0 ? "no program runs this kind of script" : $"'{command[0]}' is not installed", HasRun: false);

        string tool = Path.GetDirectoryName(disk.GetFinalLinkTarget(program) ?? program)!;
        string packages = environment.GetVariable("NUGET_PACKAGES") ?? Path.Combine(environment.HomeDirectory, ".nuget", "packages");
        bool isMac = environment.OperatingSystem == OperatingSystemKind.MacOS;
        ProcessRunResult result;
        try
        {
            result = await RunFromOwnThreadAsync(
                new ProcessRunRequest
                {
                    Program = isMac ? MacSandbox : LinuxSandbox,
                    Arguments = [.. isMac ? MacArguments(box, [tool, packages]) : LinuxArguments(box, folder, [tool, packages]), program, .. command[1..]],
                    WorkingDirectory = folder,
                    Environment = Variables(box, tool, packages),
                    Timeout = Limit,
                    MaxOutputBytes = MostOutput
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (OutputLimitExceededException)
        {
            return new ScriptRun(name, $"it printed more than {MostOutput / 1024} KB and was stopped", HasRun: false);
        }

        if (result.TimedOut)
            return new ScriptRun(name, $"it was not done after {Limit.TotalMinutes:0} minutes", HasRun: false);
        if (result.ExitCode != 0)
            return new ScriptRun(name, string.Create(CultureInfo.InvariantCulture, $"it ended with exit code {result.ExitCode}: {Last(result.Output)}"), HasRun: false);

        string? said = result.Output.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim())
            .FirstOrDefault(line => Shown.Any(word => line.StartsWith(word, StringComparison.Ordinal)));
        return said is null ? new ScriptRun(name, Last(result.Output), HasRun: false) : new ScriptRun(name, said, HasRun: true);
    }

    /// <summary>Starts the box from a thread that lives as long as the script.</summary>
    /// <remarks>
    /// The box must end when this program does, however that ends. For Linux the parent that has to live on is the thread
    /// that started the box, and .NET ends an idle thread of its pool while the script still runs.
    /// </remarks>
    private Task<ProcessRunResult> RunFromOwnThreadAsync(ProcessRunRequest request, CancellationToken cancellationToken) =>
        Task.Factory.StartNew(
            () =>
            {
                Task<ProcessRunResult> run = programs.RunAsync(request, cancellationToken);
                _ = ((IAsyncResult)run).AsyncWaitHandle.WaitOne();
                return run;
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();

    /// <summary>Everything is forbidden, then reading parts of the system and writing into the box is allowed. The last rule that fits wins.</summary>
    private string[] MacArguments(string box, string[] readable)
    {
        string home = environment.HomeDirectory;
        string profile = $"""
            (version 1)
            (deny default)
            (allow process*) (allow signal (target same-sandbox)) (allow sysctl*) (allow mach*) (allow ipc*) (allow system*)
            (allow file-read* (literal "/") {string.Join(' ', MacSystem.SelectMany(Paths))})
            (deny file-read* {string.Join(' ', Paths(home))} {string.Join(' ', MacData.SelectMany(Paths))})
            (allow file-read-metadata)
            (allow file-read* {string.Join(' ', readable.SelectMany(Paths))})
            (allow file-read* file-write* {string.Join(' ', Paths(box))})
            (allow file-write* (literal "/dev/null") (literal "/dev/tty"))
            (deny network*)
            (allow network* {string.Join(' ', Paths(box))})
            """;
        return ["-p", profile];

        // macOS reaches its temporary folders through a link, and the sandbox compares the real path.
        static IEnumerable<string> Paths(string path)
        {
            string quoted = path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
            yield return $"(subpath \"{quoted}\")";
            if (path.StartsWith("/var/", StringComparison.Ordinal) || path.StartsWith("/tmp/", StringComparison.Ordinal))
                yield return $"(subpath \"/private{quoted}\")";
        }
    }

    /// <summary>The box starts empty. Parts of the system can be read, an empty folder hides a home folder inside them, and only the box can be written.</summary>
    private string[] LinuxArguments(string box, string folder, string[] readable) =>
    [
        .. LinuxSystem.SelectMany(path => new[] { "--ro-bind-try", path, path }),
        // Without a list of users a .NET build waits forever. An empty one is enough, and it names nobody.
        "--symlink", "/dev/null", "/etc/passwd",
        "--tmpfs", environment.HomeDirectory,
        .. readable.Where(disk.DirectoryExists).SelectMany(path => new[] { "--ro-bind", path, path }),
        "--bind", box, box,
        "--dev", "/dev",
        "--proc", "/proc",
        "--unshare-net", "--unshare-pid", "--die-with-parent", "--new-session",
        "--chdir", folder
    ];

    /// <summary>The whole environment of a script. The caller's own can hold keys, so nothing of it goes in.</summary>
    private static Dictionary<string, string?> Variables(string box, string tool, string packages)
    {
        string home = Path.Combine(box, "home");
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["HOME"] = home,
            ["CFFIXED_USER_HOME"] = home,
            ["DOTNET_CLI_HOME"] = home,
            ["TMPDIR"] = Path.Combine(box, "tmp"),
            ["PATH"] = $"{tool}:/usr/bin:/bin",
            ["NUGET_PACKAGES"] = packages,
            ["RestoreSources"] = packages,
            ["CI"] = "true",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0",
            ["MSBUILDDISABLENODEREUSE"] = "1"
        };
    }

    private static string Last(string output)
    {
        string text = output.Trim();
        return text.Length == 0 ? "it printed nothing" : text.Length <= KeptOutput ? text : text[^KeptOutput..];
    }
}
