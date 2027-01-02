using System.ComponentModel;
using System.Globalization;
using KyberWeave.Application.Review.Tools;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Processes;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Tools;

/// <summary>A review reports what a tool finds only after the change, and says so when a tool could not check it.</summary>
public sealed class ToolFactsTests : IDisposable
{
    private static readonly ReviewTool Lint = new("lint", ["lint", "--out={report}"]) { Findings = ["Dead"], TimeoutSeconds = 60 };

    private static readonly ReviewedChange Change = new(
        "base123",
        [
            new ReviewChangedFile("src/A.cs", null, ReviewChangeKind.Modified, [new ReviewChangeHunk(3, 4, [], ["one", "two"])]),
            new ReviewChangedFile("src/New.cs", "src/Old.cs", ReviewChangeKind.Moved, [])
        ]);

    private readonly InMemoryReviewServices _services = new();
    private string _before = string.Empty;
    private string _after = string.Empty;
    private string _version = "1";

    public ToolFactsTests()
    {
        _services.Write("src/A.cs", "class A;");
        _services.Write("src/New.cs", "class New;");
        _services.Processes
            .Script("git", new ProcessRunResult(0, "/repo/.git\n", false), "rev-parse", "--absolute-git-dir")
            .Script("git", new ProcessRunResult(0, string.Empty, false), "read-tree", "base123:./")
            .Script("git", new ProcessRunResult(0, string.Empty, false), "checkout-index", "--all", "--quiet");
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task OnlyNewResultsOfTheNamedRulesAreFindings()
    {
        _before = Results(("src/A.cs", 2, "Dead", "'x' is not used"), ("src/Old.cs", 9, "Dead", "'z' on line 9 is not used"));
        _after = Results(
            ("src/A.cs", 2, "Dead", "'x' is not used"),
            ("src/A.cs", 4, "Dead", "'x' is not used"),
            ("src/A.cs", 5, "Style", "use var"),
            ("src/New.cs", 12, "Dead", "'z' on line 12 is not used"),
            ("obj/Generated.cs", 1, "Dead", "'g' is not used"));
        Works();

        SkepticFacts facts = await RunAsync(Lint);

        SkepticFinding only = Assert.Single(facts.Findings);
        Assert.Equal((ReviewFixLevel.Minor, SkepticKind.Tool, "src/A.cs:4"), (only.Severity, only.Kind, only.Place));
        Assert.Equal(("'x' is not used", "rule `Dead` of `lint`"), (only.What, only.Proof));
        Assert.Equal("`lint` has 1 other new results, of rules that `findings` does not name: `Style` 1.", Assert.Single(facts.Notes));
        Assert.Empty(facts.Missing);
    }

    [Fact]
    public async Task ResultsOfOneRuleAreOneFindingWithItsPlaces()
    {
        _before = Results();
        _after = Results([.. Enumerable.Range(1, 22).Select(line => ("src/A.cs", line, "Dead", $"'x{line}' is not used"))]);
        Works();

        SkepticFinding only = Assert.Single((await RunAsync(Lint)).Findings);

        Assert.Equal("22 new results of one rule, such as: 'x1' is not used", only.What);
        Assert.Equal(("`src/A.cs:1`: 'x1' is not used", "and 2 more", 21), (only.Details[0], only.Details[^1], only.Details.Count));
    }

    [Fact]
    public async Task TheCodeBeforeTheChangeIsCheckedOnceForEachVersionOfTheTool()
    {
        _before = Results();
        _after = Results(("src/A.cs", 4, "Dead", "'x' is not used"));
        Works();

        await RunAsync(Lint);
        int first = Runs();
        SkepticFacts second = await RunAsync(Lint);
        int again = Runs() - first;
        _version = "2";
        await RunAsync(Lint);

        Assert.Equal((2, 1, 2), (first, again, Runs() - first - again));
        Assert.Single(second.Findings);
        Assert.Equal("*\n", _services.Files.ReadAllText(Path.Combine(_services.Root, ".kyber-weave", "cache", ".gitignore")));
    }

    [Theory]
    [InlineData("nothing", 1)]
    [InlineData("the command", 2)]
    [InlineData("the commit", 2)]
    [InlineData("an empty result", 2)]
    [InlineData("a later result without its Path", 2)]
    [InlineData("a later result without its Rule", 2)]
    [InlineData("a later result without its Message", 2)]
    [InlineData("no kept file", 2)]
    public async Task WhatIsKeptCountsOnlyForTheSameCommandAndCommit(string changed, int runs)
    {
        _before = Results(("src/A.cs", 2, "Dead", "'x' is not used"), ("src/A.cs", 3, "Dead", "'z' is not used"));
        _after = Results(("src/A.cs", 4, "Dead", "'y' is not used"));
        Works();
        await RunAsync(Lint);
        int first = Runs();

        string path = Path.Combine(_services.Root, ".kyber-weave", "cache", "analysis-tools", "lint.json");
        string text = _services.Files.ReadAllText(path);
        string other = changed switch
        {
            "the commit" => text.Replace("base123", "base122", StringComparison.Ordinal),
            "an empty result" => text.Replace("\"Results\":[", "\"Results\":[null,", StringComparison.Ordinal),
            "no kept file" => "{",
            _ when changed.StartsWith("a later result", StringComparison.Ordinal) => WithoutLast(text, changed.Split(' ')[^1]),
            _ => text
        };
        Assert.Equal(changed is "nothing" or "the command", other == text);
        _services.Files.WriteAllText(path, other);
        SkepticFacts second = await RunAsync(changed == "the command" ? Lint with { Run = [.. Lint.Run, "--strict"] } : Lint);

        Assert.Equal(runs, Runs() - first);
        Assert.Single(second.Findings);
        Assert.Empty(second.Missing);

        static string WithoutLast(string text, string name)
        {
            int start = text.LastIndexOf($"\"{name}\":\"", StringComparison.Ordinal) + name.Length + 3;
            return $"{text[..start]}null{text[(text.IndexOf('"', start + 1) + 1)..]}";
        }
    }

    [Fact]
    public async Task ResultsThatCannotBeKeptStillCount()
    {
        _before = Results();
        _after = Results(("src/A.cs", 4, "Dead", "'x' is not used"));
        Works();
        _services.Files.FailWhen(operation => operation is { Name: "WriteAllTextAtomic", Path: { } path } && path.EndsWith("lint.json", StringComparison.Ordinal), new IOException("the disk is full"));

        SkepticFacts facts = await RunAsync(Lint);

        Assert.Single(facts.Findings);
        Assert.Empty(facts.Missing);
    }

    [Fact]
    public async Task ATemporaryFolderThatCannotBeDeletedCostsNoResults()
    {
        _before = Results();
        _after = Results(("src/A.cs", 4, "Dead", "'x' is not used"));
        Works();
        _services.Files.FailWhen(operation => operation.Name == "DeleteTreeNoFollow", new IOException("in use"));

        SkepticFacts facts = await RunAsync(Lint);

        Assert.Single(facts.Findings);
        Assert.Empty(facts.Missing);
        string note = Assert.Single(facts.Notes);
        Assert.StartsWith("The temporary folder `", note, StringComparison.Ordinal);
        Assert.EndsWith("` of `lint` could not be deleted (in use).", note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ReadAllBytes", "A.cs")]
    [InlineData("EnumerateEntries", "before")]
    public async Task ACopyThatCannotBeMadeIsNamedAsMissing(string operation, string place)
    {
        _after = Results(("src/A.cs", 4, "Dead", "'x' is not used"));
        Works();
        _services.Files.FailWhen(one => one.Name == operation && one.Path?.EndsWith(place, StringComparison.Ordinal) == true, new IOException("locked"));

        SkepticFacts facts = await RunAsync(Lint);

        Assert.Equal($"{ReviewSkepticOutcome.Unfinished}: not checked with `lint`, because a file could not be read or written (locked)", Assert.Single(facts.Missing));
    }

    [Fact]
    public async Task AToolThatFindsNothingSaysSoWithoutAskingAboutTheCodeBefore()
    {
        _after = Results();
        Works();

        SkepticFacts facts = await RunAsync(Lint);

        Assert.Equal("`lint` found nothing new.", Assert.Single(facts.Notes));
        Assert.Equal(1, Runs());
        Assert.Equal(100 * 1024 * 1024, Assert.Single(_services.Processes.Calls, call => call.Program == "lint").MaxOutputBytes);
    }

    public static TheoryData<string, string> Failures => new()
    {
        { "missing", "the program 'lint' was not found" },
        { "not startable", "the program 'lint' was not found" },
        { "slow", "it was not done after 60 seconds" },
        { "fails", "it ended with exit code 2 (no licence)" },
        { "silent", "it wrote no report (all good)" },
        { "wordy", $"it wrote no report ({new string('a', 200)}…)" },
        { "broken", "its report is not complete" },
        { "loud", "it wrote more output than a review reads" },
        { "unreadable", "its report could not be read (locked)" },
        { "too large", "its report is larger than 100 MB" },
        { "too many", "it wrote more than 10000 reports" },
        { "linked", "it wrote no report" }
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task AToolThatCannotCheckTheCodeIsNamedAsMissing(string how, string why)
    {
        switch (how)
        {
            case "missing":
                _services.Processes.WithMissingProgram("lint");
                break;
            case "not startable":
                _services.Processes.Throws("lint", new Win32Exception(13));
                break;
            case "slow":
                _services.Processes.ScriptTimeout("lint");
                break;
            case "broken":
                _after = "{";
                Works();
                break;
            case "loud":
                _services.Processes.Throws("lint", new OutputLimitExceededException());
                break;
            case "unreadable":
                Works();
                _services.Files.FailWhen(operation => operation is { Name: "OpenRead", Path: { } path } && path.EndsWith("report.sarif", StringComparison.Ordinal), new IOException("locked"));
                break;
            case "wordy":
                _services.Processes.Script("lint", new ProcessRunResult(0, $"start\n {new string('a', 201)}\n \n\n", false));
                break;
            case "too large":
                _services.Processes.Script("lint", request =>
                {
                    _services.Files.WriteAllBytes(request.Arguments[0]["--out=".Length..], new byte[(100 * 1024 * 1024) + 1]);
                    return new ProcessRunResult(0, string.Empty, false);
                });
                break;
            case "too many":
                _services.Processes.Script("lint", request =>
                {
                    for (int one = 0; one <= 10_000; one++)
                        _services.Files.WriteAllText($"{request.Arguments[0]["--out=".Length..]}{one}.sarif", string.Empty);
                    return new ProcessRunResult(0, string.Empty, false);
                });
                break;
            case "linked":
                _services.Write("elsewhere.sarif", Results(("src/A.cs", 4, "Dead", "'x' is not used")));
                _services.Processes.Script("lint", request =>
                {
                    _services.Files.CreateFileLink(request.Arguments[0]["--out=".Length..], Path.Combine(_services.Root, "elsewhere.sarif"));
                    return new ProcessRunResult(0, string.Empty, false);
                });
                break;
            default:
                _services.Processes.Script("lint", how == "fails" ? new ProcessRunResult(2, "start\nno licence\n\n", false) : new ProcessRunResult(0, "all good\n", false));
                break;
        }

        SkepticFacts facts = await RunAsync(Lint);

        Assert.Equal($"{ReviewSkepticOutcome.Unfinished}: not checked with `lint`, because {why}", Assert.Single(facts.Missing));
        Assert.Empty(facts.Findings);
        Assert.Empty(facts.Notes);
        Assert.Empty(_services.Files.EnumerateDirectories(Path.Combine(_services.Files.Root, "kw-memfs-tmp")));
    }

    [Fact]
    public async Task AToolThatFailsOnTheCodeBeforeIsNamedAsMissingToo()
    {
        _before = "{";
        _after = Results(("src/A.cs", 4, "Dead", "'x' is not used"));
        Works();

        Assert.EndsWith("because it failed on the code before the change: its report is not complete", Assert.Single((await RunAsync(Lint)).Missing), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExitCodeTheProjectNamedIsNoFailure()
    {
        _before = Results();
        _after = Results(("src/A.cs", 4, "Dead", "'x' is not used"));
        Works(exitCode: 1);

        Assert.Single((await RunAsync(Lint)).Missing);
        Assert.Single((await RunAsync(Lint with { ExitCodes = [0, 1] })).Findings);
    }

    [Fact]
    public async Task AToolThatStaysOpenAfterItsReportIsStopped()
    {
        _after = Results();
        _services.Processes.ScriptOpenEnd("lint", request => Write(request));

        SkepticFacts facts = await RunAsync(Lint);

        Assert.Equal(["`lint` finished its report but did not end by itself, so it was stopped.", "`lint` found nothing new."], facts.Notes);
        Assert.Empty(facts.Missing);
    }

    /// <summary>A tool can keep its report locked until it is stopped, and then nobody could read it before.</summary>
    [Fact]
    public async Task ACompleteReportCountsAlsoWhenTheTimeRanOut()
    {
        _after = Results();
        _services.Processes.Script("lint", request =>
        {
            Write(request);
            return new ProcessRunResult(-1, string.Empty, TimedOut: true);
        });

        SkepticFacts facts = await RunAsync(Lint);

        Assert.Equal(["`lint` finished its report but did not end by itself, so it was stopped.", "`lint` found nothing new."], facts.Notes);
        Assert.Empty(facts.Missing);
    }

    [Fact]
    public async Task AToolThatIsStillWritingIsNotStopped()
    {
        _after = """{"version":"2.1.0","runs":[""";
        _services.Processes.ScriptOpenEnd("lint", request => Write(request));
        using CancellationTokenSource stop = new();

        Task<SkepticFacts> run = StartAsync(Lint, isTrusted: true, stop.Token);
        for (int second = 0; second < 50; second++)
            await PassASecondAsync();

        Assert.False(run.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Theory]
    [InlineData("**/*.ts", true, ReviewFixLevel.Minor)]
    [InlineData("**/*.cs", true, ReviewFixLevel.Major)]
    [InlineData("**/*.cs", false, ReviewFixLevel.Minor)]
    public async Task AToolRunsOnlyForItsFilesOnTrustedCodeAndWhenItsFindingsCount(string include, bool isTrusted, ReviewFixLevel least)
    {
        SkepticFacts facts = await StartAsync(Lint with { Include = [include] }, isTrusted, TestContext.Current.CancellationToken, least);

        Assert.Empty(_services.Processes.Calls);
        Assert.Empty(facts.Missing);
        Assert.Equal(isTrusted ? 0 : 1, facts.Notes.Count(note => note.StartsWith("Not checked with `lint`, because", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AToolWithSeveralReportsGetsAFolder()
    {
        _services.Processes.Script("lint", request =>
        {
            string folder = request.Arguments[0];
            _services.Files.CreateFileLink(Path.Combine(folder, "broken.sarif"), Path.Combine(folder, "nowhere"));
            _services.Files.WriteAllText(Path.Combine(folder, "a.sarif"), Results(("src/A.cs", 4, "Dead", "a")));
            _services.Files.WriteAllText(Path.Combine(folder, "b.sarif"), Results(("src/A.cs", 5, "Dead", request.WorkingDirectory!.EndsWith("after", StringComparison.Ordinal) ? "b" : "c")));
            return new ProcessRunResult(0, string.Empty, false);
        });

        Assert.Equal("b", Assert.Single((await RunAsync(Lint with { Run = ["lint", "{report-folder}"] })).Findings).What);
    }

    private void Works(int exitCode = 0) => _services.Processes.Script("lint", request =>
    {
        Write(request);
        return new ProcessRunResult(exitCode, string.Empty, false);
    });

    private void Write(ProcessRunRequest request) => _services.Files.WriteAllText(
        request.Arguments[0]["--out=".Length..],
        (request.WorkingDirectory!.EndsWith("before", StringComparison.Ordinal) ? _before : _after).Replace("VERSION", _version, StringComparison.Ordinal));

    private int Runs() => _services.Processes.Calls.Count(call => call.Program == "lint");

    private async Task<SkepticFacts> RunAsync(ReviewTool tool)
    {
        Task<SkepticFacts> run = StartAsync(tool, isTrusted: true, TestContext.Current.CancellationToken);
        for (int second = 0; second < 50 && !run.IsCompleted; second++)
            await PassASecondAsync();
        return await run;
    }

    private async Task PassASecondAsync()
    {
        _services.Time.Advance(TimeSpan.FromSeconds(1));
        for (int step = 0; step < 20; step++)
            await Task.Yield();
    }

    private Task<SkepticFacts> StartAsync(ReviewTool tool, bool isTrusted, CancellationToken cancellationToken, ReviewFixLevel least = ReviewFixLevel.Minor)
    {
        SkepticFacts known = new(
            _services.Root,
            Change,
            new CodeFingerprint("code", new Dictionary<string, string>()),
            new ReviewSkeptic { Tools = [tool], MinimumSeverity = least },
            new ReviewRuleSet([], []),
            new TestProofState(false, null, null));
        return _services.Get<ToolFacts>().AddAsync(known, ["src/A.cs", "src/New.cs"], isTrusted, cancellationToken);
    }

    private static string Results(params (string Path, int Line, string Rule, string Message)[] results)
    {
        IEnumerable<string> written = results.Select(one =>
            """{"ruleId":"RULE","message":{"text":"MESSAGE"},"locations":[{"physicalLocation":{"artifactLocation":{"uri":"PATH"},"region":{"startLine":LINE}}}]}"""
                .Replace("RULE", one.Rule, StringComparison.Ordinal)
                .Replace("MESSAGE", one.Message, StringComparison.Ordinal)
                .Replace("PATH", one.Path, StringComparison.Ordinal)
                .Replace("LINE", one.Line.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        return """{"version":"2.1.0","runs":[{"tool":{"driver":{"name":"Lint","version":"VERSION"}},"results":[""" + string.Join(',', written) + "]}]}";
    }
}
