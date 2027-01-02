using System.Security.Cryptography;
using System.Text;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Rules;

/// <summary>Rules over files that only the code index can read, with the file's own text beside it.</summary>
public sealed class IndexedRuleTests : ISourceIndex
{
    private const string Root = "/repo";

    private readonly InMemoryFileSystem _files = new();
    private readonly Dictionary<string, IndexedSource> _indexed = new(StringComparer.Ordinal);

    [Fact]
    public async Task ATypeIsJudgedByTheWordAndTheModifiersInItsOwnLanguage()
    {
        Index(
            "app/Clock.swift",
            "public protocol Clock {}\n@MainActor\npublic final class Model {}\nextension Model {}\n",
            new SourceOutline { Types = [new("interface", "Clock", 1, []), new("class", "Model", 2, []), new("class", "Model", 4, [])] });

        Assert.Equal(["Model:2", "Model:4"], await FoundAsync(Rule() with { TypesAllowed = ["protocol"] }));
        Assert.Equal(["Model:2"], await FoundAsync(Rule() with { ModifiersForbidden = ["final"] }));
        Assert.Equal(["Clock:1", "Model:2"], await FoundAsync(Rule() with { TypeNamesForbidden = ".", PublicOnly = true }));
    }

    [Fact]
    public async Task ATypeWhoseTextIsNotFoundKeepsWhatTheIndexSaid()
    {
        Index("app/a.ts", "x\n", new SourceOutline { Types = [new("class", "Made", 1, ["public"])] });

        Assert.Equal(["Made:1"], await FoundAsync(Rule() with { TypesAllowed = ["interface"], PublicOnly = true }));
    }

    [Fact]
    public async Task AMemberOfAnythingIsFoundWithAndWithoutWhatStandsBeforeIt()
    {
        Index(
            "app/main.rs",
            "fn main() { panic!(1); a != b; }\n",
            new SourceOutline { Uses = [new("fs::read().unwrap", 1), new("unwrap", 2), new("x.unwrap_or", 3), new("fetch", 4)] });

        Assert.Equal(["fs::read().unwrap:1", "unwrap:2"], await FoundAsync(Rule() with { UsesForbidden = ["*.unwrap"] }));
        Assert.Equal(["panic!:1", "fetch:4"], await FoundAsync(Rule() with { UsesForbidden = ["fetch", "panic!"] }));
    }

    [Fact]
    public async Task ATypeThatIsOnlyNamedIsNoUseAndAMemberOfItIs()
    {
        Index(
            "app/a.swift",
            "func at(day: Date) -> Date { Date.now }\nlet task = URLSession.shared.dataTask(url)\n// Date.now\nlet a = \"Date.now\" + upDate.now + a.Date.now\n",
            new SourceOutline());

        Assert.Equal(["Date.now:1"], await FoundAsync(Rule() with { UsesForbidden = ["Date", "Date.now"] }));
        Assert.Equal(["URLSession.shared:2"], await FoundAsync(Rule() with { UsesForbidden = ["URLSession.*"] }));
        Assert.Equal(["URLSession.shared.dataTask:2"], await FoundAsync(Rule() with { UsesForbidden = ["*.dataTask"] }));
    }

    [Fact]
    public async Task ACallIsFoundByItsWholeChainAndAnImportIsNoUse()
    {
        Index(
            "app/a.ts",
            "import window.localStorage.setItem;\nwindow.localStorage?.setItem(a);\nb().setItem(process.env.KEY);\n",
            new SourceOutline { Uses = [new("setItem", 2), new("setItem", 3)], Imports = [new("x", 1)] });

        Assert.Equal(["process.env:3"], await FoundAsync(Rule() with { UsesForbidden = ["process.*"] }));
        Assert.Equal(["window.localStorage.setItem:2"], await FoundAsync(Rule() with { UsesForbidden = ["window.localStorage.setItem"] }));
        Assert.Equal(["setItem:2", "window.localStorage.setItem:2", "setItem:3"], await FoundAsync(Rule() with { UsesForbidden = ["*.setItem"] }));
    }

    [Fact]
    public async Task AnApostropheInTheTextOfAnElementOpensNoText()
    {
        Index("app/a.tsx", "<p>Don't say secret here, it isn't one</p>\nconst a = 'a secret';\n", new SourceOutline());

        Assert.Equal(["secret:2"], await FoundAsync(Rule() with { TextForbidden = "secret" }));
    }

    [Fact]
    public async Task TheTestsInsideARustFileAreLeftOut()
    {
        Index(
            "app/main.rs",
            "fn main() {}\n#[cfg(test)]\nmod tests {\n    fn a() { \"secret\"; }\n}\nfn after() { \"secret\"; }\n",
            new SourceOutline
            {
                Uses = [new("a.unwrap", 4), new("b.unwrap", 6)],
                Types = [new("struct", "Fake", 4, [])],
                Imports = [new("super::*", 4)]
            });

        Assert.Equal(
            ["b.unwrap:6", "secret:6"],
            await FoundAsync(Rule() with { UsesForbidden = ["*.unwrap"], TypesAllowed = ["trait"], ImportsForbidden = ["super"], TextForbidden = "secret" }));
    }

    [Theory]
    [InlineData("a.ts", "// \"no\"\nconst a = \"yes 1\"; /* 'no' */ const b = 'yes 2';\nconst c = `yes\n3`;\n", "yes 1:2|yes 2:2|yes\n3:3")]
    [InlineData("a.tsx", "<p>don't</p>\n<p title=\"yes\">it</p>\n", "yes:2")]
    [InlineData("a.swift", "let a = \"\"\"\nyes \"1\"\n\"\"\"\nlet b = \"say \\\"yes\\\"\"\n", "\nyes \"1\"\n:1|say \\\"yes\\\":4")]
    [InlineData("a.rs", "fn a<'x>(b: &'x str) { \"yes\n1\"; 'n'; r#\"yes \"2\"\"#; }\n", "yes\n1:1|yes \"2\":2")]
    public async Task OnlyTextInQuotesCountsAsText(string file, string text, string expected)
    {
        Index($"app/{file}", text, new SourceOutline());

        Assert.Equal(expected.Split('|'), await FoundAsync(Rule() with { TextForbidden = @"(?s).+" }));
    }

    [Fact]
    public async Task AFileThatChangedSinceItWasIndexedIsReportedAndNotJudged()
    {
        Index("app/a.ts", "fetch();\n", new SourceOutline { Uses = [new("fetch", 1)] });
        Index("app/b.ts", "fetch();\n", new SourceOutline { Uses = [new("fetch", 1)] });
        _files.WriteAllText($"{Root}/app/a.ts", "changed();\n");
        _files.WriteAllText($"{Root}/app/new.ts", "fetch();\n");

        ReviewRuleResult result = await CheckAsync(Rule() with { UsesForbidden = ["fetch"], OptionalServicesForbidden = true }, "app/a.ts", "app/b.ts", "app/new.ts");

        Assert.Equal("app/b.ts", Assert.Single(result.Breaches).Path);
        Assert.Equal(
            [
                "Rule `rule` did not look for optional services in .ts files: they can be seen only in C#.",
                "What 2 file(s) declare and use was not checked, such as `app/a.ts`: the code index has not seen them as they are now. Run `codegraph sync`."
            ],
            result.Remarks);
    }

    [Fact]
    public async Task TheIndexIsNotReadWhenNoRuleLooksInsideSuchAFile()
    {
        _files.CreateDirectory($"{Root}/app");
        _files.WriteAllText($"{Root}/app/a.ts", "fetch();\n");

        ReviewRuleResult result = await CheckAsync(Rule() with { FileNamesForbidden = "^b" }, "app/a.ts");

        Assert.Empty(result.Remarks);
        Assert.Equal(0, _reads);
    }

    private int _reads;

    /// <inheritdoc />
    Task<SourceIndexReading> ISourceIndex.ReadAsync(string root, CancellationToken cancellationToken)
    {
        _reads++;
        return Task.FromResult(new SourceIndexReading(_indexed, null));
    }

    private static ReviewRule Rule() => new() { Id = "rule", Why = "Because", In = ["app/**"] };

    private void Index(string path, string text, SourceOutline outline)
    {
        _files.CreateDirectory($"{Root}/app");
        _files.WriteAllText($"{Root}/{path}", text);
        _indexed[path] = new IndexedSource(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))), outline);
    }

    private async Task<string[]> FoundAsync(ReviewRule rule)
    {
        ReviewRuleResult result = await CheckAsync(rule, [.. _indexed.Keys]);
        Assert.Empty(result.Remarks);
        return [.. result.Breaches.Select(one => $"{one.Subject}:{one.Line}")];
    }

    private Task<ReviewRuleResult> CheckAsync(ReviewRule rule, params string[] paths) =>
        new ReviewRuleChecker(_files, [new CSharpSourceOutliner()], this).CheckAsync(Root, paths, [rule], TestContext.Current.CancellationToken);
}
