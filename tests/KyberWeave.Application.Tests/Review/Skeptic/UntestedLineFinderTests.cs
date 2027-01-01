using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>The changed lines no test ran: from every report of this run, and from no older one.</summary>
public sealed class UntestedLineFinderTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();

    public void Dispose() => _services.Dispose();

    [Theory]
    [InlineData("/build/agent/src/Shop/Cart.cs", "")]
    [InlineData("Cart.cs", "<sources><source>/build/agent/src/Shop/</source></sources>")]
    [InlineData("src\\Shop\\Cart.cs", "")]
    public void AReportIsReadHoweverItNamesTheFile(string name, string sources)
    {
        _services.Write("artifacts/coverage/run/a.cobertura.xml", Cobertura(name, sources, (1, 0), (2, 0), (3, 1), (4, 0)));

        UntestedLines found = Find(SkepticTestData.Adding(("src/Shop/Cart.cs", 2, 5)));

        Assert.True(found.HasReport);
        Assert.Equal(3, found.Measured);
        Assert.Equal([new LineRange("src/Shop/Cart.cs", 2, 2), new LineRange("src/Shop/Cart.cs", 4, 4)], found.Lines);
    }

    [Fact]
    public void ALineThatOneOfTheReportsRanIsTested()
    {
        _services.Write("TestResults/one.xml", Cobertura("src/Shop/Cart.cs", "", (1, 0), (2, 0), (3, 0)));
        _services.Write("coverage/lcov.info", "SF:src/Shop/Cart.cs\nDA:1,4\nDA:2,0\nend_of_record\n");

        Assert.Equal([new LineRange("src/Shop/Cart.cs", 2, 3)], Find(SkepticTestData.Adding(("src/Shop/Cart.cs", 1, 3))).Lines);
    }

    [Fact]
    public void AReportOfAnEarlierRunIsNotRead()
    {
        _services.Write("artifacts/old.xml", Cobertura("src/Shop/Cart.cs", "", (1, 0)));
        _services.Time.Advance(TimeSpan.FromMinutes(5));

        Assert.False(Find(SkepticTestData.Adding(("src/Shop/Cart.cs", 1, 1))).HasReport);
    }

    [Fact]
    public void TestCodeAndBrokenReportsAreLeftOut()
    {
        _services.Write("artifacts/broken.xml", "<coverage><class");
        _services.Write("artifacts/good.xml", Cobertura("tests/Shop.Tests/CartTests.cs", "", (1, 0)));

        Assert.Empty(Find(SkepticTestData.Adding(("tests/Shop.Tests/CartTests.cs", 1, 1))).Lines);
    }

    private static string Cobertura(string file, string sources, params (int Line, int Hits)[] lines) =>
        $"""<coverage>{sources}<packages><package><classes><class filename="{file}"><lines>{string.Concat(lines.Select(line => $"""<line number="{line.Line}" hits="{line.Hits}" />"""))}</lines></class></classes></package></packages></coverage>""";

    private UntestedLines Find(ReviewedChange change) => _services.Get<IUntestedLineFinder>().Find(_services.Root, change, _services.Time.GetUtcNow());
}
