using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using KyberWeave.Application.Review.Evidence;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>The small checks report what the change did, and stay quiet about everything else.</summary>
public sealed class CodeFactsTests : ISourceIndex, IDisposable
{
    private readonly InMemoryReviewServices _services = new();
    private readonly Dictionary<string, IndexedSource> _indexed = new(StringComparer.Ordinal);
    private readonly List<ReviewChangedFile> _changed = [];
    private TestProofState _tests = new(false, null, null);
    private ReviewFixLevel _least = ReviewFixLevel.Minor;

    public CodeFactsTests() => _services.ScriptPatch(string.Empty);

    public void Dispose() => _services.Dispose();

    [Theory]
    [InlineData("class A { public A({0}) { } }", "new A")]
    [InlineData("class A({0});", "new A")]
    [InlineData("class A { void B({0}) { } }", "A.B")]
    public async Task AParameterListOfEightThatGotLongerIsReported(string code, string name)
    {
        Change("src/A.cs", With(code, 8), before: With(code, 7));

        SkepticFinding only = Assert.Single((await RunAsync()).Findings);

        Assert.Equal((ReviewFixLevel.Minor, SkepticKind.Clarity, "src/A.cs:1"), (only.Severity, only.Kind, only.Place));
        Assert.Equal($"`{name}` takes 8 parameters, and 7 before this change.", only.What);
    }

    [Theory]
    [InlineData("class A { void B({0}) { } }", 9, 9)]
    [InlineData("class A { void B({0}) { } }", 7, 3)]
    [InlineData("record A({0});", 12, 9)]
    [InlineData("record A { public A({0}) { } }", 12, 9)]
    [InlineData("interface A { void B({0}); }", 12, 9)]
    public async Task AListThatIsShortOrDataOrAsLongAsBeforeIsNot(string code, int now, int before)
    {
        Change("src/A.cs", With(code, now), before: With(code, before));

        Assert.Empty((await RunAsync()).Findings);
    }

    [Fact]
    public async Task AMethodThatMovedToAnotherFileIsNotNew()
    {
        string code = With("class A { void B({0}) { } }", 9);
        Change("src/New.cs", code, before: null);
        _services.WriteAt("base123", "src/Old.cs", code);
        _changed.Add(new ReviewChangedFile("src/Old.cs", null, ReviewChangeKind.Deleted, [new ReviewChangeHunk(1, 0, [code], [])]));

        Assert.Empty((await RunAsync()).Findings);
    }

    /// <summary>A change that renames or moves methods would otherwise report every large one again.</summary>
    [Theory]
    [InlineData("class A { void BAsync({0}) { } }", "class A { void B({0}) { } }", "src/A.cs")]
    [InlineData("class New { void B({0}) { } }", "class A { void B({0}) { } }", "src/Old.cs")]
    public async Task ARenamedOrMovedMethodIsComparedWithWhatItWas(string now, string before, string old)
    {
        Change("src/A.cs", With(now, 9), before: old == "src/A.cs" ? With(before, 9) : null);
        if (old != "src/A.cs")
        {
            _services.WriteAt("base123", old, With(before, 9));
            _changed.Add(new ReviewChangedFile(old, null, ReviewChangeKind.Deleted, [new ReviewChangeHunk(1, 0, [With(before, 9)], [])]));
        }

        Assert.Empty((await RunAsync()).Findings);
    }

    /// <summary>An overload that is longer in another way says nothing about this one.</summary>
    [Fact]
    public async Task AMethodIsComparedWithTheOverloadItWas()
    {
        string code = $"class A\n{{\nvoid B({{0}}) {{\n{Statements(20)}}}\n{With("void B({0}) { }", 9).Replace("int", "string", StringComparison.Ordinal)}\n}}\n";
        Change("src/A.cs", With(code, 8), before: With(code, 7), 3);

        Assert.Equal("`A.B` takes 8 parameters, and 7 before this change.", Assert.Single((await RunAsync()).Findings).What);
    }

    [Fact]
    public async Task AnOverloadWhoseBodyMovedOutIsStillTheSameOne()
    {
        string code = $"class A\n{{\nvoid B(int one) {{ }}\n{With("void B({0}) {\n<body>}", 8)}\n}}\n";
        Change("src/A.cs", code.Replace("<body>", "Go();\n", StringComparison.Ordinal), before: code.Replace("<body>", Statements(60), StringComparison.Ordinal));

        Assert.Empty((await RunAsync()).Findings);
    }

    [Fact]
    public async Task AMethodWithANewNameAndOldLinesIsNotNew()
    {
        Change("src/A.cs", $"class A\n{{\nvoid C()\n{{\n{Statements(120)}}}\n}}\n", before: $"class A\n{{\nvoid B()\n{{\n{Statements(120)}}}\n}}\n", 3);

        Assert.Empty((await RunAsync()).Findings);
    }

    [Fact]
    public async Task MovedLinesNeedNoNewTest()
    {
        _tests = new TestProofState(true, null, "not run");
        string moved = string.Concat(Enumerable.Repeat("using A;\n", 40));
        Change("src/New.cs", moved, before: null);
        _changed.Add(new ReviewChangedFile("src/Old.cs", null, ReviewChangeKind.Deleted, [new ReviewChangeHunk(1, 0, moved.TrimEnd('\n').Split('\n'), [])]));

        Assert.Empty((await RunAsync()).Findings);
    }

    [Fact]
    public async Task ANewMethodThatIsTooLongIsReportedAndWhatIsInsideItIsNot()
    {
        string inner = $"        void C()\n        {{\n{Statements(101)}        }}\n";
        Change("src/A.cs", $"class A\n{{\n    void B()\n    {{\n{inner}    }}\n}}\n", before: "class A\n{\n}\n");

        SkepticFinding only = Assert.Single((await RunAsync()).Findings);

        Assert.Equal("src/A.cs:3", only.Place);
        Assert.Equal("`A.B` is new and has 107 lines of code and 0 branches.", only.What);
    }

    [Theory]
    [InlineData(11, true)]
    [InlineData(10, false)]
    public async Task MoreThanTenBranchesAreTooMany(int branches, bool isReported)
    {
        string ifs = string.Concat(Enumerable.Repeat("if (a) b();\n", branches - 1));
        Change("src/A.cs", $"class A\n{{\nvoid B()\n{{\n{ifs}_ = x switch {{ 1 => 1, 2 => 2, _ => 3 }};\n}}\n}}\n", before: null);

        Assert.Equal(isReported, (await RunAsync()).Findings.Count == 1);
    }

    /// <summary>The change did not write the method, so its size is no finding against it.</summary>
    [Theory]
    [InlineData(110)]
    [InlineData(90)]
    public async Task AnOlderMethodThatGrowsIsANote(int before)
    {
        Change("src/A.cs", $"class A\n{{\nvoid B()\n{{\n{Statements(120)}}}\n}}\n", before: $"class A\n{{\nvoid B()\n{{\n{Statements(before)}}}\n}}\n");

        SkepticFacts facts = await RunAsync();

        Assert.Empty(facts.Findings);
        Assert.Contains($"`A.B` in `src/A.cs` ({before + 3} lines of code and 0 branches, now 123 lines of code and 0 branches)", Assert.Single(facts.Notes), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("src/a.ts", "export const save = async <T>(a: Map<string, T>, b = f(1, 2), c: () => void, {0}) => {\n  go();\n}", "save", 3)]
    [InlineData("src/a.ts", "class S {\n  async save({0}): Promise<void> {\n  go();\n  }\n}", "save")]
    [InlineData("src/a.rs", "pub(crate) fn save<'a, T>(&'a self, {0}) -> Vec<T> {\n    go()\n}", "save")]
    [InlineData("src/a.swift", "func save({0}) throws {\n    go()\n}", "save")]
    [InlineData("src/a.ts", "function save(a = x > 3, b = y < 4, c = 1 << 2, {0}) {\n  go();\n}", "save", 3)]
    [InlineData("src/a.ts", "function save(a = x<y, {0}) {\n  go();\n}", "save", 1)]
    [InlineData("src/a.ts", "function save(a: Map<\n  string,\n  Array<number>>, b: <T, U>(one: T) => U, {0}) {\n  go();\n}", "save", 2)]
    [InlineData("src/a.ts", "function save(a: Map < string, Map < string, number > >, b = x < 3, { c = 1 }: Map < string, number >, {0}) {\n  go();\n}", "save", 3)]
    [InlineData("src/a.ts", "function save(a = new Map < string, number > (), b = x < 3, c = 1 << 2, d = 8 >> 1, {0}) {\n  go();\n}", "save", 4)]
    [InlineData("src/a.ts", "function save(a: Set<int>= x<4, b = y>5, {0}) {\n  go();\n}", "save", 2)]
    [InlineData("src/a.ts", "function save(a = x <= 3, b = y >= 4, c = <T = string, U>(one: T) => one, d = e as Map < string, number >, {0}) {\n  go();\n}", "save", 4)]
    public async Task TheOtherLanguagesAreCountedToo(string path, string code, string name, int extra = 0)
    {
        string now = With(code, 8);
        Index(path, now, new SourceSpan(name, 1, now.Count(one => one == '\n') + 1));
        Change(path, now, before: With(code, 7));

        SkepticFinding only = Assert.Single((await RunAsync()).Findings);

        Assert.Equal($"`save` takes {8 + extra} parameters, and {7 + extra} before this change.", only.What);
    }

    [Fact]
    public async Task ALongFunctionOfAnotherLanguageIsComparedWithItsOlderText()
    {
        string Long(int lines) => $"function save(\n  a: string,\n): Promise<void> {{\n{string.Concat(Enumerable.Repeat("  go();\n", lines))}}}\n";
        Index("src/a.ts", Long(150), new SourceSpan("save", 1, 154));
        Change("src/a.ts", Long(150), before: Long(90));

        Assert.Contains("`save` in `src/a.ts` (94 lines of code, now 154 lines of code)", Assert.Single((await RunAsync()).Notes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnIndexOfAnOlderFileIsNamed()
    {
        Index("src/a.ts", "older", new SourceSpan("save", 1, 1));
        Change("src/a.ts", "save();", before: null);

        Assert.Contains("does not have `src/a.ts` as it is now", Assert.Single((await RunAsync()).Notes), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("int a = 1440;")]
    [InlineData("string a = \"select 1 where minutes < 1440\";")]
    [InlineData("long a = 1_440L;")]
    public async Task ANumberThatAConstantHoldsIsReported(string line)
    {
        _services.Write("src/Limits.cs", "class Limits\n{\n    internal const int MostMinutes = 1_440;\n}\n");
        Change("src/A.cs", $"class A\n{{\n    void B() {{ {line} }}\n}}\n", before: null);

        SkepticFinding only = Assert.Single((await RunAsync()).Findings);

        Assert.Equal((ReviewFixLevel.Minor, SkepticKind.Repeated, "src/A.cs:3"), (only.Severity, only.Kind, only.Place));
        Assert.Equal("`MostMinutes` at `src/Limits.cs:3`", only.Proof);
    }

    [Theory]
    [InlineData("src/A.cs", "// 1440 minutes", "src/Limits.cs", "internal const int Most = 1440;")]
    [InlineData("src/A.cs", "const int Mine = 1440;", "src/Limits.cs", "internal const int Most = 1440;")]
    [InlineData("src/A.cs", "int a = 5000;", "src/Limits.cs", "internal const int Most = 5000;")]
    [InlineData("src/A.cs", "int a = 4096;", "src/Limits.cs", "internal const int Most = 4096;")]
    [InlineData("src/A.cs", "int a = 2027;", "src/Limits.cs", "internal const int Most = 2027;")]
    [InlineData("src/A.cs", "double a = 1440.5;", "src/Limits.cs", "internal const int Most = 1440;")]
    [InlineData("src/A.cs", "int a = 1440;", "src/limits.ts", "export const MOST = 1440;")]
    [InlineData("src/A.cs", "int a = 1440;", "src/Limits.cs", "private const int Most = 1440;")]
    [InlineData("src/a.ts", "const a = 1440;", "src/limits.ts", "const MOST = 1440;")]
    [InlineData("src/A.cs", "int a = 1440;", "src/Limits.cs", "// internal const int Most = 1440;")]
    [InlineData("src/A.cs", "int a = 1440;", "src/Limits.cs", "string a = \"internal const int Most = 1440;\";")]
    [InlineData("src/a.rs", "let a = 1440;", "src/limits.rs", "const MOST: u32 = 1440;")]
    [InlineData("dash/e2e/a.ts", "wait(1440);", "src/limits.ts", "export const MOST = 1440;")]
    [InlineData("src/A.cs", "int a = 1440;", "tests/Limits.cs", "internal const int Most = 1440;")]
    [InlineData("src/a.ts", "f(1440);", "src/limits.ts", "const most = 1440;")]
    public async Task ANumberThatSaysNothingOrStandsElsewhereIsNot(string path, string line, string other, string constant)
    {
        _services.Write(other, constant);
        Index(path, line);
        Change(path, line, before: null);

        Assert.Empty((await RunAsync()).Findings);
    }

    [Theory]
    [InlineData(30, null, true)]
    [InlineData(29, null, false)]
    [InlineData(30, "tests/ATests.cs", false)]
    public async Task ManyNewLinesWithoutAnyTestAreReported(int lines, string? test, bool isReported)
    {
        _tests = new TestProofState(true, null, "not run");
        Change("src/A.cs", $"// why\n\n{string.Concat(Enumerable.Repeat("using A;\n", lines))}", before: null);
        if (test is not null)
            Change(test, "class ATests;", before: null);

        IReadOnlyList<SkepticFinding> findings = (await RunAsync()).Findings;

        Assert.Equal(isReported, findings.Any(one => one.Kind == SkepticKind.Tests && one.What == "This change has 30 new lines of product code and touches no test."));
    }

    [Fact]
    public async Task ARustTestInTheSameFileIsATest()
    {
        _tests = new TestProofState(true, null, "not run");
        string text = $"{string.Concat(Enumerable.Repeat("use a;\n", 40))}#[cfg(test)]\nmod tests {{\n    fn one() {{}}\n}}\n";
        Index("src/a.rs", text);
        Change("src/a.rs", text, before: null);

        Assert.Empty((await RunAsync()).Findings);
    }

    [Fact]
    public async Task APastedBlockIsALeadOnce()
    {
        const string block = "        Open(\"{0}\");\n        int size = Measure();\n        Write(size);\n        Close();\n";
        Change(
            "src/A.cs",
            $"class A\n{{\n    void B()\n    {{\n{block.Replace("{0}", "one", StringComparison.Ordinal)}        Log();\n{block.Replace("{0}", "two", StringComparison.Ordinal)}    }}\n}}\n",
            before: null);

        SimilarMethods pair = Assert.Single((await RunAsync()).Similar);

        Assert.Equal(("B", 5, 10, 4), (pair.Name, pair.Changed.First, pair.Other.First, pair.SameLines));
        Assert.Equal("`B` at `src/A.cs:5` repeats 4 lines of `src/A.cs:10`", SkepticReportWriter.Describe(pair));
    }

    /// <summary>A few other lines in between make one place, and the rest of a long file is another.</summary>
    [Theory]
    [InlineData(2, 1)]
    [InlineData(40, 2)]
    public async Task TwoRepeatsInOneFileAreTwoLeadsWhenTheyStandApart(int between, int leads)
    {
        const string one = "        Open(first);\n        int size = Measure();\n        Write(size);\n        Close();\n";
        const string two = "        Lock(second);\n        int age = Compare();\n        Erase(age);\n        Unlock();\n";
        _services.Write("src/Other.cs", $"class Other\n{{\n    void C()\n    {{\n{one}{string.Concat(Enumerable.Range(0, between).Select(at => $"        Step{at}();\n"))}{two}    }}\n}}\n");
        Change("src/A.cs", $"class A\n{{\n    void B()\n    {{\n{one}        Log();\n{two}    }}\n}}\n", before: null);

        Assert.Equal(leads, (await RunAsync()).Similar.Count);
    }

    [Theory]
    [InlineData("        Name = one.Name,\n        Size = one.Size,\n        Path = one.Path,\n        Kind = one.Kind,\n")]
    [InlineData("        return <div\n          id=\"one\"\n          className={BUTTON}\n        >\n")]
    [InlineData("        ArgumentNullException.ThrowIfNull(one);\n        ArgumentNullException.ThrowIfNull(two);\n        Open(one);\n        Close(two);\n")]
    public async Task AListOfValuesAndChecksOfArgumentsAreNotRepetition(string block)
    {
        _services.Write("src/Other.cs", $"class Other\n{{\n    void C()\n    {{\n{block}    }}\n}}\n");
        Change("src/A.cs", $"class A\n{{\n    void B()\n    {{\n{block}    }}\n}}\n", before: null);

        Assert.Empty((await RunAsync()).Similar);
    }

    [Fact]
    public async Task AnotherFileThatCannotBeReadStopsNothing()
    {
        const string block = "        Open(1440);\n        int size = Measure();\n        Write(size);\n        Close();\n";
        _services.Write("src/Limits.cs", "class Limits\n{\n    internal const int MostMinutes = 1440;\n}\n");
        _services.Write("src/Locked.cs", $"class Locked\n{{\n    void C()\n    {{\n{block}    }}\n}}\n");
        _services.Files.FailWhen(operation => operation.Path?.EndsWith("Locked.cs", StringComparison.Ordinal) == true && operation.Name == "ReadAllText", new IOException("locked"));
        Change("src/A.cs", $"class A\n{{\n    void B()\n    {{\n{block}    }}\n}}\n", before: null);

        SkepticFacts facts = await RunAsync();

        Assert.Equal("`MostMinutes` at `src/Limits.cs:3`", Assert.Single(facts.Findings).Proof);
        Assert.Empty(facts.Similar);
    }

    [Fact]
    public async Task CodeThatLooksWrongIsAskedAboutWithoutWorkersToo()
    {
        Change("src/A.cs", "class A\n{\n    void B()\n    {\n        try { Go(); }\n        catch (IOException) { }\n        int a = int.Parse(x);\n    }\n}\n", before: null);

        MethodQuestions only = Assert.Single((await RunAsync()).Questions);

        Assert.Equal(("B", "i"), (only.Name, only.Letters));
        Assert.Equal("line 6 catches an error and does nothing with it", Assert.Single(only.Hints));
    }

    [Fact]
    public async Task AReviewOfMajorProblemsSkipsWhatIsMinor()
    {
        _least = ReviewFixLevel.Major;
        Change("src/A.cs", With("class A { void B({0}) { } }", 9), before: null);

        Assert.Empty((await RunAsync()).Findings);
    }

    Task<SourceIndexReading> ISourceIndex.ReadAsync(string root, CancellationToken cancellationToken) => Task.FromResult(new SourceIndexReading(_indexed, null));

    private static string With(string code, int parameters) =>
        code.Replace("{0}", string.Join(", ", Enumerable.Range(0, parameters).Select(at => $"int p{at}")), StringComparison.Ordinal);

    private static string Statements(int count) => string.Concat(Enumerable.Range(0, count).Select(at => string.Create(CultureInfo.InvariantCulture, $"Go({at});\n")));

    private void Index(string path, string text, params SourceSpan[] methods) =>
        _indexed[path] = new IndexedSource(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))), new SourceOutline()) { Methods = methods };

    private void Change(string path, string now, string? before, params int[] added)
    {
        _services.Write(path, now);
        if (before is not null)
            _services.WriteAt("base123", path, before);
        string[] lines = now.TrimEnd('\n').Split('\n');
        _changed.Add(new ReviewChangedFile(path, null, before is null ? ReviewChangeKind.Added : ReviewChangeKind.Modified,
            added.Length == 0 ? [new ReviewChangeHunk(1, 1, [], lines)] : [.. added.Select(line => new ReviewChangeHunk(line, line, [], [lines[line - 1]]))]));
    }

    private Task<SkepticFacts> RunAsync()
    {
        string[] listed = [.. _services.Files.EnumerateFiles(_services.Root, "*", recursive: true).Select(one => Path.GetRelativePath(_services.Root, one).Replace('\\', '/'))];
        CodeFacts facts = new(
            new ChangedSourceReader(_services.Files, this),
            _services.Get<TestFacts>(),
            _services.Get<SizeFacts>(),
            _services.Get<TypedNumbers>(),
            _services.Get<ISimilarCodeFinder>(),
            _services.Get<RepeatedLineFinder>(),
            _services.Get<MethodQuestionFinder>());
        SkepticFacts known = new(
            _services.Root,
            new ReviewedChange("base123", _changed),
            new CodeFingerprint("code", new Dictionary<string, string>()),
            new ReviewSkeptic { MinimumSeverity = _least },
            new ReviewRuleSet([], []),
            _tests);
        return facts.AddAsync(known, listed, hasWorkers: false, TestContext.Current.CancellationToken);
    }
}
