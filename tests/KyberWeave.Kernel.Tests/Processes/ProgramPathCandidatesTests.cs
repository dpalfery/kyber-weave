using KyberWeave.Core.Processes;
using Xunit;

namespace KyberWeave.Kernel.Tests.Processes;

/// <summary>Which files a program written as a path can start, on each platform. The platform is passed in, so both run anywhere.</summary>
public sealed class ProgramPathCandidatesTests
{
    /// <summary>Windows appends <c>.exe</c> to a name without an extension when it starts it, so the lookup must too.</summary>
    [Fact]
    public void OnWindowsAPathWithoutAnExtensionAlsoMeansItsExe() =>
        Assert.Equal(["./tools/check", "./tools/check.exe"], ProcessRunner.PathCandidates("./tools/check", windows: true));

    [Theory]
    [InlineData("./tools/check.exe", true)]
    [InlineData("./tools/check.cmd", true)]
    [InlineData("./tools/check", false)]
    public void OtherwiseAPathMeansOnlyItself(string program, bool windows) =>
        Assert.Equal([program], ProcessRunner.PathCandidates(program, windows));
}
