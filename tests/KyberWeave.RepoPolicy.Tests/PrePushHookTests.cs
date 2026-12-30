using System.Diagnostics;
using System.Xml.Linq;
using KyberWeave.Core.Processes;
using KyberWeave.Tests.Corpus;
using Xunit;
using Xunit.Sdk;

namespace KyberWeave.Tests;

/// <summary>
///     Behaviour of <c>scripts/git-hooks/pre-push</c>, which stops a push of a badly named branch before CI
///     rejects the pull request it would head.
/// </summary>
/// <remarks>
///     The hook is run directly with the lines git would write to its stdin, so nothing is pushed and no
///     repository is created.
/// </remarks>
public sealed class PrePushHookTests
{
    private const string HookPath = "scripts/git-hooks/pre-push";

    private const string Sha = "1111111111111111111111111111111111111111";

    private const string NoSha = "0000000000000000000000000000000000000000";

    private const string DesktopWorktreeBranch = "claude/stoic-goodall-d8d33d";

    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    [Fact]
    public async Task RejectsADesktopWorktreeBranchAndSaysHowToRenameIt()
    {
        ProcessResult result = await Push(Line(DesktopWorktreeBranch));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(DesktopWorktreeBranch, result.StandardError, StringComparison.Ordinal);
        Assert.Contains("slash-separated segment", result.StandardError, StringComparison.Ordinal);
        Assert.Contains($"git branch -m {DesktopWorktreeBranch} ", result.StandardError, StringComparison.Ordinal);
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

        Assert.Contains(
            project.Root!.Elements("Import"),
            import => (string?)import.Attribute("Project") == @"..\..\scripts\git-hooks\Install.targets");
    }

    private static string Line(string branch, string remoteSha = NoSha)
    {
        return $"refs/heads/{branch} {Sha} refs/heads/{branch} {remoteSha}\n";
    }

    private static async Task<ProcessResult> Push(string refLines)
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/bin/bash"))
            throw SkipException.ForSkip("Shell script tests require /bin/bash on a POSIX environment.");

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

        return await ProcessRunner.RunAsync(startInfo, refLines, TimeSpan.FromSeconds(30));
    }
}
