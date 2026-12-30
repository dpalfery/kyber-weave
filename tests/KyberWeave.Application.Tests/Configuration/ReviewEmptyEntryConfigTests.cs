using KyberWeave.Core.Configuration;
using Xunit;

namespace KyberWeave.Tests.Configuration;

/// <summary>
/// An empty list item in a <c>review:</c> list is an invalid entry like any other: the load fails with the
/// reason and the file, on the project path and on the user path.
/// </summary>
public sealed class ReviewEmptyEntryConfigTests
{
    private const string EmptyGate = "review: { gates: [~] }\n";
    private const string EmptySuppression = "review: { policy: { suppressions: [~] } }\n";

    private readonly InMemoryConfigFiles _configs = new();

    [Theory]
    [InlineData(EmptyGate, "review.gates has an empty gate entry")]
    [InlineData(EmptySuppression, "review.policy.suppressions has an empty entry")]
    public void AnEmptyEntryInAProjectConfigIsReportedWithTheFile(string yaml, string expected)
    {
        string root = Path.Combine(_configs.Files.Root, "work");
        string path = _configs.WriteRepositoryConfig(root, yaml);

        KyberWeaveConfigLoadResult result = _configs.TryLoad(root);

        Assert.False(result.Success);
        Assert.Contains(expected, result.Error, StringComparison.Ordinal);
        Assert.Equal(path, result.ConfigPath);
    }

    [Theory]
    [InlineData(EmptyGate, "review.gates has an empty gate entry")]
    [InlineData(EmptySuppression, "review.policy.suppressions has an empty entry")]
    public void AnEmptyEntryInAUserConfigIsReportedWithTheFile(string yaml, string expected)
    {
        string home = Path.Combine(_configs.Files.Root, "home");
        string path = _configs.Write(UserHostConfigPath.Of(home), yaml);

        KyberWeaveConfigLoadResult result = _configs.Repository.TryLoadUserConfig(home);

        Assert.False(result.Success);
        Assert.Contains(expected, result.Error, StringComparison.Ordinal);
        Assert.Equal(path, result.ConfigPath);
    }
}
