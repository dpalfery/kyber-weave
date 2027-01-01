using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>A new method that looks like another one is a lead; old pairs, tests and plain lookups are not.</summary>
public sealed class SimilarCodeFinderTests : IDisposable
{
    private const string Total =
        """
        class Cart
        {
            decimal Total(List<Line> lines)
            {
                decimal sum = 0;
                foreach (Line line in lines)
                {
                    if (line.Count > 0)
                        sum += Math.Round(line.Price * line.Count, 2);
                }
                return sum;
            }
        }
        """;

    private static readonly string Renamed = Total.Replace("Cart", "Basket", StringComparison.Ordinal)
        .Replace("sum", "amount", StringComparison.Ordinal).Replace("line", "row", StringComparison.Ordinal);

    private readonly InMemoryReviewServices _services = new();

    public void Dispose() => _services.Dispose();

    [Fact]
    public void ACopyWithOtherNamesIsFound()
    {
        _services.Write("src/Cart.cs", Total);
        _services.Write("src/Basket.cs", Renamed);

        SimilarMethods pair = Assert.Single(Find(SkepticTestData.Adding(("src/Basket.cs", 1, 13)), "src/Cart.cs", "src/Basket.cs"));

        Assert.Equal(new LineRange("src/Basket.cs", 3, 12), pair.Changed);
        Assert.Equal(new LineRange("src/Cart.cs", 3, 12), pair.Other);
        Assert.Equal(1, pair.Likeness);
    }

    [Fact]
    public void AnOldPairIsNotThisChange()
    {
        _services.Write("src/Cart.cs", Total);
        _services.Write("src/Basket.cs", Renamed);

        Assert.Empty(Find(SkepticTestData.Adding(("src/Basket.cs", 5, 6)), "src/Cart.cs", "src/Basket.cs"));
    }

    [Fact]
    public void ACopyInATestIsNotReported()
    {
        _services.Write("tests/Shop.Tests/CartTests.cs", Total);
        _services.Write("src/Basket.cs", Renamed);

        Assert.Empty(Find(SkepticTestData.Adding(("src/Basket.cs", 1, 13)), "tests/Shop.Tests/CartTests.cs", "src/Basket.cs"));
    }

    [Fact]
    public void TwoNewMethodsAreOnePairAndAnOverloadInTheSameFileCounts()
    {
        _services.Write("src/Basket.cs", $"{Total}\n{Renamed}");

        SimilarMethods pair = Assert.Single(Find(SkepticTestData.Adding(("src/Basket.cs", 1, 26)), "src/Basket.cs"));

        Assert.Equal((3, 16), (pair.Changed.First, pair.Other.First));
    }

    [Fact]
    public void ACopyInADeletedOrATestFileIsNotThisChange()
    {
        _services.Write("src/Cart.cs", Total);
        _services.Write("tests/Shop.Tests/BasketTests.cs", Renamed);

        Assert.Empty(Find(SkepticTestData.Adding(("tests/Shop.Tests/BasketTests.cs", 1, 13)), "src/Cart.cs", "tests/Shop.Tests/BasketTests.cs"));
        Assert.Empty(Find(new ReviewedChange("base123", [new ReviewChangedFile("src/Basket.cs", null, ReviewChangeKind.Deleted, [])]), "src/Cart.cs"));
    }

    [Fact]
    public void TwoPlainLookupsAreNotACopy()
    {
        _services.Write("src/Names.cs", Lookup("Names", "Colour", "Red", "Green", "Blue", "White"));
        _services.Write("src/Words.cs", Lookup("Words", "Animal", "Dog", "Cat", "Horse", "Cow"));

        Assert.Empty(Find(SkepticTestData.Adding(("src/Words.cs", 1, 12)), "src/Names.cs", "src/Words.cs"));
    }

    private static string Lookup(string type, string of, params string[] names) =>
        $$"""
        class {{type}}
        {
            static string NameOf({{of}} one) => one switch
            {
        {{string.Join('\n', names.Select(name => $"        {of}.{name} => \"{name}\","))}}
                _ => throw new ArgumentOutOfRangeException(nameof(one), one, "{{of}}")
            };
        }
        """;

    private IReadOnlyList<SimilarMethods> Find(ReviewedChange change, params string[] files) =>
        _services.Get<ISimilarCodeFinder>().Find(_services.Root, files, change, TestContext.Current.CancellationToken);
}
