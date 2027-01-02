using KyberWeave.Application.Tests.Hooks;
using KyberWeave.Core.Docs.Code;
using KyberWeave.Domain.Processes;
using Xunit;

namespace KyberWeave.Application.Tests.Docs.Code;

/// <summary>The lookups that reviewers asked for: each line with a name, each way out of a method, and fields that were never recorded.</summary>
public sealed partial class CodeLookupServiceTests
{
    private const string Shop =
        """
        class Shop
        {
            /// <summary>Gives the price, never null.</summary>
            string Price(int a)
            {
                if (a < 0)
                    return null;
                return "1";
            }

            string Price(string a) => a;
        }
        """;

    [Fact]
    public async Task EachLineWithANameSaysWhetherTheCallerListHasIt()
    {
        FakeProcessRunner runner = ProcessRunner(Mentions(
            ("src/Factory.cs", 8, "public Writer Build() =>"),
            ("src/Factory.cs", 2, "/// <see cref=\"Writer\"/>"),
            ("src/Services.cs", 12, "services.AddSingleton<IWriter, Writer>();"),
            ("src/Writer.cs", 3, "public sealed class Writer"),
            ("docs/writer.md", 1, "# Writer")));

        string response = await Service(Fake(callers: UnlinkedCallers), runner: runner).MentionsAsync("N.Writer", 4_000);

        Assert.StartsWith(Provenance, response, StringComparison.Ordinal);
        Assert.Contains("1 in code, and not linked by the index:\n  src/Services.cs:12  services.AddSingleton<IWriter, Writer>();", response, StringComparison.Ordinal);
        Assert.Contains("1 only in a comment, left out of code_list_callers_of_symbol:\n  src/Factory.cs:2", response, StringComparison.Ordinal);
        Assert.Contains("1 in files of another kind, such as documents and settings:\n  docs/writer.md:1", response, StringComparison.Ordinal);
        Assert.Contains("1 linked by the index, as code_list_callers_of_symbol lists them:\n  src/Factory.cs:8", response, StringComparison.Ordinal);
        Assert.Contains("5 line(s) in 4 file(s) hold 'Writer'", response, StringComparison.Ordinal);
    }

    /// <summary>A setting is no symbol, so it is searched as it is written and nothing is called linked.</summary>
    [Fact]
    public async Task ATextThatIsNoSymbolIsSearchedAsItIs()
    {
        FakeProcessRunner runner = ProcessRunner(Mentions(("src/a.yml", 2, "max-cost-usd: 6"), ("docs/a.md", 5, "Set `max-cost-usd`.")));
        FakeCodeGraphCli cli = Fake();

        string response = await Service(cli, runner: runner).MentionsAsync("max-cost-usd", 4_000);

        Assert.Empty(cli.Calls);
        Assert.Contains("1 in code or settings:\n  src/a.yml:2", response, StringComparison.Ordinal);
        Assert.Contains("1 in documents:\n  docs/a.md:5", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Writer", 1, "", "No line in any text file, tracked or new, holds 'Writer'. Binary files and files that git ignores were not searched.")]
    [InlineData("Writer", 128, "fatal: broken", "The text search failed, so nothing is known about 'Writer'")]
    [InlineData("a\nb", 0, "", "The name must be on one line.")]
    public async Task ASearchWithoutLinesSaysWhy(string name, int exitCode, string output, string says)
    {
        FakeProcessRunner runner = new(new FakeClock()) { Respond = _ => new ProcessRunResult(exitCode, output, false) };

        Assert.Contains(says, await Service(Fake(callers: NoCallers), runner: runner).MentionsAsync(name, 4_000), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EachWayOutStandsNextToThePromise()
    {
        FakeCodeGraphCli cli = Fake();

        string response = await Service(cli, new FakeFileSystem().WithFile("src/Shop.cs", Shop)).WaysOutAsync("Shop.Price", "src/Shop.cs", 4_000);

        Assert.Empty(cli.Calls);
        Assert.Contains(
            """
            Price — src/Shop.cs:4-9
            promises: Gives the price, never null.
            1. line 7: return null  — when a < 0
            2. line 8: return "1"
            Price — src/Shop.cs:11-11
            promises: nothing is written above it
            1. line 11: return a
            """.ReplaceLineEndings("\n"),
            response,
            StringComparison.Ordinal);
    }

    /// <summary>The index finds the method, and the file as it is now is what is read.</summary>
    [Fact]
    public async Task WithoutAFileTheIndexSaysWhereTheMethodIs()
    {
        const string query = """
            [
              { "node": { "kind": "method", "name": "Price", "qualifiedName": "N::Shop::Price", "filePath": "src/Shop.cs", "startLine": 11, "endLine": 11 } },
              { "node": { "kind": "class", "name": "Price", "qualifiedName": "N::Price", "filePath": "src/Gone.cs", "startLine": 1, "endLine": 2 } }
            ]
            """;
        CodeLookupService service = Service(Fake(query: query), new FakeFileSystem().WithFile("src/Shop.cs", Shop));

        string response = await service.WaysOutAsync("Price", null, 4_000);

        Assert.Contains("Price — src/Shop.cs:11-11", response, StringComparison.Ordinal);
        Assert.DoesNotContain("src/Shop.cs:4-9", response, StringComparison.Ordinal);
        Assert.Contains("No method named 'Other.Price' with a body was found", await service.WaysOutAsync("Other.Price", null, 4_000), StringComparison.Ordinal);
        Assert.Contains("must not start with '-'", await service.WaysOutAsync("-v", null, 4_000), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFieldThatWasNeverRecordedIsNamedWithItsLine()
    {
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("src/Parser.cs", "a.GetProperty(\"name\"); a.GetProperty(\"kind\");\na.GetProperty(\"file\"); a.GetProperty(\"lines\");\n")
            .WithFile("tests/Fixtures/one.json", """{ "name": "a", "kind": "b", "file": "c", "line": 1 }""");

        string response = await Service(Fake(), files, ProcessRunner("tests/Fixtures/one.json\0")).RecordedFieldsAsync("src/Parser.cs", null, 4_000);

        Assert.Contains("compared with: tests/Fixtures/one.json", response, StringComparison.Ordinal);
        Assert.Contains("read and never recorded: lines — src/Parser.cs:2", response, StringComparison.Ordinal);
        Assert.Contains("recorded and never read: line", response, StringComparison.Ordinal);
        Assert.Contains("3 of 4 fields the code reads are in 1 recording(s).", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALongListOfFieldsSaysHowManyItLeavesOut()
    {
        string recorded = string.Join(", ", Enumerable.Range(10, 32).Select(at => $"\"f{at}\": 1"));
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("src/Parser.cs", "a.GetProperty(\"f10\");")
            .WithFile("tests/one.json", $"{{ {recorded} }}");

        string response = await Service(Fake(), files, ProcessRunner("tests/one.json\0")).RecordedFieldsAsync("src/Parser.cs", "tests/one.json", 4_000);

        Assert.Contains("f39, f40, … 1 more", response, StringComparison.Ordinal);
        Assert.DoesNotContain("f41", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FieldsWithoutARecordingStayWithinTheBudget()
    {
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("src/Parser.cs", string.Join('\n', Enumerable.Range(0, 200).Select(at => $"a.GetProperty(\"field{at}\");")));

        string response = await Service(Fake(), files, ProcessRunner(string.Empty)).RecordedFieldsAsync("src/Parser.cs", null, 1_000);

        Assert.True(response.Length <= 1_000, $"{response.Length} characters");
        Assert.Contains("read and never recorded: field0 — src/Parser.cs:1", response, StringComparison.Ordinal);
        Assert.Contains("reads 200 JSON field(s), and no recorded JSON belongs to it", response, StringComparison.Ordinal);
    }

    /// <summary>A file of 1 MB can read this many fields. Composing an answer for each number of them would allocate gigabytes.</summary>
    [Fact]
    public async Task ManyFieldsAreFittedWithoutTryingEveryNumberOfThem()
    {
        const int Count = 20_000;
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("src/Parser.cs", string.Join('\n', Enumerable.Range(0, Count).Select(at => $"a.GetProperty(\"f{at}\");")));
        CodeLookupService service = Service(Fake(), files, ProcessRunner(string.Empty));

        long before = GC.GetAllocatedBytesForCurrentThread();
        Task<string> answer = service.RecordedFieldsAsync("src/Parser.cs", null, 1_000);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(answer.IsCompleted, "Only a run on this thread is measured.");
        string response = await answer;
        Assert.InRange(response.Length, 900, 1_000);
        Assert.True(allocated < 1_000_000_000, $"{allocated} bytes");
    }

    [Theory]
    [InlineData("src/Gone.cs", "could not be read in this checkout")]
    [InlineData("src/Plain.cs", "reads no JSON field by a name in quotes")]
    [InlineData("src/Parser.cs", "no recorded JSON belongs to it: no JSON in a test folder holds most of them")]
    [InlineData("src/Short.cs", "reads only 2 JSON field(s), too few to tell which recorded JSON belongs to it. Name that JSON with recordings to compare them: a (line 1), b (line 1).")]
    public async Task WithoutSomethingToCompareTheAnswerSaysSo(string file, string says)
    {
        FakeFileSystem files = new FakeFileSystem().WithFile("src/Plain.cs", "class Plain;")
            .WithFile("src/Parser.cs", "a.GetProperty(\"lines\"); a.GetProperty(\"name\"); a.GetProperty(\"kind\");")
            .WithFile("src/Short.cs", "a.GetProperty(\"a\"); a.GetProperty(\"b\");");

        Assert.Contains(says, await Service(Fake(), files, ProcessRunner(string.Empty)).RecordedFieldsAsync(file, null, 4_000), StringComparison.Ordinal);
    }
}
