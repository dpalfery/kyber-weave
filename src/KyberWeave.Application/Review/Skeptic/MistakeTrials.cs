using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>A mistake in the built copy, and the test projects that reach it.</summary>
/// <param name="Mistake">The mistake.</param>
/// <param name="Tests">The test projects.</param>
internal sealed record PlantedMistake(DeliberateMistake Mistake, IReadOnlyList<string> Tests);

/// <summary>Finds out which mistakes in a built copy the tests notice.</summary>
/// <param name="disk">Finds the built tests.</param>
/// <param name="programs">Runs them.</param>
/// <param name="clock">Keeps the time limit.</param>
/// <remarks>
/// A mistake is tried alone on the few test classes that most likely notice it. The ones that are left are tried on every
/// test that reaches them, several at once: when the tests still pass, no test noticed any of them, and when one fails,
/// the group is halved until the noticed mistake stands alone.
/// </remarks>
public sealed partial class MistakeTrials(IFileSystem disk, IProcessRunner programs, TimeProvider clock)
{
    /// <summary>The environment variable that holds the numbers of the mistakes that are on.</summary>
    internal const string Variable = "KW_DELIBERATE_MISTAKE";

    private const int GroupSize = 8;
    private const int MostQuickRuns = 6;
    private const int MostFullRuns = 3;

    private static readonly TimeSpan TestLimit = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan WholeLimit = TimeSpan.FromMinutes(10);

    // How a test project is started, the quickest first: a run that stops at the first failing test saves most of the time.
    // Only the first way can also name single test classes.
    private static readonly string[][] TestCommands =
    [
        ["exec", "{dll}", "-noColor", "-stopOnFail"],
        ["exec", "{dll}", "--stop-on-fail", "on"],
        ["exec", "{dll}"],
        ["test", "{dll}"]
    ];

    /// <summary>Tries each mistake.</summary>
    /// <param name="copy">The built copy.</param>
    /// <param name="planted">The mistakes in it.</param>
    /// <param name="likely">The test classes to try first, for each file and test project.</param>
    /// <param name="notes">Receives what limits the result.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<MistakeResult> RunAsync(
        string copy,
        IReadOnlyList<PlantedMistake> planted,
        IReadOnlyDictionary<(string File, string Project), string[]> likely,
        List<string> notes,
        CancellationToken cancellationToken)
    {
        string[] projects = [.. planted.SelectMany(one => one.Tests).Distinct(StringComparer.Ordinal)];
        ConcurrentDictionary<string, TestRun?> started = new(StringComparer.Ordinal);
        await Parallel.ForEachAsync(projects, AtOnce(MostFullRuns, cancellationToken), async (project, token) =>
            started[project] = await FindRunAsync(copy, project, token).ConfigureAwait(false)).ConfigureAwait(false);

        TestRun[] runs = [.. projects.Select(project => started[project]).OfType<TestRun>().OrderBy(run => run.Usual)];
        notes.AddRange(projects.Where(project => started[project] is null).Order(StringComparer.Ordinal)
            .Select(project => $"The tests of `{project}` do not pass in a copy of the code without mistakes, so they were left out."));
        PlantedMistake[] mistakes = [.. planted.Where(one => runs.Any(run => one.Tests.Contains(run.Project, StringComparer.Ordinal)))];

        Trial trial = new(clock.GetTimestamp());
        await Parallel.ForEachAsync(Spread(mistakes), AtOnce(MostQuickRuns, cancellationToken), (one, token) =>
            TryLikelyAsync(one, runs, likely, trial, token)).ConfigureAwait(false);
        foreach (TestRun run in runs)
        {
            PlantedMistake[] left = [.. Spread([.. mistakes.Where(one => !trial.Noticed.ContainsKey(one.Mistake.Id) && one.Tests.Contains(run.Project, StringComparer.Ordinal))])];
            await Parallel.ForEachAsync(left.Chunk(GroupSize), AtOnce(MostFullRuns, cancellationToken), (group, token) =>
                TryTogetherAsync(group, run, trial, token)).ConfigureAwait(false);
        }

        DeliberateMistake[] open = [.. mistakes.Select(one => one.Mistake).Where(one => !trial.Noticed.ContainsKey(one.Id))];
        DeliberateMistake[] unnoticed = [.. open.Where(one => !trial.Unfinished.ContainsKey(one.Id))];
        return new MistakeResult(
            trial.Noticed.Count + unnoticed.Length,
            planted.Count - trial.Noticed.Count - unnoticed.Length,
            [.. unnoticed.OrderBy(one => one.Path, StringComparer.Ordinal).ThenBy(one => one.Line).ThenBy(one => one.Id)],
            notes)
        {
            Noticed = [.. trial.Noticed.Keys.Order()]
        };
    }

    private async ValueTask TryLikelyAsync(
        PlantedMistake one,
        TestRun[] runs,
        IReadOnlyDictionary<(string File, string Project), string[]> likely,
        Trial trial,
        CancellationToken cancellationToken)
    {
        foreach (TestRun run in runs.Where(run => run.TakesClasses && one.Tests.Contains(run.Project, StringComparer.Ordinal)))
        {
            if (!likely.TryGetValue((one.Mistake.Path, run.Project), out string[]? classes) || IsOver(trial))
                continue;

            string[] arguments = [.. run.Arguments, .. classes.SelectMany(name => new[] { "-class", $"*.{name}" })];

            // The same tests must pass without the mistake, or their failing would say nothing.
            bool isSound = await trial.Sound.GetOrAdd(
                (one.Mistake.Path, run.Project),
                _ => new Lazy<Task<bool>>(async () => Passes(await StartAsync(arguments, run.Folder, [0], run.Limit, cancellationToken).ConfigureAwait(false)))).Value.ConfigureAwait(false);
            if (isSound && IsNoticed(await StartAsync(arguments, run.Folder, [one.Mistake.Id], run.Limit, cancellationToken).ConfigureAwait(false)))
            {
                trial.Noticed[one.Mistake.Id] = true;
                return;
            }
        }
    }

    private async ValueTask TryTogetherAsync(PlantedMistake[] group, TestRun run, Trial trial, CancellationToken cancellationToken)
    {
        if (IsOver(trial))
        {
            foreach (PlantedMistake one in group)
                trial.Unfinished[one.Mistake.Id] = true;
            return;
        }

        if (!IsNoticed(await StartAsync(run.Arguments, run.Folder, [.. group.Select(one => one.Mistake.Id)], run.Limit, cancellationToken).ConfigureAwait(false)))
            return;

        if (group.Length == 1)
        {
            trial.Noticed[group[0].Mistake.Id] = true;
            return;
        }

        int half = group.Length / 2;
        await TryTogetherAsync(group[..half], run, trial, cancellationToken).ConfigureAwait(false);
        await TryTogetherAsync(group[half..], run, trial, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs the tests without a mistake, in the first way that works.</summary>
    private async Task<TestRun?> FindRunAsync(string copy, string project, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(copy, Path.GetDirectoryName(project)!, "bin", "Release");
        string name = Path.GetFileNameWithoutExtension(project) + ".dll";
        if (!disk.DirectoryExists(folder) || disk.EnumerateFiles(folder, name, recursive: true).FirstOrDefault() is not { } dll)
            return null;

        string place = Path.GetDirectoryName(dll)!;
        for (int way = 0; way < TestCommands.Length; way++)
        {
            string[] arguments = [.. TestCommands[way].Select(one => one == "{dll}" ? dll : one)];
            long started = clock.GetTimestamp();
            ProcessRunResult run = await StartAsync(arguments, place, [0], TestLimit, cancellationToken).ConfigureAwait(false);
            TimeSpan usual = clock.GetElapsedTime(started);

            // A mistake that makes a test hang is noticed too, so the limit only has to be well above a normal run.
            if (Passes(run))
                return new TestRun(project, arguments, place, usual, (usual * 3) + TimeSpan.FromSeconds(30), TakesClasses: way == 0);
            if (RanTests(run))
                return null;
        }

        return null;
    }

    private async Task<ProcessRunResult> StartAsync(
        IReadOnlyList<string> arguments, string folder, IEnumerable<int> mistakes, TimeSpan limit, CancellationToken cancellationToken)
    {
        try
        {
            return await programs.RunAsync(
                new ProcessRunRequest
                {
                    Program = "dotnet",
                    Arguments = arguments,
                    WorkingDirectory = folder,
                    AddedEnvironment = new Dictionary<string, string>(DeliberateMistakeRunner.InCopy, StringComparer.Ordinal)
                    {
                        [Variable] = string.Join(',', mistakes.Select(id => id.ToString(CultureInfo.InvariantCulture)))
                    },
                    Timeout = limit
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or Win32Exception)
        {
            return new ProcessRunResult(-1, ex.Message, TimedOut: false);
        }
    }

    /// <summary>One mistake of each file in turn, so that a time limit leaves no file out.</summary>
    private static IEnumerable<PlantedMistake> Spread(IReadOnlyList<PlantedMistake> mistakes) =>
        mistakes.GroupBy(one => one.Mistake.Path, StringComparer.Ordinal)
            .SelectMany(file => file.Select((one, turn) => (one, turn)))
            .OrderBy(one => one.turn)
            .Select(one => one.one);

    private static ParallelOptions AtOnce(int most, CancellationToken cancellationToken) => new()
    {
        MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, most),
        CancellationToken = cancellationToken
    };

    private bool IsOver(Trial trial) => clock.GetElapsedTime(trial.Started) >= WholeLimit;

    private static bool IsNoticed(ProcessRunResult run) => run.TimedOut || run.ExitCode != 0;

    private static bool Passes(ProcessRunResult run) => !IsNoticed(run) && RanTests(run);

    private static bool RanTests(ProcessRunResult run) => TestTotal().Matches(run.Output).Any(match => match.Groups["n"].Value.Trim('0').Length > 0);

    [GeneratedRegex(@"\btotal:\s*(?<n>\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TestTotal();

    private sealed record TestRun(string Project, IReadOnlyList<string> Arguments, string Folder, TimeSpan Usual, TimeSpan Limit, bool TakesClasses);

    private sealed record Trial(long Started)
    {
        internal ConcurrentDictionary<int, bool> Noticed { get; } = new();

        internal ConcurrentDictionary<int, bool> Unfinished { get; } = new();

        internal ConcurrentDictionary<(string File, string Project), Lazy<Task<bool>>> Sound { get; } = new();
    }
}
