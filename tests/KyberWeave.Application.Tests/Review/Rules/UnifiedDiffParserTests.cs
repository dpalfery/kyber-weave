using KyberWeave.Application.Review.Rules;
using KyberWeave.Domain.Review.Rules;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Rules;

/// <summary>The patch parser keeps files, moves and line numbers right, also when a changed line looks like a header.</summary>
public sealed class UnifiedDiffParserTests
{
    [Fact]
    public void EveryKindOfChangeIsReadWithItsLines()
    {
        IReadOnlyList<ReviewChangedFile> files = UnifiedDiffParser.Parse(
            """
            diff --git a/src/A.cs b/src/A.cs
            index 1..2 100644
            --- a/src/A.cs
            +++ b/src/A.cs
            @@ -3 +3,2 @@ class A
            -old
            +new
            +more
            @@ -10,2 +11,0 @@
            -gone
            -too
            diff --git a/src/Old.cs b/src/New.cs
            similarity index 90%
            rename from src/Old.cs
            rename to src/New.cs
            --- a/src/Old.cs
            +++ b/src/New.cs
            @@ -1 +1 @@
            -a
            +b
            diff --git a/src/Made.cs b/src/Made.cs
            new file mode 100644
            --- /dev/null
            +++ b/src/Made.cs
            @@ -0,0 +1,2 @@
            +one
            +two
            \ No newline at end of file
            diff --git a/src/Gone.cs b/src/Gone.cs
            deleted file mode 100644
            --- a/src/Gone.cs
            +++ /dev/null
            @@ -1 +0,0 @@
            -one
            """);

        Assert.Equal(
            ["src/A.cs Modified 3,4", "src/New.cs Moved 1", "src/Made.cs Added 1,2", "src/Gone.cs Deleted "],
            files.Select(file => $"{file.Path} {file.Kind} {string.Join(',', file.AddedLines)}"));
        Assert.Equal("src/Old.cs", files[1].OldPath);
        Assert.Equal(["gone", "too"], files[0].Hunks[1].Removed);
    }

    [Fact]
    public void ALineThatLooksLikeAHeaderStaysALine()
    {
        ReviewChangedFile file = Assert.Single(UnifiedDiffParser.Parse(
            """
            diff --git a/notes.md b/notes.md
            --- a/notes.md
            +++ b/notes.md
            @@ -1,2 +1,2 @@
            --- a/other.md
            -diff --git a/x b/x
            +++ b/other.md
            +@@ -1 +1 @@
            """));

        Assert.Equal("notes.md", file.Path);
        ReviewChangeHunk hunk = Assert.Single(file.Hunks);
        Assert.Equal(["-- a/other.md", "diff --git a/x b/x"], hunk.Removed);
        Assert.Equal(["++ b/other.md", "@@ -1 +1 @@"], hunk.Added);
    }

    [Theory]
    [InlineData("diff --git a/run me.sh b/run me.sh\nold mode 100644\nnew mode 100755\n", "run me.sh")]
    [InlineData("diff --git a/logo.png b/logo.png\nindex 1..2 100644\nBinary files a/logo.png and b/logo.png differ\n", "logo.png")]
    [InlineData("diff --git \"a/say \\\"hi\\\".md\" \"b/say \\\"hi\\\".md\"\n--- \"a/say \\\"hi\\\".md\"\n+++ \"b/say \\\"hi\\\".md\"\n@@ -1 +1 @@\n-a\n+b\n", "say \"hi\".md")]
    [InlineData("diff --git a/a b.md b/a b.md\n--- a/a b.md\t\n+++ b/a b.md\t\n@@ -1 +1 @@\n-a\n+b\n", "a b.md")]
    public void AFileWithAnUnusualHeaderKeepsItsName(string patch, string path) =>
        Assert.Equal(path, Assert.Single(UnifiedDiffParser.Parse(patch)).Path);
}
