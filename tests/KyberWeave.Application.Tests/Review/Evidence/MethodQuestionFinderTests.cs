using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using KyberWeave.Application.Review.Evidence;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Evidence;

/// <summary>Each changed method gets the questions that fit what it uses, and no other.</summary>
public sealed class MethodQuestionFinderTests : ISourceIndex, IDisposable
{
    private readonly InMemoryReviewServices _services = new();
    private readonly Dictionary<string, IndexedSource> _indexed = new(StringComparer.Ordinal);
    private readonly List<string> _notes = [];

    public void Dispose() => _services.Dispose();

    [Theory]
    [InlineData("node.GetProperty(\"name\").GetString();", "a")]
    [InlineData("int.Parse(parts[0]);", "ab")]
    [InlineData("rows.Take(limit).ToArray();", "c")]
    [InlineData("File.Delete(path);", "d")]
    [InlineData("await A(); await B();", "e")]
    [InlineData("foreach (X one in all)\n            await Save(one);", "e")]
    [InlineData("names.ToHashSet();", "f")]
    [InlineData("// int.Parse(\"Take(3)\")\n        Save(\"File.Delete(x)\");", "m")]
    public async Task TheCodeChoosesTheLetters(string code, string letters)
    {
        IReadOnlyList<MethodQuestions> asked = await AskAsync("src/A.cs", $"class A\n{{\n    void B()\n    {{\n        {code}\n    }}\n}}\n", 5);

        Assert.Equal(letters, string.Concat(asked.Select(one => one.Letters)));
    }

    [Fact]
    public async Task ACommentWithSeveralEndingsIsAPromiseToCheck()
    {
        const string text = "class A\n{\n    /// <summary>Never null.</summary>\n    string B(int a)\n    {\n        if (a < 0) return \"\";\n        if (a > 9) return \"9\";\n        return \"5\";\n    }\n}\n";

        MethodQuestions asked = Assert.Single(await AskAsync("src/A.cs", text, 6));

        Assert.Equal(("src/A.cs", "B", 4, 9, "h"), (asked.Path, asked.Name, asked.First, asked.Last, asked.Letters));
        Assert.Equal("it ends on the lines 6, 7, 8", Assert.Single(asked.Hints));
    }

    [Fact]
    public async Task AFieldThatWasNeverRecordedIsAQuestionForTheMethodThatReadsIt()
    {
        _services.Write("tests/Fixtures/one.json", """{ "name": "a", "line": 3, "file": "b" }""");

        IReadOnlyList<MethodQuestions> asked = await AskAsync(
            "src/A.cs",
            "class A\n{\n    void B(X x)\n    {\n        Save(x[\"name\"], x[\"line\"], x[\"file\"]);\n    }\n\n    void C(X x)\n    {\n        Save(x[\"lines\"]);\n    }\n}\n",
            5, 10);

        Assert.Equal([("B", "m"), ("C", "g")], asked.Select(one => (one.Name, one.Letters)));
        Assert.Equal("no recording holds `lines`, read on line 10", Assert.Single(asked[1].Hints));
    }

    [Fact]
    public async Task AShortMethodGetsOnlyTheGeneralQuestionAndAnUntouchedOneOrATestGetsNone()
    {
        const string text = "class A\n{\n    void B()\n    {\n        File.Delete(x);\n    }\n\n    void C() => File.Delete(x);\n}\n";

        MethodQuestions only = Assert.Single(await AskAsync("src/A.cs", text, 8));
        Assert.Equal(("C", "m"), (only.Name, only.Letters));
        Assert.Empty(await AskAsync("tests/ATests.cs", text, 5));
    }

    /// <summary>Outside C# the index says where methods are, and an index of an older file says nothing.</summary>
    [Fact]
    public async Task AnotherLanguageNeedsAnIndexOfTheFileAsItIs()
    {
        const string text = "fn a() {\n    let b = read();\n    b.parse().unwrap()\n}\n";
        _indexed["src/a.rs"] = Indexed(text);
        Assert.Equal("a", Assert.Single(await AskAsync("src/a.rs", text, 3)).Letters);

        _indexed["src/a.rs"] = Indexed("older");
        Assert.Empty(await AskAsync("src/a.rs", text, 3));
    }

    [Fact]
    public async Task AVeryLargeChangeKeepsTheMethodsWithTheMostQuestions()
    {
        StringBuilder text = new("class A\n{\n");
        for (int at = 0; at < 60; at++)
            _ = text.Append(CultureInfo.InvariantCulture, $"    void B{at}()\n    {{\n        {(at == 59 ? "File.Delete(int.Parse(a[0]));" : "int.Parse(a[0]);")}\n    }}\n");

        IReadOnlyList<MethodQuestions> asked = await AskAsync("src/A.cs", text.Append("}\n").ToString(), [.. Enumerable.Range(1, 242)]);

        Assert.Equal(49, asked.Count);
        Assert.Equal("B59", asked[^1].Name);
        Assert.Contains("11 of 60 changed methods", Assert.Single(_notes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AVeryLargeChangeLeavesOutTheShortestMethodsThatNothingFits()
    {
        StringBuilder text = new("class A\n{\n    void Short() => Save();\n    void Fits()\n    {\n        File.Delete(x);\n    }\n");
        for (int at = 0; at < 99; at++)
            _ = text.Append(CultureInfo.InvariantCulture, $"    void B{at}()\n    {{\n        Save();\n    }}\n");

        IReadOnlyList<MethodQuestions> asked = await AskAsync("src/A.cs", text.Append("}\n").ToString(), [.. Enumerable.Range(1, 404)]);

        Assert.Equal(100, asked.Count);
        Assert.Equal(("Fits", "d"), (asked[0].Name, asked[0].Letters));
        Assert.Contains("1 of 101 changed methods", Assert.Single(_notes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileThatCannotBeReadIsNamedAndStopsNothing()
    {
        _services.Files.FailWhen(operation => operation.Path?.EndsWith("A.cs", StringComparison.Ordinal) == true && operation.Name == "ReadAllBytes", new IOException("locked"));

        Assert.Empty(await AskAsync("src/A.cs", "class A\n{\n    void B()\n    {\n        int.Parse(a[0]);\n    }\n}\n", 5));

        Assert.Equal("`src/A.cs` could not be read, so the checks of single methods left it out.", Assert.Single(_notes));
    }

    /// <summary>A changed link comes without lines, and what it leads to is no part of the change.</summary>
    [Fact]
    public async Task AFileWithoutNewLinesIsNotRead()
    {
        _services.Files.FailWhen(operation => operation.Path?.EndsWith("A.cs", StringComparison.Ordinal) == true && operation.Name.StartsWith("Read", StringComparison.Ordinal), new IOException("read"));

        Assert.Empty(await AskAsync("src/A.cs", "class A\n{\n    void B()\n    {\n        int.Parse(a[0]);\n    }\n}\n"));

        Assert.Empty(_notes);
    }

    Task<SourceIndexReading> ISourceIndex.ReadAsync(string root, CancellationToken cancellationToken) => Task.FromResult(new SourceIndexReading(_indexed, null));

    private static IndexedSource Indexed(string text) =>
        new(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))), new SourceOutline()) { Methods = [new SourceSpan("a", 1, 4)] };

    private async Task<IReadOnlyList<MethodQuestions>> AskAsync(string path, string text, params int[] changed)
    {
        _services.Write(path, text);
        string[] listed = [path, .. _services.Files.EnumerateFiles(_services.Root, "*.json", recursive: true).Select(one => Path.GetRelativePath(_services.Root, one).Replace('\\', '/'))];
        ReviewedChange change = new(
            "base123", [new ReviewChangedFile(path, null, ReviewChangeKind.Modified, [.. changed.Select(line => new ReviewChangeHunk(line, line, [], ["added"]))])]);
        IReadOnlyList<ChangedSource> sources = await new ChangedSourceReader(_services.Files, this).ReadAsync(_services.Root, change, _notes, TestContext.Current.CancellationToken);
        return _services.Get<MethodQuestionFinder>().Find(_services.Root, listed, sources, _notes);
    }
}
