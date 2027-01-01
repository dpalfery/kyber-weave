using KyberWeave.Core.Docs.Code;
using Xunit;

namespace KyberWeave.Application.Tests.Docs.Code;

/// <summary>Pins which source lines count as a use the code index did not link.</summary>
public sealed class SymbolMentionScannerTests
{
    private static readonly SourceLocation Definition = new("src/Writer.cs", 3);

    [Theory]
    [InlineData("src/A.cs", "// Writer")]
    [InlineData("src/A.cs", "/* Writer */")]
    [InlineData("src/A.cs", "/* Writer starts here")]
    [InlineData("src/A.cs", "*\tWriter does this")]
    [InlineData("src/A.razor", "@* Writer *@")]
    [InlineData("src/A.xaml", "<!-- Writer -->")]
    [InlineData("src/A.tsx", "{/* Writer */}")]
    [InlineData("src/a.pyi", "# Writer")]
    [InlineData("src/A.PY", "# Writer")]
    public void ACommentLineIsNotAUse(string file, string source) =>
        Assert.Empty(Unlinked(new SymbolMention(new SourceLocation(file, 9), source)));

    [Theory]
    [InlineData("src/A.cs", "/* legacy */ new Writer();")]
    [InlineData("src/A.cs", "*/ new Writer();")]
    [InlineData("src/A.cs", "* Writer.Factor;")]
    [InlineData("src/a.ts", "#writer = new Writer();")]
    public void CodeThatOnlyLooksLikeACommentIsAUse(string file, string source) =>
        Assert.Single(Unlinked(new SymbolMention(new SourceLocation(file, 9), source)));

    [Fact]
    public void AnAttributeThatNamesTheTypeIsNotTakenForItsDeclaration()
    {
        SymbolMention attribute = new(new SourceLocation("src/Writer.cs", 3), "[JsonConverter(typeof(Writer))]");
        SymbolMention declaration = new(new SourceLocation("src/Writer.cs", 4), "public sealed class Writer");

        Assert.Equal([attribute], Unlinked(attribute, declaration));
    }

    [Fact]
    public void AUseFarBelowAMissingDeclarationIsKept()
    {
        SymbolMention use = new(new SourceLocation("src/Writer.cs", 90), "new Writer();");

        Assert.Equal([use], Unlinked(use));
    }

    [Fact]
    public void GlobsIgnoreLetterCaseAndRepeats()
    {
        Assert.Equal([":(icase)*.PY"], SymbolMentionScanner.Globs(["a/Foo.PY", "b/other.py"]));
        Assert.Empty(SymbolMentionScanner.Globs(["bin/tool", string.Empty]));
    }

    private static IReadOnlyList<SymbolMention> Unlinked(params SymbolMention[] mentions) =>
        SymbolMentionScanner.Unlinked(mentions, new HashSet<SourceLocation>(), [Definition]);
}
