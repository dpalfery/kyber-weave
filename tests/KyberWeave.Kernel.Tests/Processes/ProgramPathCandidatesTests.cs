using KyberWeave.Core.Processes;
using Xunit;

namespace KyberWeave.Kernel.Tests.Processes;

/// <summary>Which files a program written as a path can start, on each platform. The platform is passed in, so both run anywhere.</summary>
public sealed class ProgramPathCandidatesTests
{
    /// <summary>Windows also tries a path with <c>.exe</c> added, whether or not the name already holds a dot.</summary>
    [Theory]
    [InlineData("./tools/check")]
    [InlineData("./tools/check.v2")]
    [InlineData("./tools/check.exe")]
    public void OnWindowsAPathAlsoMeansItsExe(string program) =>
        Assert.Equal([program, program + ".exe"], ProcessRunner.PathCandidates(program, windows: true));

    [Fact]
    public void ElsewhereAPathMeansOnlyItself() =>
        Assert.Equal(["./tools/check"], ProcessRunner.PathCandidates("./tools/check", windows: false));
}
