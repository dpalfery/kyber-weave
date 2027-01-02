using System.Diagnostics;
using KyberWeave.Core.Processes;
using Xunit;

namespace KyberWeave.Kernel.Tests.Processes;

/// <summary>A repository can name a program in <c>core.fsmonitor</c> that git then starts, so every git command turns it off.</summary>
public sealed class GitStartInfoTests
{
    [Theory]
    [InlineData("git")]
    [InlineData("git.exe")]
    [InlineData("/usr/bin/git")]
    public void GitIgnoresTheMonitorThatTheRepositoryNames(string program)
    {
        ProcessStartInfo safe = ProcessRunner.CreateSafeStartInfo(new ProcessStartInfo(program, ["status", "--porcelain"]));

        Assert.Equal(["-c", "core.fsmonitor=false", "status", "--porcelain"], safe.ArgumentList);
    }

    [Theory]
    [InlineData("gh")]
    [InlineData("git-lfs")]
    [InlineData("/opt/git/bin/node")]
    public void AnotherProgramGetsOnlyItsOwnArguments(string program)
    {
        ProcessStartInfo safe = ProcessRunner.CreateSafeStartInfo(new ProcessStartInfo(program, ["status"]));

        Assert.Equal(["status"], safe.ArgumentList);
    }
}
