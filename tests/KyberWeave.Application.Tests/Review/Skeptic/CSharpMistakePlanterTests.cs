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

    [Theory]
    [InlineData("return a < 3;", 5, "a < 3", "a <= 3", "return (M.On(7) ? (a <= 3) : (a < 3));")]
    [InlineData("return a < 3;", 5, "return a < 3;", "return true", "return (M.On(7) ? (true) : (a < 3));")]
    [InlineData("Save(a, 1);", 7, "Save(a, 1);", "", "if (M.On(7)) {  } else { Save(a, 1);")]
    [InlineData("Save(a, 1);", 5, "Save(a,  1)", "Save(a, 2)", "Save(a, (M.On(7) ? (2) : (1)));")]
    [InlineData("x.Save(a);", 5, "Save", "Drop", "(M.On(7) ? (x.Drop(a)) : (x.Save(a)))")]
    [InlineData("if (a < 3) Save();", 5, "if (a < 3)", "if (true)", "if ((M.On(7) ? (true) : (a < 3))) Save();")]
    public void ANamedMistakeStandsBehindItsNumber(string code, int line, string old, string broken, string expected)
    {
        PlantedFile planted = PlantAsked(code, new AskedMistake("A.cs", line, old, broken));

        DeliberateMistake mistake = Assert.Single(planted.Mistakes);
        Assert.Equal((7, 5), (mistake.Id, mistake.Line));
        Assert.Contains(expected, planted.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("return a < 3;", 5, "a > 3", "a >= 3")]
    [InlineData("return a < 3;", 11, "a < 3", "a <= 3")]
    [InlineData("return a < 3;", 5, "a < 3", "a < (")]
    [InlineData("int b = 3;", 5, "int b = 3;", "")]
    [InlineData("const int b = 3;", 5, "3", "4")]
    [InlineData("return a < 3;", 5, " ", "x")]
    public void AMistakeThatIsNotThereOrCannotStandBehindASwitchIsNotMade(string code, int line, string old, string broken) =>
        Assert.Empty(PlantAsked(code, new AskedMistake("A.cs", line, old, broken)).Mistakes);

    [Fact]
    public void TwoMistakesInTheSamePlaceAreTriedOnTheirOwn()
    {
        PlantedFile planted = PlantAsked("return a < 3;", new AskedMistake("A.cs", 5, "a < 3", "a <= 3"), new AskedMistake("A.cs", 5, "a < 3", "a > 3"));

        Assert.Equal([7, 8], planted.Mistakes.Select(one => one.Id));
        Assert.Contains("return (M.On(8) ? (a > 3) : (M.On(7) ? (a <= 3) : (a < 3)));", planted.Text, StringComparison.Ordinal);
    }

    private static PlantedFile PlantAsked(string code, params AskedMistake[] asked) => new CSharpMistakePlanter().PlantAsked(
        "A.cs", $"class A\n{{\n    bool B(int a)\n    {{\n        {code}\n    }}\n}}", asked.Index().ToDictionary(one => one.Index + 7, one => one.Item), None, "M");

    private static PlantedFile Plant(string text) =>
        new CSharpMistakePlanter().Plant("A.cs", text, Enumerable.Range(1, 20).ToHashSet(), 7, None, "M");
}
