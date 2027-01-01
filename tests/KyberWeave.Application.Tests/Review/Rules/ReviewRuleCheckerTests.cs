using KyberWeave.Application.Review.Rules;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Rules;

/// <summary>Every kind of check finds a planted mistake and stays silent on the clean twin beside it.</summary>
public sealed class ReviewRuleCheckerTests
{
    private const string Root = "/repo";

    private readonly InMemoryFileSystem _files = new();

    [Fact]
    public void AnythingButAnInterfaceInContractsIsABreach()
    {
        ReviewRuleResult result = Check(
            Rule("only-interfaces", "src/Contracts/**") with { TypesAllowed = ["interface"] },
            ("src/Contracts/IStore.cs", "public interface IStore;"),
            ("src/Contracts/Row.cs", "// class Nothing\npublic sealed record Row(int Id);\npublic enum Kind { A }\npublic delegate void Done();"),
            ("src/Domain/Row.cs", "public sealed record Other(int Id);"));

        Assert.Equal(["Row:2", "Kind:3", "Done:4"], Found(result));
    }

    [Fact]
    public void ATestFileOutsideTheTestFoldersIsABreachOfItsName()
    {
        ReviewRuleResult result = Check(
            Rule("test-files", "**/*.cs") with { NotIn = ["tests/**"], FileNamesForbidden = @"Tests?\.cs$" },
            ("src/App/StoreTests.cs", "class A;"),
            ("src/App/Contest.cs", "class B;"),
            ("tests/App/StoreTests.cs", "class C;"));

        ReviewRuleBreach breach = Assert.Single(result.Breaches);
        Assert.Equal("src/App/StoreTests.cs", breach.Path);
        Assert.True(breach.IsWholeFile);
    }

    [Fact]
    public void AClassNamedTestInAProductFolderIsABreach()
    {
        ReviewRuleResult result = Check(
            Rule("test-classes", "src/**") with { TypeNamesForbidden = "Tests?$" },
            ("src/App/Store.cs", "class Store { class StoreTest { } }"),
            ("tests/App/Store.cs", "class StoreTest;"));

        Assert.Equal(["StoreTest:1"], Found(result));
    }

    [Fact]
    public void AForbiddenMemberIsFoundHoweverItIsSpelledAndNotInACommentATextOrNameof()
    {
        ReviewRuleResult result = Check(
            Rule("no-clock", "**") with { UsesForbidden = ["DateTime.UtcNow", "File.*", "new Random"] },
            ("src/App/Clock.cs",
                """
                // DateTime.UtcNow
                class Clock
                {
                    string Text = "DateTime.UtcNow";
                    string Name = nameof(DateTime.UtcNow);
                    DateTime A = DateTime.UtcNow;
                    DateTime B = global::System.DateTime.UtcNow.AddDays(1);
                    bool C = System.IO.File.Exists("x");
                    object D = new System.Random();
                    object E = my.DateTime.UtcNow;
                    object F = MyFile.Exists("x");
                }
                """));

        Assert.Equal(["DateTime.UtcNow:6", "DateTime.UtcNow:7", "File.Exists:8", "new Random:9"], Found(result));
    }

    [Theory]
    [InlineData("class A(IStore? store = null);", "IStore store:1")]
    [InlineData("class A { public A(TimeProvider? time = null) { } }", "TimeProvider time:1")]
    [InlineData("class A { readonly IStore _s; public A(IStore? store) { _s = store ?? new Store(); } }", "IStore store:1")]
    [InlineData("class A(IStore? store) { readonly IStore _s = store ?? new Store(); }", "IStore store:1")]
    public void AnInjectedServiceTheCallerMayLeaveOutIsABreach(string code, string found)
    {
        ReviewRuleResult result = Check(
            Rule("required", "**") with { OptionalServicesForbidden = true }, ("src/App/A.cs", code));

        Assert.Equal([found], Found(result));
    }

    [Theory]
    [InlineData("class A(IStore store);")]
    [InlineData("class A(IReadOnlyList<int>? rows = null, IProgress<int>? progress = null, int size = 3);")]
    [InlineData("class A { readonly IStore _s; public A(IStore store) { _s = store ?? throw new ArgumentNullException(nameof(store)); } }")]
    [InlineData("class A { void Run(IStore? store = null) { } }")]
    [InlineData("record Options(IStore? Store = null);")]
    public void AServiceTheCallerMustGiveAndPlainDataAreNot(string code)
    {
        ReviewRuleResult result = Check(
            Rule("required", "**") with { OptionalServicesForbidden = true }, ("src/App/A.cs", code));

        Assert.Empty(result.Breaches);
    }

    [Fact]
    public void ImportsTextsModifiersAndReferencesAreChecked()
    {
        ReviewRuleResult imports = Check(
            Rule("imports", "**") with { ImportsForbidden = ["Npgsql"] },
            ("src/A.cs", "using Npgsql;\nusing Npgsql.Types;\nusing NpgsqlOther;"));
        ReviewRuleResult texts = Check(
            Rule("texts", "**") with { TextForbidden = "(?i)select .* from" },
            ("src/A.cs", "// select a from b\nclass A { string S = \"SELECT id FROM t\"; string T = $\"select {1} from t\"; }"));
        ReviewRuleResult modifiers = Check(
            Rule("open", "**") with { ModifiersForbidden = ["sealed"], PublicOnly = true },
            ("src/A.cs", "public sealed class A;\nsealed class B;\npublic class C;"));
        ReviewRuleResult references = Check(
            Rule("references", "src/Contracts/**") with { ReferencesAllowed = ["Domain"], ReferencesForbidden = ["Npgsql"] },
            ("src/Contracts/Contracts.csproj",
                """
                <Project>
                  <ItemGroup>
                    <ProjectReference Include="..\Domain\Domain.csproj" />
                    <ProjectReference Include="../Data/Data.csproj" />
                    <PackageReference Include="Npgsql" />
                    <PackageReference Include="Polly" />
                  </ItemGroup>
                </Project>
                """));

        Assert.Equal(["Npgsql:1", "Npgsql.Types:2"], Found(imports));
        Assert.Equal(["SELECT id FROM:2"], Found(texts));
        Assert.Equal(["A:1"], Found(modifiers));
        Assert.Equal(["Data:4", "Npgsql:5"], Found(references));
    }

    [Fact]
    public void AnExceptionAcceptsTheNameOrTheFileItSaysAndIsReportedWhenNothingNeedsIt()
    {
        ReviewRule rule = Rule("only-interfaces", "src/Contracts/**") with
        {
            TypesAllowed = ["interface"],
            Except =
            [
                new ReviewRuleExemption("Row", "Shared with the client."),
                new ReviewRuleExemption("src/Contracts/Old.cs", "Moves next month."),
                new ReviewRuleExemption("Gone", "Was there once.")
            ]
        };

        ReviewRuleResult result = Check(
            rule,
            ("src/Contracts/Row.cs", "record Row; record Rows;"),
            ("src/Contracts/Old.cs", "class One; class Two;"));

        Assert.Equal(["Rows:1"], Found(result));
        Assert.Contains("`Gone`", Assert.Single(result.Remarks), StringComparison.Ordinal);
    }

    [Fact]
    public void WhatCouldNotBeCheckedIsSaidAndNeverLooksLikeAPass()
    {
        ReviewRuleResult result = new ReviewRuleChecker(_files, [new CSharpSourceOutliner(), new ProjectFileOutliner()]).Check(
            Root,
            ["web/app.zig", "web/app.swift", "src/Missing.cs", "src/Bad.csproj"],
            [
                Rule("types", "**") with { TypesAllowed = ["interface"] },
                Rule("references", "**/*.csproj") with { ReferencesForbidden = ["Data"] },
                Rule("nowhere", "lib/**") with { TypesAllowed = ["interface"] }
            ],
            TestContext.Current.CancellationToken);

        Assert.Empty(result.Breaches);
        Assert.Contains(result.Remarks, one => one.Contains("`nowhere` covers no file", StringComparison.Ordinal));
        Assert.Contains(result.Remarks, one => one.Contains("`types` was not checked in .swift files", StringComparison.Ordinal));
        Assert.Contains(result.Remarks, one => one.Contains("`src/Missing.cs` was not checked", StringComparison.Ordinal));
        Assert.Contains(result.Remarks, one => one.Contains("`src/Bad.csproj` was not checked", StringComparison.Ordinal));
    }

    private static ReviewRule Rule(string id, params string[] covers) => new() { Id = id, Why = "Because", In = covers };

    private static string[] Found(ReviewRuleResult result) => [.. result.Breaches.Select(one => $"{one.Subject}:{one.Line}")];

    private ReviewRuleResult Check(ReviewRule rule, params (string Path, string Text)[] sources)
    {
        foreach ((string path, string text) in sources)
        {
            string full = Path.Combine(Root, path);
            _files.CreateDirectory(Path.GetDirectoryName(full)!);
            _files.WriteAllText(full, text);
        }

        return new ReviewRuleChecker(_files, [new CSharpSourceOutliner(), new ProjectFileOutliner()])
            .Check(Root, [.. sources.Select(source => source.Path)], [rule], TestContext.Current.CancellationToken);
    }
}
