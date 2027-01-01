using KyberWeave.Cli;
using Xunit;

namespace KyberWeave.Integration.Tests;

/// <summary>
/// <c>docs integrity-check --base</c> over a real git repository: an old repeated claim is left out, a new one is
/// reported, and a change git cannot describe fails instead of passing as no change.
/// </summary>
public sealed class DocsIntegrityChangedLinesTests
{
    private const string RepeatRule = "KW-DOC-ANALYSIS-001";

    private const string OldClaim = "The collector stores every received record in the local database before it answers.";

    private const string NewClaim = "The scheduler retries a failed import three times and then reports the error to the operator.";

    [Fact]
    public async Task OnlyARepeatTheChangeWroteIsReported()
    {
        using CloseoutGitRepo repo = await RepositoryWithAnOldRepeatAsync();

        CapturedConsoleExecution<int> before = Check(repo, "--base", "main");
        Assert.Equal(0, before.Result);
        Assert.DoesNotContain(RepeatRule, before.Output, StringComparison.Ordinal);

        // A name git would escape, and a prefix setting that changes what a default diff prints.
        await repo.GitAsync("config", "diff.mnemonicPrefix", "true");
        repo.Write("docs/caf\u00e9.md", Document("caf", NewClaim));
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-m", "one new claim");
        repo.Write("docs/extra.md", Document("extra", NewClaim));

        CapturedConsoleExecution<int> after = Check(repo, "--base", "main");

        Assert.Contains(RepeatRule, after.Output, StringComparison.Ordinal);
        Assert.Contains("caf\u00e9.md", after.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("first.md", after.Output, StringComparison.Ordinal);
    }

    /// <summary>The untracked file is the only change, so nothing else can bring the repeat into scope.</summary>
    [Fact]
    public async Task ARepeatInAnUntrackedFileIsReported()
    {
        using CloseoutGitRepo repo = await RepositoryWithAnOldRepeatAsync();
        repo.Write("docs/extra.md", Document("extra", OldClaim));

        CapturedConsoleExecution<int> result = Check(repo, "--base", "main");

        Assert.Contains(RepeatRule, result.Output, StringComparison.Ordinal);
        Assert.Contains("extra.md", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARepeatThatRemovingALineCreatedIsReportedAndARemovedNeighbourIsNot()
    {
        using CloseoutGitRepo repo = await RepositoryWithAnOldRepeatAsync();
        repo.Write("docs/trimmed.md", Document("trimmed", $"{NewClaim}\nIt then stops."));
        repo.Write("docs/whole.md", Document("whole", NewClaim));
        repo.Write("docs/second.md", Document("second", $"{OldClaim}\n\nAnother paragraph."));
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-m", "claims that do not repeat yet");
        await repo.GitAsync("branch", "-f", "main", "HEAD");

        repo.Write("docs/trimmed.md", Document("trimmed", NewClaim));
        repo.Write("docs/second.md", Document("second", OldClaim));

        CapturedConsoleExecution<int> result = Check(repo, "--base", "main");

        Assert.Contains("trimmed.md", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("second.md", result.Output, StringComparison.Ordinal);
    }

    /// <summary>A rename writes nothing, whatever the user's git settings say about renames.</summary>
    [Fact]
    public async Task ARenamedFileBringsNoOldRepeatIntoScope()
    {
        using CloseoutGitRepo repo = await RepositoryWithAnOldRepeatAsync();
        await repo.GitAsync("config", "diff.renames", "false");
        await repo.GitAsync("mv", "docs/second.md", "docs/moved.md");

        CapturedConsoleExecution<int> result = Check(repo, "--base", "main");

        Assert.Equal(0, result.Result);
        Assert.DoesNotContain(RepeatRule, result.Output, StringComparison.Ordinal);

        // The same staged rename with a line added, so the result above cannot come from staged changes being missed.
        repo.Write("docs/moved.md", Document("second", $"{OldClaim}\n\n{OldClaim}"));
        await repo.GitAsync("add", "-A");

        CapturedConsoleExecution<int> edited = Check(repo, "--base", "main");

        Assert.Contains(RepeatRule, edited.Output, StringComparison.Ordinal);
        Assert.Contains("moved.md", edited.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSameOldRepeatIsReportedWithoutABase()
    {
        using CloseoutGitRepo repo = await RepositoryWithAnOldRepeatAsync();

        CapturedConsoleExecution<int> result = Check(repo);

        Assert.Contains(RepeatRule, result.Output, StringComparison.Ordinal);
        Assert.Contains("first.md", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnknownBaseFailsEvenWhenNoFindingWould()
    {
        using CloseoutGitRepo repo = await RepositoryWithAnOldRepeatAsync();

        CapturedConsoleExecution<int> result = Check(repo, "--base", "origin/gone");

        Assert.Equal(1, result.Result);
        Assert.Contains("KW-DOC-ANALYSIS-007", result.Output, StringComparison.Ordinal);
    }

    private static async Task<CloseoutGitRepo> RepositoryWithAnOldRepeatAsync()
    {
        CloseoutGitRepo repo = await CloseoutGitRepo.CreateAsync();
        repo.Write(
            ".kyber-weave/kyber-weave.yml",
            "ontology:\n  docs-root: docs\n  excluded-files: []\ndocs-analysis:\n  embeddings:\n    mode: off\n");
        repo.Write("docs/first.md", Document("first", OldClaim));
        repo.Write("docs/second.md", Document("second", OldClaim));
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-m", "two documents with one claim");
        await repo.GitAsync("switch", "-c", "change");
        return repo;
    }

    private static CapturedConsoleExecution<int> Check(CloseoutGitRepo repo, params string[] extra) =>
        ProcessConsoleCapture.Run(
            () => CliApplication.Create().Run(["docs", "integrity-check", repo.Root, "--format", "lines", .. extra]),
            width: 4_000);

    private static string Document(string id, string claim) =>
        $"""
        ---
        id: reference/{id}
        title: {id}
        doc-type: reference
        status: current
        owner: Maintainers
        last-reviewed: 2026-08-12
        component: Collector
        ---

        # {id}

        ## Behavior

        {claim}
        """;
}
