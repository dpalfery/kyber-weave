using KyberWeave.Core.Configuration;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Tests.Configuration;

/// <summary>
/// The fake's user-level Arbiter read answers an injected failure as the file repository does: a missing file is the
/// product defaults, and any other refusal is a failure whether or not the fake holds the file.
/// </summary>
public sealed class FakeKyberWeaveConfigRepositoryUserReadTests
{
    private const string Home = "/kw/home";
    private readonly FakeKyberWeaveConfigRepository _configs = new();

    [Fact]
    public void ARefusedReadOfAnAbsentUserConfigIsAFailure()
    {
        using IDisposable refused = _configs.FailReads(
            FakeKyberWeaveConfigRepository.UserConfigPath(Home), new UnauthorizedAccessException("denied"));

        KyberWeaveConfigLoadResult result = _configs.TryLoadUserArbiterConfig(Home);

        Assert.False(result.Success);
        Assert.Equal("denied", result.Error);
    }

    [Fact]
    public void AFileNotFoundOnReadIsTheProductDefaults()
    {
        _configs.WriteUserConfig(Home, "arbiter:\n  enabled: true\n");
        using IDisposable gone = _configs.FailReads(
            FakeKyberWeaveConfigRepository.UserConfigPath(Home), new FileNotFoundException("gone"));

        KyberWeaveConfigLoadResult result = _configs.TryLoadUserArbiterConfig(Home);

        Assert.True(result.Success);
        Assert.False(result.Config!.Arbiter.Enabled);
    }
}
