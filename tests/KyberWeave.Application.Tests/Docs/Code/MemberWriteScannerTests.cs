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
    [InlineData("/* Value = 1; */")]
    [InlineData("<!-- Value = 1; -->")]
    public void ACommentLineIsSkipped(string source)
    {
        Assert.Empty(MemberWriteScanner.Scan("Value", source));
    }

    [Fact]
    public void AMultiLineBlockCommentIsSkipped()
    {
        const string text = "/*\nValue = 1;\n*/\nreturn 0;\n";

        Assert.Empty(MemberWriteScanner.Scan("Value", text));
    }

    [Fact]
    public void AWriteAfterABlockCommentOnTheSameLineIsStillAWrite()
    {
        MemberWrite write = Assert.Single(MemberWriteScanner.Scan("Value", "/* note */ Value = 1;"));

        Assert.Contains("Value = 1;", write.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void APointerDereferenceIsNotMistakenForAComment()
    {
        Assert.Single(MemberWriteScanner.Scan("p", "*p = 1;"));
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

    [Theory]
    [InlineData("job.Status = JobStatus.Pending;")]
    [InlineData("existingJob.Status = status;")]
    [InlineData("var created = new Job { Status = status };")]
    [InlineData("var copy = job with { Status = status };")]
    public void AWriteThroughAReceiverThatNamesTheTypeIsKeptWhenNarrowing(string source)
    {
        Assert.Single(MemberWriteScanner.Scan("Status", source, "Job"));
    }

    [Theory]
    [InlineData("job.Status = JobStatus.Pending;")]
    [InlineData("currentJob.Status = status;")]
    [InlineData("existingJob.Status = status;")]
    public void AReceiverEndingInTheTypeNameAtACamelCaseBoundaryNamesTheType(string source)
    {
        Assert.Single(MemberWriteScanner.Scan("Status", source, "Job"));
    }

    [Fact]
    public void AReceiverThatOnlyContainsTheTypeNameAsASubstringIsNotThatType()
    {
        Assert.Empty(MemberWriteScanner.Scan("Count", "superUserCache.Count = 1;", "User"));
    }

    [Theory]
    [InlineData("assignment.Status = status;")]
    [InlineData("var problem = new ProblemDetails { Status = StatusCodes.Status400BadRequest };")]
    [InlineData("var copy = other with { Status = status };")]
    [InlineData("Status = status;")]
    public void AWriteThroughAnotherReceiverIsDroppedWhenNarrowing(string source)
    {
        Assert.Empty(MemberWriteScanner.Scan("Status", source, "Job"));
    }

    [Fact]
    public void ThisIsKeptInsideTheFileThatDeclaresTheType()
    {
        const string text = "public class Job\n{\n    void Set()\n    {\n        this.Status = JobStatus.Pending;\n    }\n}\n";

        Assert.Single(MemberWriteScanner.Scan("Status", text, "Job"));
    }

    [Theory]
    [InlineData("public record Job")]
    [InlineData("public record struct Job")]
    [InlineData("public struct Job")]
    [InlineData("public interface Job")]
    public void ThisIsKeptInsideAFileThatDeclaresTheTypeInAnyDeclarationForm(string declaration)
    {
        string text = declaration + "\n{\n    void Set()\n    {\n        this.Status = status;\n    }\n}\n";

        Assert.Single(MemberWriteScanner.Scan("Status", text, "Job"));
    }

    [Fact]
    public void AnotherTypesThisIsDroppedWhenNarrowing()
    {
        const string text = "public class JobAssignment\n{\n    void Set()\n    {\n        this.Status = status;\n    }\n}\n";

        Assert.Empty(MemberWriteScanner.Scan("Status", text, "Job"));
    }

    [Fact]
    public void AMultiLineProblemDetailsInitialiserIsDroppedWhenNarrowing()
    {
        const string text = "return new ProblemDetails\n{\n    Status = StatusCodes.Status400BadRequest,\n};\n";

        Assert.Empty(MemberWriteScanner.Scan("Status", text, "Job"));
    }

    [Fact]
    public void AMultiLineJobInitialiserIsKeptWhenNarrowing()
    {
        const string text = "return new Job\n{\n    Status = JobStatus.Pending,\n};\n";

        Assert.Single(MemberWriteScanner.Scan("Status", text, "Job"));
    }

    [Fact]
    public void WithoutATypeEveryWriteIsKeptEvenThroughAnotherReceiver()
    {
        Assert.Single(MemberWriteScanner.Scan("Status", "assignment.Status = status;"));
    }
}
