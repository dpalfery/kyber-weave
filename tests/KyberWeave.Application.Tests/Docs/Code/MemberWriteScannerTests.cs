using KyberWeave.Core.Docs.Code;
using Xunit;

namespace KyberWeave.Application.Tests.Docs.Code;

/// <summary>
/// Pins the text rules behind <c>docs_find_writes_to_code_member</c>: the forms that are a write, the
/// forms that only look like one, and the comment lines that are skipped.
/// </summary>
public sealed class MemberWriteScannerTests
{
    [Theory]
    [InlineData("Value = 1;")]
    [InlineData("Value += 1;")]
    [InlineData("Value -= 1;")]
    [InlineData("Value *= 2;")]
    [InlineData("Value /= 2;")]
    [InlineData("Value ??= 5;")]
    [InlineData("Value++;")]
    [InlineData("++Value;")]
    [InlineData("Value--;")]
    [InlineData("--Value;")]
    [InlineData("this.Value = 3;")]
    [InlineData("var thing = new Thing { Value = 1 };")]
    [InlineData("var other = thing with { Value = 2 };")]
    public void AWriteFormIsFound(string source)
    {
        IReadOnlyList<MemberWrite> writes = MemberWriteScanner.Scan("Value", source);

        MemberWrite write = Assert.Single(writes);
        Assert.Equal(source, write.Source);
    }

    [Theory]
    [InlineData("if (Value == 1) { }")]
    [InlineData("Value => 1;")]
    [InlineData("return Something(Value);")]
    [InlineData("string label = \"Value\";")]
    public void AReadFormIsNotAWrite(string source)
    {
        Assert.Empty(MemberWriteScanner.Scan("Value", source));
    }

    [Theory]
    [InlineData("// Value = 1;")]
    [InlineData("    // Value = 1;")]
    [InlineData(" * Value = 1;")]
    [InlineData("# Value = 1")]
    public void ACommentLineIsSkipped(string source)
    {
        Assert.Empty(MemberWriteScanner.Scan("Value", source));
    }

    [Fact]
    public void TheLineNumberIsOneBasedAndTheSourceLineIsTrimmed()
    {
        string text = "line one\n        Value = 1;\nline three\n";

        MemberWrite write = Assert.Single(MemberWriteScanner.Scan("Value", text));

        Assert.Equal(2, write.Line);
        Assert.Equal("Value = 1;", write.Source);
    }

    [Fact]
    public void AWriteBesideATrailingCommentIsStillAWrite()
    {
        MemberWrite write = Assert.Single(MemberWriteScanner.Scan("Value", "Value = 1; // set once"));

        Assert.Equal("Value = 1; // set once", write.Source);
    }
}
