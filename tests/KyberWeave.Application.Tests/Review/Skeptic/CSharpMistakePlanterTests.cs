using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Domain.Review.Skeptic;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>Each mistake sleeps behind its own number, only on the changed lines, and never where it could not compile.</summary>
public sealed class CSharpMistakePlanterTests
{
    private static readonly HashSet<int> None = [];

    [Fact]
    public void EveryMistakeOfALineStandsBehindItsOwnNumber()
    {
        PlantedFile planted = Plant("class A\n{\n    bool B(int a, bool c) => a < 3 && !c;\n}");

        Assert.Equal(["`&&` became `||`", "`<` became `<=`", "the `!` was dropped"], planted.Mistakes.Select(one => one.What));
        Assert.Equal([7, 8, 9], planted.Mistakes.Select(one => one.Id));
        Assert.All(planted.Mistakes, one => Assert.Equal(3, one.Line));
        Assert.Contains("M.On(8) ? ((a) <= (3)) : (a < 3", planted.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ACallIsLeftOutButAGuardIsNot()
    {
        PlantedFile planted = Plant("class A\n{\n    void B(X x)\n    {\n        ArgumentNullException.ThrowIfNull(x);\n        x.Save();\n    }\n}");

        Assert.Equal("the call was left out", Assert.Single(planted.Mistakes).What);
        Assert.Contains("if (!M.On(7)) { x.Save();", planted.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("class A { const bool B = 1 < 2; }")]
    [InlineData("class A { [X(1 < 2)] void B() { } }")]
    [InlineData("class A { void B(bool c = 1 < 2) { } }")]
    [InlineData("class A { int B(string s) { if (int.TryParse(s, out int n)) return n; return 0; } }")]
    [InlineData("class A { object B(IEnumerable<int> all) => from one in all where one < 3 select one; }")]
    public void CodeThatCannotStandBehindASwitchIsLeftAlone(string text) => Assert.Empty(Plant(text).Mistakes);

    [Fact]
    public void UnchangedLinesAndRefusedNumbersGetNoMistake()
    {
        const string text = "class A\n{\n    bool B(int a) => a < 3;\n    bool C(int a) => a > 3;\n}";

        PlantedFile planted = new CSharpMistakePlanter().Plant("A.cs", text, new HashSet<int> { 3, 4 }, 7, new HashSet<int> { 7 }, "M");

        Assert.Equal(8, Assert.Single(planted.Mistakes).Id);
        Assert.Empty(new CSharpMistakePlanter().Plant("A.cs", text, None, 7, None, "M").Mistakes);
    }

    private static PlantedFile Plant(string text) =>
        new CSharpMistakePlanter().Plant("A.cs", text, Enumerable.Range(1, 20).ToHashSet(), 7, None, "M");
}
