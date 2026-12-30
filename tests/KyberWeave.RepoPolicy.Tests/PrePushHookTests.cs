using System.Diagnostics;
using System.Xml.Linq;
using KyberWeave.Core.Processes;
using KyberWeave.Tests.Corpus;
using KyberWeave.Tests.FileSystem;
using Xunit;
using Xunit.Sdk;

namespace KyberWeave.Tests;

/// <summary>
///     Behaviour of <c>scripts/git-hooks/pre-push</c>, which stops a push of a badly named branch before CI
///     rejects the pull request it would head.
/// </summary>
/// <remarks>
///     The hook is run directly with the lines git would write to its stdin, and a stub <c>git</c> answers
///     its questions, so nothing is pushed and no row depends on this checkout's remote.
/// </remarks>
public sealed class PrePushHookTests
{
    private const string HookPath = "scripts/git-hooks/pre-push";

    private const string Sha = "1111111111111111111111111111111111111111";

    private const string NoSha = "0000000000000000000000000000000000000000";

    private const string DesktopWorktreeBranch = "claude/stoic-goodall-d8d33d";

    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    private const string Suggestion = "claude/fix/short-description";

    /// <summary><c>git push origin HEAD</c> names its source <c>HEAD</c>, so both spellings need the rename.</summary>
    [Theory]
    [InlineData($"refs/heads/{DesktopWorktreeBranch}")]
    [InlineData("HEAD")]
    public async Task RejectsADesktopWorktreeBranchAndSaysHowToRenameIt(string localRef)
    {
        ProcessResult result = await Push(
            $"{localRef} {Sha} refs/heads/{DesktopWorktreeBranch} {NoSha}\n", currentBranch: DesktopWorktreeBranch);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("slash-separated segment", result.StandardError, StringComparison.Ordinal);
        Assert.Contains($"git branch -m {DesktopWorktreeBranch} {Suggestion}\n", result.StandardError, StringComparison.Ordinal);
    }

    /// <summary>Renaming the local branch would not help when only the destination is badly named.</summary>
    [Fact]
    public async Task SuggestsAnotherDestinationWhenOnlyTheRemoteNameIsBad()
    {
        ProcessResult result = await Push(
            $"HEAD {Sha} refs/heads/badname {NoSha}\n", currentBranch: "claude/fix/good-name");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains($"git push -u origin HEAD:refs/heads/{Suggestion}\n", result.StandardError, StringComparison.Ordinal);
        Assert.DoesNotContain("git branch -m", result.StandardError, StringComparison.Ordinal);
    }

    /// <summary>A default branch other than <c>main</c>, known to the clone or only to the remote.</summary>
    [Theory]
    [InlineData("origin/develop", "")]
    [InlineData("", "develop")]
    public async Task AllowsAPushToTheRemotesDefaultBranch(string knownLocally, string remoteAnswer)
    {
        ProcessResult result = await Push(Line("develop"), localHead: knownLocally, remoteHead: remoteAnswer);

        Assert.True(result.ExitCode == 0, result.StandardError);
    }

    [Fact]
    public async Task RejectsAPushWhenAnyOfItsBranchesIsBadlyNamed()
    {
        ProcessResult result = await Push(Line("claude/fix/good-name") + Line(DesktopWorktreeBranch));

        Assert.Equal(1, result.ExitCode);
    }

    /// <summary>An existing <c>dependabot/</c> branch is one GitHub made, and adding a commit to it is allowed.</summary>
    [Theory]
    [InlineData("claude/fix/arbiter-global-block-identity", NoSha)]
    [InlineData("main", Sha)]
    [InlineData("dependabot/nuget/src/KyberWeave.Data/nuget-f482a9734d", Sha)]
    public async Task AllowsAPush(string branch, string remoteSha)
    {
        ProcessResult result = await Push(Line(branch, remoteSha: remoteSha));

        Assert.True(result.ExitCode == 0, result.StandardError);
    }

    [Fact]
    public async Task RejectsANewDependabotBranchPushedFromAClone()
    {
        ProcessResult result = await Push(Line("dependabot/nuget/something", remoteSha: NoSha));

        Assert.Equal(1, result.ExitCode);
    }

    /// <summary>Deleting a badly named branch is how one gets cleaned up, and a tag heads no pull request.</summary>
    [Theory]
    [InlineData($"(delete) {NoSha} refs/heads/{DesktopWorktreeBranch} {Sha}\n")]
    [InlineData($"refs/tags/v1 {Sha} refs/tags/v1 {NoSha}\n")]
    public async Task IgnoresDeletionsAndTags(string line)
    {
        ProcessResult result = await Push(line);

        Assert.True(result.ExitCode == 0, result.StandardError);
    }

    /// <summary>
    ///     The build installs the hook, so dropping the import would leave every new clone unchecked. What the
    ///     imported target does is covered by <c>PrePushHookInstallTests</c> in the integration project.
    /// </summary>
    [Fact]
    public void TheBuildImportsTheInstaller()
    {
        XDocument project = XDocument.Parse(Corpus.ReadText("src/KyberWeave.Contracts/KyberWeave.Contracts.csproj"));

        const string targets = @"..\..\scripts\git-hooks\Install.targets";
        XElement import = Assert.Single(
            project.Root!.Elements("Import"),
            element => (string?)element.Attribute("Project") == targets);
        Assert.Equal($"Exists('{targets}')", (string?)import.Attribute("Condition"));
    }

    private static string Line(string branch, string remoteSha = NoSha)
    {
        return $"refs/heads/{branch} {Sha} refs/heads/{branch} {remoteSha}\n";
    }

    private static async Task<ProcessResult> Push(
        string refLines,
        string currentBranch = "",
        string localHead = "",
        string remoteHead = "")
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/bin/bash"))
            throw SkipException.ForSkip("Shell script tests require /bin/bash on a POSIX environment.");

        using TempDirectory temp = new();
        // This stands in for git, so $1 is the subcommand; the flags the hook passes follow it.
        string git = Path.Combine(temp.Path, "git");
        await File.WriteAllTextAsync(
            git,
            """
            #!/bin/sh
            case "$1" in
              symbolic-ref) [ -n "$STUB_LOCAL_HEAD" ] && echo "$STUB_LOCAL_HEAD" ;;
              ls-remote) [ -n "$STUB_REMOTE_HEAD" ] && printf 'ref: refs/heads/%s\tHEAD\n' "$STUB_REMOTE_HEAD" ;;
              branch) echo "$STUB_CURRENT_BRANCH" ;;
            esac
            """.ReplaceLineEndings("\n"));
        ExecutableFile.Mark(git);

        ProcessStartInfo startInfo = new("/bin/bash")
        {
            WorkingDirectory = Corpus.Root,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(HookPath);
        startInfo.ArgumentList.Add("origin");
        startInfo.Environment["PATH"] = $"{temp.Path}:{Environment.GetEnvironmentVariable("PATH")}";
        startInfo.Environment["STUB_CURRENT_BRANCH"] = currentBranch;
        startInfo.Environment["STUB_LOCAL_HEAD"] = localHead;
        startInfo.Environment["STUB_REMOTE_HEAD"] = remoteHead;

        return await ProcessRunner.RunAsync(startInfo, refLines, TimeSpan.FromSeconds(30));
    }
}
