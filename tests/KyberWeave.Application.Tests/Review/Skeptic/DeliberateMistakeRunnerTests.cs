using System.ComponentModel;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>Mistakes are made in a copy, each is tried alone, and the repository itself stays as it was.</summary>
public sealed class DeliberateMistakeRunnerTests : IDisposable
{
    private const string Limits = "class Limits\n{\n    bool Low(int a) => a < 3;\n    bool High(int a) => a > 9;\n}";
    private const string Passed = "Test run summary: Passed!\n  total: 4\n  failed: 0\n";

    private static readonly string[] Files =
        ["src/Shop/Shop.csproj", "src/Shop/Limits.cs", "src/Core/Core.csproj", "tests/Shop.Tests/Shop.Tests.csproj", "tests/Shop.Integration.Tests/Shop.Integration.Tests.csproj"];

    private readonly InMemoryReviewServices _services = new();
    private readonly List<string> _fullRuns = [];
    private readonly List<string> _quickRuns = [];
    private Func<int, bool> _notices = _ => true;
    private Func<int, bool> _noticesQuickly = _ => false;
    private Func<string, string?> _compilerSays = _ => null;
    private string _copy = string.Empty;
    private string _switch = string.Empty;

    public DeliberateMistakeRunnerTests()
    {
        _services.Write("src/Shop/Shop.csproj", """<Project><ItemGroup><ProjectReference Include="..\Core\Core.csproj" /></ItemGroup></Project>""");
        _services.Write("src/Core/Core.csproj", "<Project />");
        _services.Write("src/Shop/Limits.cs", Limits);
        _services.Write("tests/Shop.Tests/Shop.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="..\..\src\Shop\Shop.csproj" /></ItemGroup></Project>""");
        _services.Write("tests/Shop.Integration.Tests/Shop.Integration.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="..\..\src\Shop\Shop.csproj" /></ItemGroup></Project>""");
        _services.Processes.Script("dotnet", Answer);
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task OnlyAMistakeThatNoTestNoticesIsReported()
    {
        _notices = mistake => mistake == 1;

        MistakeResult result = await RunAsync(new ReviewSkeptic());

        Assert.Equal(2, result.Tried);
        Assert.Contains("KW_DELIBERATE_MISTAKE", _switch, StringComparison.Ordinal);
        DeliberateMistake unnoticed = Assert.Single(result.Unnoticed);
        Assert.Equal(("src/Shop/Limits.cs", 4, "a > 9"), (unnoticed.Path, unnoticed.Line, unnoticed.Code));
        Assert.Equal(Limits, _services.Files.ReadAllText(Path.Combine(_services.Root, "src/Shop/Limits.cs")));
        Assert.NotEqual(_services.Root, _copy);
        Assert.False(_services.Files.DirectoryExists(_copy));
    }

    /// <summary>First the tests without a mistake, then both mistakes at once, and each alone only because a test failed.</summary>
    [Fact]
    public async Task AGroupIsTakenApartOnlyWhenATestFails()
    {
        _notices = mistake => mistake == 1;
        _ = await RunAsync(new ReviewSkeptic());
        Assert.Equal(["0", "1,2", "1", "2"], _fullRuns);

        _fullRuns.Clear();
        _notices = _ => false;
        MistakeResult result = await RunAsync(new ReviewSkeptic());

        Assert.Equal(["0", "1,2"], _fullRuns);
        Assert.Equal(2, result.Unnoticed.Count);
    }

    [Fact]
    public async Task ATestThatNamesTheCodeIsTriedFirstAndSavesTheOthers()
    {
        _services.Write("tests/Shop.Tests/LimitsTests.cs", "class LimitsTests { Limits limits; }");
        _services.Write("tests/Shop.Tests/OtherTests.cs", "class OtherTests;");
        _noticesQuickly = mistake => mistake == 2;
        _notices = _ => false;

        MistakeResult result = await RunAsync(new ReviewSkeptic(), files: [.. Files, "tests/Shop.Tests/LimitsTests.cs", "tests/Shop.Tests/OtherTests.cs"]);

        Assert.Equal(["0 *.LimitsTests", "1 *.LimitsTests", "2 *.LimitsTests"], _quickRuns.Order(StringComparer.Ordinal));
        Assert.Equal(["0", "1"], _fullRuns);
        Assert.Equal(1, Assert.Single(result.Unnoticed).Id);
    }

    [Fact]
    public async Task ALineThatNoTestRunsGetsNoMistake()
    {
        MistakeResult result = await RunAsync(new ReviewSkeptic(), new LineRange("src/Shop/Limits.cs", 3, 3));

        Assert.Equal(1, result.Tried);
        Assert.Empty(result.Unnoticed);
    }

    [Fact]
    public async Task AMistakeThatDoesNotCompileIsLeftOutAndTheOthersAreTried()
    {
        _compilerSays = text => text.Contains("On(1)", StringComparison.Ordinal) ? "Limits.cs(3,26): error CS0019: no" : null;

        MistakeResult result = await RunAsync(new ReviewSkeptic());

        Assert.Equal(1, result.Tried);
        Assert.Equal(["0", "2"], _fullRuns);
    }

    [Fact]
    public async Task TestsThatFailWithoutAMistakeProveNothing()
    {
        _notices = _ => true;
        _services.Write("tests/Shop.Tests/Broken.txt", "broken");

        MistakeResult result = await RunAsync(new ReviewSkeptic(), files: [.. Files, "tests/Shop.Tests/Broken.txt"]);

        Assert.Equal(0, result.Tried);
        Assert.Empty(result.Unnoticed);
        Assert.Contains("do not pass in a copy", Assert.Single(result.Notes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATestFileAndADeletedFileGetNoMistake()
    {
        _services.Write("tests/Shop.Tests/LimitsTests.cs", Limits);

        MistakeResult result = await RunOnAsync(
            SkepticTestData.Adding(("tests/Shop.Tests/LimitsTests.cs", 3, 4)),
            new ReviewSkeptic(),
            [],
            [.. Files, "tests/Shop.Tests/LimitsTests.cs"]);
        MistakeResult deleted = await RunOnAsync(
            new ReviewedChange("base123", [new ReviewChangedFile("src/Shop/Gone.cs", null, ReviewChangeKind.Deleted, [])]), new ReviewSkeptic(), [], Files);

        Assert.Equal((0, 0), (result.Tried, deleted.Tried));
        Assert.Empty(result.Notes);
        Assert.Empty(deleted.Notes);
        Assert.Empty(_services.Processes.Calls);
    }

    [Fact]
    public async Task CodeThatNoTestProjectReachesIsNamed()
    {
        MistakeResult result = await RunAsync(new ReviewSkeptic { MistakeTestProjects = ["tests/Other.Tests/**"] });

        Assert.Contains("src/Shop/Limits.cs", Assert.Single(result.Notes), StringComparison.Ordinal);
        Assert.Empty(_services.Processes.Calls);
    }

    /// <summary>A reference is a path, so the project of the same name in another folder is another project.</summary>
    [Theory]
    [InlineData(@"..\..\src\Shop\Shop.csproj", 2)]
    [InlineData("../../SRC/Shop/./Shop.csproj", 2)]
    [InlineData(@"..\..\old\Shop\Shop.csproj", 0)]
    [InlineData(@"$(Sources)\Shop.csproj", 0)]
    [InlineData(@"$(Here)\..\..\..", 0)]
    public async Task AReferenceLeadsToTheProjectAtItsPath(string reference, int tried)
    {
        _services.Write("old/Shop/Shop.csproj", "<Project />");
        _services.Write("tests/Shop.Tests/Shop.Tests.csproj", $"<Project><ItemGroup><ProjectReference Include=\"{reference}\" /></ItemGroup></Project>");

        Assert.Equal(tried, (await RunAsync(new ReviewSkeptic(), files: [.. Files, "old/Shop/Shop.csproj"])).Tried);
    }

    [Fact]
    public async Task APropertyInAReferenceIsNoProblemWhenOneProjectHasTheName()
    {
        _services.Write("tests/Shop.Tests/Shop.Tests.csproj", """<Project><ItemGroup><ProjectReference Include="$(Sources)\Shop.csproj" /></ItemGroup></Project>""");

        Assert.Equal(2, (await RunAsync(new ReviewSkeptic())).Tried);
    }

    [Fact]
    public async Task AProjectFileThatCannotBeReadIsNamedAndTheOthersCount()
    {
        _services.Write("src/Broken/Broken.csproj", "<Project>");

        MistakeResult result = await RunAsync(new ReviewSkeptic(), files: [.. Files, "src/Broken/Broken.csproj"]);

        Assert.Equal(2, result.Tried);
        Assert.Contains("`src/Broken/Broken.csproj` could not be read", Assert.Single(result.Notes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACopyThatCannotBeMadeTriesNoMistakeAndSaysWhy()
    {
        _services.Write("tests/Shop.Tests/LockedTests.cs", "class LockedTests;");
        _services.Files.FailWhen(operation => operation is { Name: "ReadAllBytes", Path: { } path } && path.EndsWith("LockedTests.cs", StringComparison.Ordinal), new IOException("locked"));

        MistakeResult result = await RunAsync(new ReviewSkeptic(), files: [.. Files, "tests/Shop.Tests/LockedTests.cs"]);

        Assert.Equal(0, result.Tried);
        Assert.Equal("No mistake was tried, because a file could not be read or written (locked).", Assert.Single(result.Notes));
        Assert.Empty(_services.Processes.Calls);
    }

    [Fact]
    public async Task ABuildThatCannotStartTriesNoMistakeAndSaysWhy()
    {
        _compilerSays = _ => throw new Win32Exception(13, "not allowed");

        MistakeResult result = await RunAsync(new ReviewSkeptic());

        Assert.Equal(0, result.Tried);
        Assert.Equal("No mistake was tried, because a program could not be started (not allowed).", Assert.Single(result.Notes));
        Assert.False(_services.Files.DirectoryExists(_copy));
    }

    [Fact]
    public async Task APathThatLeavesTheRepositoryIsRefused() =>
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(new ReviewSkeptic(), files: [.. Files, "../secrets/key.txt"]));

    [Fact]
    public async Task ACopyThatCannotBeDeletedCostsNoResults()
    {
        _services.Files.FailWhen(operation => operation.Name == "DeleteTreeNoFollow", new IOException("in use"));

        MistakeResult result = await RunAsync(new ReviewSkeptic());

        Assert.Equal(2, result.Tried);
        Assert.Equal($"The temporary folder `{_copy}` of the deliberate mistakes could not be deleted (in use).", Assert.Single(result.Notes));
    }

    /// <summary>The numbers say which mistake is which, also when one of them cannot be made.</summary>
    [Fact]
    public async Task OnlyTheNamedMistakesAreTriedAndTheResultSaysWhichWereNoticed()
    {
        _notices = mistake => mistake == 3;

        MistakeResult result = await _services.Get<IDeliberateMistakeRunner>().RunAskedAsync(
            _services.Root,
            Files,
            SkepticTestData.Adding(("src/Shop/Limits.cs", 3, 4)),
            [
                new AskedMistake("src/Shop/Limits.cs", 3, "a < 3", "a < 4"),
                new AskedMistake("src/Shop/Limits.cs", 3, "not there", "nowhere"),
                new AskedMistake("src/Shop/Limits.cs", 4, "a > 9", "a > 8"),
                new AskedMistake("src/Shop/Gone.cs", 4, "a", "b")
            ],
            new ReviewSkeptic(),
            TestContext.Current.CancellationToken);

        Assert.Equal(2, result.Tried);
        Assert.Equal([3], result.Noticed);
        Assert.Equal((1, "`a < 3` became `a < 4`"), (Assert.Single(result.Unnoticed).Id, result.Unnoticed[0].What));
        Assert.Equal(["0", "1,3", "1", "3"], _fullRuns);
    }

    private Task<MistakeResult> RunAsync(ReviewSkeptic settings, LineRange? untested = null, string[]? files = null) =>
        RunOnAsync(SkepticTestData.Adding(("src/Shop/Limits.cs", 3, 4)), settings, untested is null ? [] : [untested], files ?? Files);

    private Task<MistakeResult> RunOnAsync(ReviewedChange change, ReviewSkeptic settings, LineRange[] untested, string[] files) =>
        _services.Get<IDeliberateMistakeRunner>()
            .RunAsync(_services.Root, files, change, untested, settings, TestContext.Current.CancellationToken);

    /// <summary>A build that leaves a test program, and tests that notice what the case says they do.</summary>
    private ProcessRunResult Answer(ProcessRunRequest request)
    {
        if (request.Arguments[0] == "build")
        {
            _copy = request.WorkingDirectory!;
            string source = Path.Combine(_copy, "src/Shop/Limits.cs");
            _switch = _services.Files.ReadAllText(Path.Combine(_copy, "src/Shop/DeliberateMistake0.cs"));
            if (_compilerSays(_services.Files.ReadAllText(source)) is { } error)
                return new ProcessRunResult(1, $"{Path.GetDirectoryName(source)}{Path.DirectorySeparatorChar}{error}\n", false);

            string folder = Path.Combine(_copy, "tests/Shop.Tests/bin/Release/net10.0");
            _services.Files.CreateDirectory(folder);
            _services.Files.WriteAllText(Path.Combine(folder, "Shop.Tests.dll"), "tests");
            return new ProcessRunResult(0, string.Empty, false);
        }

        string mistakes = request.AddedEnvironment!["KW_DELIBERATE_MISTAKE"];
        int[] on = [.. mistakes.Split(',').Select(int.Parse).Where(id => id > 0)];
        int filter = request.Arguments.ToList().IndexOf("-class");
        lock (_fullRuns)
            (filter < 0 ? _fullRuns : _quickRuns).Add(filter < 0 ? mistakes : $"{mistakes} {request.Arguments[filter + 1]}");
        bool isBroken = _services.Files.FileExists(Path.Combine(_copy, "tests/Shop.Tests/Broken.txt"));
        return new ProcessRunResult(isBroken || on.Any(filter < 0 ? _notices : _noticesQuickly) ? 1 : 0, Passed, false);
    }
}
