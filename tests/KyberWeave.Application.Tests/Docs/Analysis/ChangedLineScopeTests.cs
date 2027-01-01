using System.ComponentModel;
using KyberWeave.Core.Docs.Analysis;
using KyberWeave.Core.Docs.Analysis.Claims;
using KyberWeave.Data.Review;
using KyberWeave.Domain.Processes;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Application.Tests.Docs.Analysis;

/// <summary>Which documentation lines count as changed, read from scripted git output.</summary>
public sealed class ChangedLineScopeTests
{
    private const string Root = "/repo";

    private const string Patch = """
        diff --git a/docs/guide.md b/docs/guide.md
        index 1111111..2222222 100644
        --- a/docs/guide.md
        +++ b/docs/guide.md
        @@ -3 +3,2 @@ ## Use
        -- old
        +- new
        +- newer
        @@ -20,2 +20,0 @@ ## Gone
        -- removed
        -
        """;

    [Theory]
    [InlineData(1, 2, false)]
    [InlineData(1, 3, true)]
    [InlineData(4, 9, true)]
    [InlineData(5, 19, false)]
    [InlineData(5, 30, true)]
    [InlineData(21, 30, false)]
    public async Task AClaimIsTouchedWhenItCoversAnAddedLineOrARemovedOne(int start, int end, bool expected)
    {
        ChangedLineScope scope = await ReadAsync(Patch, "M\0docs/guide.md\0");

        Assert.Equal(expected, scope.Touches(Claim("docs/guide.md", start, end)));
    }

    /// <summary>The claim is on line 5 in each case, and the text beside it is what the change removed.</summary>
    [Theory]
    [InlineData(ClaimKind.Paragraph, "@@ -6 +5,0 @@\n-its last words.", true)]
    [InlineData(ClaimKind.ListItem, "@@ -6 +5,0 @@\n-  its last words.", true)]
    [InlineData(ClaimKind.Paragraph, "@@ -5 +4,0 @@\n-Its first words", true)]
    [InlineData(ClaimKind.Paragraph, "@@ -6,2 +5,0 @@\n-\n-Another paragraph.", false)]
    [InlineData(ClaimKind.Paragraph, "@@ -5 +4,0 @@\n-## Heading", false)]
    [InlineData(ClaimKind.ListItem, "@@ -6 +5,0 @@\n-- the next item", false)]
    [InlineData(ClaimKind.ListItem, "@@ -5 +4,0 @@\n-the line above the list", false)]
    [InlineData(ClaimKind.TableRow, "@@ -6 +5,0 @@\n-| the | next row |", false)]
    [InlineData(ClaimKind.Paragraph, "@@ -6,2 +6 @@\n-its last words.\n-Next.\n+- a list instead", true)]
    public async Task ARemovedLineTouchesTheClaimItWasPartOfAndNotItsNeighbour(ClaimKind kind, string hunk, bool expected)
    {
        ChangedLineScope scope = await ReadAsync($"--- a/docs/guide.md\n+++ b/docs/guide.md\n{hunk}\n", "M\0docs/guide.md\0");

        Assert.Equal(expected, scope.Touches(Claim("docs/guide.md", 5, 5) with { Kind = kind }));
    }

    [Fact]
    public async Task RemovedTextThatLooksLikeAFileHeaderIsText()
    {
        ChangedLineScope scope = await ReadAsync(
            "--- a/docs/guide.md\n+++ b/docs/guide.md\n@@ -3 +3 @@\n--- b\n+++ b/docs/other.md\n@@ -9,0 +10 @@\n+new\n",
            "M\0docs/guide.md\0");

        Assert.True(scope.Touches(Claim("docs/guide.md", 10, 10)));
    }

    /// <summary>git quotes these names in a diff and not in its list of changed files.</summary>
    [Theory]
    [InlineData("\"b/docs/say \\\"hi\\\".md\"", "docs/say \"hi\".md")]
    [InlineData("\"b/docs/a\\tb.md\"", "docs/a\tb.md")]
    [InlineData("\"b/docs/caf\\303\\251 \u00e9.md\"", "docs/caf\u00e9 \u00e9.md")]
    [InlineData("b/docs/two words.md\t", "docs/two words.md")]
    public async Task AQuotedPathIsReadAsTheNameGitLists(string header, string path)
    {
        ChangedLineScope scope = await ReadAsync($"--- /dev/null\n+++ {header}\n@@ -0,0 +1 @@\n+new\n", $"A\0{path}\0");

        Assert.True(scope.Touches(Claim(path, 1, 1)));
    }

    [Fact]
    public async Task AnUnknownEscapeIsRefusedWithThePathGitWrote()
    {
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ReadAsync("+++ \"b/docs/a\\qb.md\"\n", string.Empty));

        Assert.StartsWith(DocumentationAnalysisRuleIds.ChangeScopeRuleCode, error.Message, StringComparison.Ordinal);
        Assert.Contains("docs/a\\qb.md", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryLineOfAnUntrackedFileIsChanged()
    {
        ChangedLineScope scope = await ReadAsync(string.Empty, string.Empty, "docs/new.md\0");

        Assert.True(scope.Touches(Claim("docs/new.md", 40, 41)));
        Assert.False(scope.Touches(Claim("docs/other.md", 40, 41)));
    }

    [Fact]
    public async Task ADiffPathGitDoesNotListIsRefusedRatherThanReadAsNoChange()
    {
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ReadAsync(Patch, "M\0docs/other.md\0"));

        Assert.StartsWith(DocumentationAnalysisRuleIds.ChangeScopeRuleCode, error.Message, StringComparison.Ordinal);
        Assert.Contains("docs/guide.md", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnknownBaseIsRefusedRatherThanReadAsNoChange()
    {
        ScriptedProcessRunner git = new();
        _ = git.Script("git", new ProcessRunResult(128, string.Empty, TimedOut: false) { StandardError = "fatal: Not a valid object name" });

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ChangedLineScope.ReadAsync(new GitChangeReader(git), Root, "origin/gone", TestContext.Current.CancellationToken));

        Assert.StartsWith(DocumentationAnalysisRuleIds.ChangeScopeRuleCode, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingGitIsRefusedRatherThanReadAsNoChange()
    {
        ScriptedProcessRunner git = new();
        _ = git.Script("git", (ProcessRunRequest _) => throw new Win32Exception(2));

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ChangedLineScope.ReadAsync(new GitChangeReader(git), Root, "HEAD", TestContext.Current.CancellationToken));

        Assert.StartsWith(DocumentationAnalysisRuleIds.ChangeScopeRuleCode, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("--output=x")]
    public async Task ABaseGitWouldReadAsAnOptionNeverReachesGit(string baseRef)
    {
        ScriptedProcessRunner git = new();

        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ChangedLineScope.ReadAsync(new GitChangeReader(git), Root, baseRef, TestContext.Current.CancellationToken));

        Assert.Empty(git.Calls);
    }

    private static Task<ChangedLineScope> ReadAsync(string patch, string nameStatus, string untracked = "")
    {
        ScriptedProcessRunner git = new();
        _ = git.Script("git", (ProcessRunRequest request) => new ProcessRunResult(
            0,
            request.Arguments switch
            {
                ["merge-base", ..] => "abc123\n",
                ["ls-files", ..] => untracked,
                ["diff", "-z", ..] => nameStatus,
                _ => patch
            },
            TimedOut: false));
        return ChangedLineScope.ReadAsync(new GitChangeReader(git), Root, "origin/main", TestContext.Current.CancellationToken);
    }

    private static Claim Claim(string path, int start, int end) => new(
        ClaimKind.Paragraph, "text", "text", "hash", "context", path, "component", "section", $"{Root}/{path}", start, end, IgnoreRule.None);
}
