using KyberWeave.Core.FileSystem;
using Xunit;

namespace KyberWeave.Tests;

public sealed class FullyQualifiedPathTests
{
    [Fact]
    public void AFullyQualifiedPathIsReturnedAsGiven()
    {
        string path = OperatingSystem.IsWindows() ? @"C:\home\..\user\" : "/home/../user/";

        Assert.Equal(path, FullyQualifiedPath.Require(path, "A root", "root"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative/root")]
    [InlineData("../up")]
    public void ARelativePathIsRefusedByNameAndSubject(string path)
    {
        ArgumentException refused = Assert.Throws<ArgumentException>(() => FullyQualifiedPath.Require(path, "A root", "home"));

        Assert.Equal("home", refused.ParamName);
        Assert.StartsWith("A root must be fully qualified", refused.Message, StringComparison.Ordinal);
    }
}
