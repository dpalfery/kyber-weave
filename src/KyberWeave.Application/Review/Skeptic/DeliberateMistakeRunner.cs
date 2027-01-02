using System.Globalization;
using System.Text.RegularExpressions;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Breaks the changed C# lines one at a time in a copy of the repository, and runs the unit tests against each mistake.</summary>
/// <param name="disk">Makes and removes the copy.</param>
/// <param name="programs">Builds the copy.</param>
/// <param name="planters">One for each language mistakes can be made in.</param>
/// <param name="projects">Says which test project reaches which code.</param>
/// <param name="likely">Names the tests to try first.</param>
/// <param name="trials">Runs the tests against the mistakes.</param>
/// <remarks>This check runs the code of the change, so it is for code someone trusts. Nothing in the repository itself changes.</remarks>
public sealed partial class DeliberateMistakeRunner(
    IWritableFileSystem disk,
    IProcessRunner programs,
    IEnumerable<IMistakePlanter> planters,
    TestProjectMap projects,
    LikelyTestFinder likely,
    MistakeTrials trials) : IDeliberateMistakeRunner
{
    private const int BuildAttempts = 3;

    private static readonly TimeSpan BuildLimit = TimeSpan.FromMinutes(10);

    /// <summary>What every program that runs in the copy is told.</summary>
    internal static readonly IReadOnlyDictionary<string, string> InCopy = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // A build that installs git hooks or prompts for input does neither on a build server.
        ["CI"] = "true",
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    };

    private readonly IMistakePlanter[] _planters = [.. planters];

    /// <inheritdoc />
    public async Task<MistakeResult> RunAsync(
        string root,
        IReadOnlyList<string> files,
        ReviewedChange change,
        IReadOnlyList<LineRange> untested,
        ReviewSkeptic settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(untested);
        ArgumentNullException.ThrowIfNull(settings);

        ReviewChangedFile[] changed =
        [
            .. change.Files.Where(file => file.Kind != ReviewChangeKind.Deleted && !TestFiles.Holds(file.Path) && _planters.Any(one => one.Reads(file.Path)))
        ];
        List<string> notes = [];
        IReadOnlyDictionary<string, IReadOnlyList<string>> testsOf = projects.Reach(root, files, settings.MistakeTestProjects, notes);
        List<Target> targets = [];
        foreach (ReviewChangedFile file in changed)
        {
            if (TestProjectMap.ProjectOf(file.Path, files) is not { } project || !testsOf.TryGetValue(project, out IReadOnlyList<string>? tests))
                notes.Add($"No unit test project reaches `{file.Path}`, so no mistake was made in it.");
            else
                targets.Add(new Target(file.Path, project, tests, [.. file.AddedLines.Where(line => !untested.Any(range => range.Path == file.Path && range.First <= line && line <= range.Last))]));
        }

        return await TryAsync(root, files, change, targets, notes, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<MistakeResult> RunAskedAsync(
        string root,
        IReadOnlyList<string> files,
        ReviewedChange change,
        IReadOnlyList<AskedMistake> asked,
        ReviewSkeptic settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(settings);

        List<string> notes = [];
        IReadOnlyDictionary<string, IReadOnlyList<string>> testsOf = projects.Reach(root, files, settings.MistakeTestProjects, notes);
        List<Target> targets = [];
        foreach (IGrouping<string, (AskedMistake Mistake, int Id)> file in asked.Select((one, at) => (one, at + 1)).GroupBy(one => one.one.Path, StringComparer.Ordinal))
        {
            if (files.Contains(file.Key, StringComparer.Ordinal) && _planters.Any(one => one.Reads(file.Key))
                && TestProjectMap.ProjectOf(file.Key, files) is { } project && testsOf.TryGetValue(project, out IReadOnlyList<string>? tests))
                targets.Add(new Target(file.Key, project, tests, []) { Asked = file.ToDictionary(one => one.Id, one => one.Mistake) });
        }

        return await TryAsync(root, files, change, targets, notes, cancellationToken).ConfigureAwait(false);
    }

    private async Task<MistakeResult> TryAsync(
        string root, IReadOnlyList<string> files, ReviewedChange change, List<Target> targets, List<string> notes, CancellationToken cancellationToken)
    {
        if (targets.Count == 0)
            return new MistakeResult(0, 0, [], notes);

        string copy = disk.CreateTemporaryDirectory("kw-mistakes-");
        try
        {
            RepositoryCopy.Make(disk, root, files, copy);
            IReadOnlyList<PlantedMistake>? planted = await BuildAsync(root, copy, targets, notes, cancellationToken).ConfigureAwait(false);
            return planted is null or { Count: 0 }
                ? new MistakeResult(0, 0, [], notes)
                : await trials.RunAsync(
                    copy, planted, likely.Find(root, files, change, [.. targets.Select(target => (target.Path, target.Tests))]), notes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            disk.DeleteTreeNoFollow(copy);
        }
    }

    /// <summary>Plants the mistakes and builds the tests. A mistake that does not compile is left out and the build is tried again.</summary>
    private async Task<IReadOnlyList<PlantedMistake>?> BuildAsync(
        string root, string copy, List<Target> targets, List<string> notes, CancellationToken cancellationToken)
    {
        string[] tests = [.. targets.SelectMany(target => target.Tests).Distinct(StringComparer.Ordinal)];
        HashSet<int> leftOut = [];
        for (int attempt = 0; attempt < BuildAttempts; attempt++)
        {
            List<PlantedMistake> planted = Plant(root, copy, targets, leftOut);
            string output = string.Empty;
            bool isBuilt = true;
            foreach (string project in tests)
            {
                ProcessRunResult build = await programs.RunAsync(
                    new ProcessRunRequest
                    {
                        Program = "dotnet",
                        Arguments = ["build", project, "-c", "Release", "-v", "q", "--nologo", "-p:TreatWarningsAsErrors=false"],
                        WorkingDirectory = copy,
                        AddedEnvironment = InCopy,
                        Timeout = BuildLimit
                    },
                    cancellationToken).ConfigureAwait(false);
                isBuilt &= build is { ExitCode: 0, TimedOut: false };
                output += build.Output;
            }

            if (isBuilt)
                return planted;

            int before = leftOut.Count;
            leftOut.UnionWith(NotCompiling(output));
            if (leftOut.Count == before)
                break;
        }

        notes.Add("The copy with the mistakes in it did not build, so none was tried.");
        return null;
    }

    private List<PlantedMistake> Plant(string root, string copy, List<Target> targets, HashSet<int> leftOut)
    {
        List<PlantedMistake> planted = [];
        string[] owners = [.. targets.Select(target => target.Project).Distinct(StringComparer.Ordinal)];
        int firstId = 1;
        foreach (Target target in targets)
        {
            IMistakePlanter planter = _planters.First(one => one.Reads(target.Path));
            string switchName = string.Create(CultureInfo.InvariantCulture, $"DeliberateMistake{Array.IndexOf(owners, target.Project)}");
            string text = disk.ReadAllText(Path.Combine(root, target.Path));
            PlantedFile result = target.Asked is { } asked
                ? planter.PlantAsked(target.Path, text, asked, leftOut, switchName)
                : planter.Plant(target.Path, text, target.Lines, firstId, leftOut, switchName);
            if (target.Asked is null)
                firstId += planter.Plant(target.Path, text, target.Lines, firstId, new HashSet<int>(), switchName).Mistakes.Count;
            if (result.Mistakes.Count == 0)
                continue;

            disk.WriteAllText(Path.Combine(copy, target.Path), result.Text);
            string folder = Path.GetDirectoryName(Path.Combine(copy, target.Project))!;
            disk.WriteAllText(Path.Combine(folder, $"{switchName}.cs"), planter.Switch(switchName, MistakeTrials.Variable));
            planted.AddRange(result.Mistakes.Select(mistake => new PlantedMistake(mistake, target.Tests)));
        }

        return planted;
    }

    /// <summary>The mistakes that stand where the compiler reports an error.</summary>
    private IEnumerable<int> NotCompiling(string output)
    {
        foreach (Match error in CompileError().Matches(output))
        {
            string path = error.Groups["path"].Value.Trim();
            int line = int.Parse(error.Groups["line"].Value, CultureInfo.InvariantCulture);
            if (!disk.FileExists(path))
                continue;

            string[] text = disk.ReadAllText(path).ReplaceLineEndings("\n").Split('\n');
            for (int at = Math.Min(line, text.Length) - 1; at >= 0 && at > line - 10; at--)
            {
                int[] ids = [.. SwitchedOn().Matches(text[at]).Select(match => int.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture))];
                if (ids.Length == 0)
                    continue;

                foreach (int id in ids)
                    yield return id;
                break;
            }
        }
    }

    [GeneratedRegex(@"^(?<path>[^(\r\n]+)\((?<line>\d+),\d+\): error ", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex CompileError();

    [GeneratedRegex(@"DeliberateMistake\d+\.On\((?<id>\d+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex SwitchedOn();

    private sealed record Target(string Path, string Project, IReadOnlyList<string> Tests, HashSet<int> Lines)
    {
        /// <summary>The mistakes to make, by number, or null to make every one the planter knows.</summary>
        internal IReadOnlyDictionary<int, AskedMistake>? Asked { get; init; }
    }
}
