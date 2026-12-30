using KyberWeave.Core.Squad.Deployment;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>A <c>hooks</c> value of the wrong shape is the user's content, so it is never reported empty.</summary>
public sealed class SquadHookJsonBlockMalformedHooksTests
{
    [Theory]
    [InlineData(SquadHookBlockFormat.Cursor, "{\"hooks\":\"oops\"}")]
    [InlineData(SquadHookBlockFormat.Codex, "{\"hooks\":[]}")]
    [InlineData(SquadHookBlockFormat.Claude, "{\"hooks\":42}")]
    [InlineData(SquadHookBlockFormat.Claude, "{\"hooks\":null}")]
    [InlineData(SquadHookBlockFormat.Cursor, "{\"version\":1,\"hooks\":null}")]
    public void IsEmptyIsFalseWhenHooksIsNotAnObject(SquadHookBlockFormat format, string json) =>
        Assert.False(SquadHookJsonBlock.IsEmpty(format, json));

    [Theory]
    [InlineData(SquadHookBlockFormat.Cursor, "{}")]
    [InlineData(SquadHookBlockFormat.Codex, "{\"hooks\":{}}")]
    public void IsEmptyIsTrueWhenHooksIsAbsentOrEmpty(SquadHookBlockFormat format, string json) =>
        Assert.True(SquadHookJsonBlock.IsEmpty(format, json));
}
