using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>What a review makes of free text: an intent, review guidance, a changed file and a worker's answer.</summary>
public sealed class SkepticTextTests
{
    private const string Guidance =
        """
        # Code review
        - The skeptic takes sections 1 for every change.
        ## Ground rules
        Be right.
        ### 1. Zero
        Absent is not zero.
        ### 2. Numbers
        Check them.
        ### 3. Failures
        Show them.
        ## Lens map
        ### By lens
        | Lens | Take these sections |
        |---|---|
        | security | 2 |
        ### By technology
        | Technology | Files | Take these sections |
        |---|---|---|
        | csharp | `*.cs`, `*.csproj` | 3 (not section 2) |
        | sql | `db/**` | 2 |
        ## Questions by technology
        #### csharp
        Is it disposed?
        #### sql
        Is it indexed?
        """;

    [Fact]
    public void AnIntentIsCutIntoPromisesAndTemplateTextPromisesNothing()
    {
        const string text =
            """
            ---
            id: 12
            ---
            ## Summary

            **What changes.**

            **Known limit.** The upload is retried. A failure is never hidden, e.g. Retry says so.
            These things change:

            - Retry three
              times.
            1. Stop on cancel

            | Case | Result |
            |---|---|
            | no network | wait |

            <!-- hidden -->
            ## Test plan

            - [x] all tests
            Every test passes.

            ## Checklist
            - docs updated
            """;

        Assert.Equal(
            [
                "P1: The upload is retried.",
                "P2: A failure is never hidden, e.g. Retry says so.",
                "P3: Retry three times.",
                "P4: Stop on cancel",
                "P5: | no network | wait |"
            ],
            Intent.Promises(text).Select(one => $"{one.Id}: {one.Text}"));
    }

    [Theory]
    [InlineData("# Fix the upload", "# Fix the upload")]
    [InlineData("fix it", "fix it")]
    public void AnIntentWithoutASentenceIsStillOnePromise(string text, string expected) =>
        Assert.Equal(expected, Assert.Single(Intent.Promises(text)).Text);

    [Fact]
    public void ThePlansAreTheOnesTheIntentNamesOrTheChangeEdits()
    {
        string[] files = ["docs/plans/a.md", "docs/plans/b.md", "docs/plans/README.md", "docs/adr/0062-refresh.md", "docs/adr/0063-other.md", "docs/guide.md"];

        Assert.Equal(["docs/plans/a.md", "docs/plans/b.md", "docs/adr/0062-refresh.md"], Intent.Plans("See docs/plans/a.md and ADR 62.", ["docs/plans/b.md", "docs/guide.md"], files));
    }

    [Theory]
    [InlineData("src/A.cs", "Be right.,Absent is not zero.,Show them.,Is it disposed?", "Check them.,Is it indexed?")]
    [InlineData("db/a.sql", "Be right.,Absent is not zero.,Check them.,Is it indexed?", "Show them.,Is it disposed?")]
    [InlineData("README.md", "Be right.,Absent is not zero.", "Check them.,Show them.")]
    public void GuidanceIsCutToTheTechnologiesThatChanged(string changed, string kept, string left)
    {
        string selected = ReviewGuidance.Select(Guidance, [changed]);

        Assert.All(kept.Split(','), part => Assert.Contains(part, selected, StringComparison.Ordinal));
        Assert.All(left.Split(','), part => Assert.DoesNotContain(part, selected, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, "None were found.")]
    [InlineData("# Ours\n\n## Style\nShort.\n", "# Ours\n\n## Style\nShort.")]
    public void GuidanceWithoutATableIsUsedWhole(string? text, string expected) => Assert.Equal(expected, ReviewGuidance.Select(text, ["a.cs"]));

    [Fact]
    public void ALongFileShowsTheLinesAroundTheChangeAndWhatWasRemoved()
    {
        InMemoryFileSystem files = new();
        string root = files.Root;
        files.WriteAllText(Path.Combine(root, "a.cs"), string.Join('\n', Enumerable.Range(1, 1_000).Select(line => $"line {line}")));
        ReviewedChange change = new("base123", [new ReviewChangedFile("a.cs", "old.cs", ReviewChangeKind.Moved, [new ReviewChangeHunk(500, 500, ["was"], ["line 500"])])]);

        (string title, _, string text) = Assert.Single(new ChangeExcerpts(files).Of(root, change, 1_000));

        Assert.Equal("a.cs (was old.cs)", title);
        Assert.StartsWith("...\n   440 line 440", text, StringComparison.Ordinal);
        Assert.Contains("   499 line 499\n-      was\n+  500 line 500\n   501 line 501", text, StringComparison.Ordinal);
        Assert.EndsWith("   560 line 560", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileWithManyChangesComesInPartsAndAGeneratedOneNotAtAll()
    {
        InMemoryFileSystem files = new();
        files.WriteAllText(Path.Combine(files.Root, "a.cs"), string.Join('\n', Enumerable.Range(1, 1_000).Select(line => $"line {line}")));
        ReviewChangeHunk[] hunks = [new(100, 100, [], ["line 100"]), new(120, 120, [], ["line 120"]), new(600, 600, [], ["line 600"])];
        ReviewedChange change = new(
            "base123",
            [
                new ReviewChangedFile("a.cs", null, ReviewChangeKind.Modified, hunks),
                new ReviewChangedFile("packages.lock.json", null, ReviewChangeKind.Modified, hunks),
                new ReviewChangedFile("logo.png", null, ReviewChangeKind.Added, [])
            ]);

        (string Title, ReviewChangedFile File, string Text)[] parts = [.. new ChangeExcerpts(files).Of(files.Root, change, 3_000)];
        Assert.Equal(["a.cs, part 1 of 2", "a.cs, part 2 of 2"], parts.Select(one => one.Title));
        Assert.All(parts, part => Assert.InRange(part.Text.Length, 1, 3_000));
        Assert.Contains("+  120 line 120", parts[0].Text, StringComparison.Ordinal);
        Assert.Single(new ChangeExcerpts(files).Of(files.Root, change, 5_000));
        Assert.Equal(["packages.lock.json", "logo.png"], ChangeExcerpts.Unreadable(change));
    }

    /// <summary>A new file is one hunk. Nothing of it may get lost, or stand in two parts as new, when it is cut.</summary>
    [Theory]
    [InlineData(0, 1_000)]
    [InlineData(700, 1_000)]
    [InlineData(1_000, 0)]
    public void ALongHunkIsCutWhenItsFileIsDivided(int removed, int added)
    {
        InMemoryFileSystem files = new();
        string[] now = [.. Enumerable.Range(1, added).Select(line => $"new {line}"), .. Enumerable.Range(1, 500).Select(line => $"old {line}")];
        files.WriteAllText(Path.Combine(files.Root, "a.cs"), string.Join('\n', now));
        ReviewChangeHunk hunk = new(1, added > 0 ? 1 : 0, [.. Enumerable.Range(1, removed).Select(line => $"gone {line}")], now[..added]);
        ReviewedChange change = new("base123", [new ReviewChangedFile("a.cs", null, ReviewChangeKind.Modified, [hunk])]);
        ChangeExcerpts excerpts = new(files);

        (string Title, ReviewChangedFile File, string Text)[] parts = [.. excerpts.Of(files.Root, change, 6_000, _ => true)];

        Assert.True(parts.Length > 1);
        Assert.All(parts, part => Assert.InRange(part.Text.Length, 1, 6_000));
        string[] shown = [.. parts.SelectMany(part => part.Text.Split('\n'))];
        Assert.Equal(hunk.Removed, shown.Where(line => line.StartsWith('-')).Select(line => line[7..]));
        Assert.Equal(hunk.Added, shown.Where(line => line.StartsWith('+')).Select(line => line[7..]));
        Assert.Single(excerpts.Of(files.Root, change, 6_000));
    }

    [Fact]
    public void AnAnswerIsReadWithItsMarksAndABarInsideCodeSplitsNothing()
    {
        WorkerAnswer answer = WorkerAnswer.Read(
            """
            ## src/A.cs
            - **Major** | `security` | `src/A.cs:3` | anyone can read `a || b`. | a guest | a token
            * minor | repeated code | src/A.cs:4 | same job | src/B.cs:1 does it
            - Major: src/A.cs:5 is wrong
            **P1** | kept | `src/A.cs:3` | `Test`
            P2 see P1.
            F001, F002 | Minor | src/A.cs:1 | both | one
            Wish: none.
            """);

        Assert.Equal(
            [
                new SkepticFinding(ReviewFixLevel.Major, SkepticKind.Security, "src/A.cs:3", "anyone can read `a || b`") { Proof = "a guest | a token" },
                new SkepticFinding(ReviewFixLevel.Minor, SkepticKind.Repeated, "src/A.cs:4", "same job") { Proof = "src/B.cs:1 does it" }
            ],
            answer.Findings);
        Assert.Equal(["- Major: src/A.cs:5 is wrong"], answer.Unread);
        Assert.Equal(["P1", "P2", "F001,F002"], answer.Numbered.Select(line => string.Join(',', line.Numbers)));
        Assert.Equal("P1", answer.Numbered[1].SeeAlso);
        Assert.Equal("src/A.cs:3", answer.Numbered[0].Part(1));
        Assert.Null(answer.Wish);
        Assert.True(answer.IsUsable);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("I could not open the file.", false)]
    [InlineData("**No findings.**", true)]
    public void AnAnswerThatNamesNothingIsNotUsable(string text, bool isUsable) => Assert.Equal(isUsable, WorkerAnswer.Read(text).IsUsable);
}
