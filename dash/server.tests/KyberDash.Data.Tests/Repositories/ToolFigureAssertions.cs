using KyberDash.Contracts.Repositories;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>Assertions on the tool figures a store reports for one session.</summary>
internal static class ToolFigureAssertions
{
    /// <summary>Asserts that the summary and the tool figures agree on what was invoked, and how often.</summary>
    internal static void AssertToolFigures(
        IRelationalStoreReader reader,
        string sessionKey,
        int expectedToolCalls,
        string[] expectedInvoked,
        Dictionary<string, int> expectedInvocations)
    {
        SessionSummaryFigure summary = reader.SessionSummaryFigures(sessionKey)!;
        Assert.Equal(expectedToolCalls, summary.ToolCalls);
        Assert.Equal(expectedInvoked, summary.ToolsInvoked);

        SessionToolFigureSet tools = reader.SessionToolFigures(sessionKey);
        Assert.Equal(expectedToolCalls, tools.InvocationCount);
        Assert.Equal(
            expectedInvocations,
            tools.Tools.ToDictionary(static tool => tool.Name, static tool => tool.Invocations));
    }
}
