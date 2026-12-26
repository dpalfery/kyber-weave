using KyberDash.Contracts.Repositories;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// States the expected tool figures directly. The SQLite and in-memory stores share
/// <see cref="ToolFigureMath"/>, so comparing the two stores cannot catch an error in it.
/// </summary>
public sealed class ToolFigureMathTests
{
    [Fact]
    public void BuildToolSummaries_ListsRankedThenDefinedByCostThenInvokedOnly()
    {
        StoredSessionProjection? projection = Projection(
            ranked:
            [
                new StoredSchemaRankedTool(0, "ranked", 300, Invoked: false, "ranked-server"),
                new StoredSchemaRankedTool(1, "ranked-undefined", 50, Invoked: true),
            ]);
        Dictionary<string, (long SchemaTokens, string? Server, HashSet<string> SpanIds)> definitions = new(StringComparer.Ordinal)
        {
            ["cheap-b"] = (5, null, Spans("x")),
            ["cheap-a"] = (5, null, Spans("x")),
            ["costly"] = (40, "srv", Spans("x")),
            ["ranked"] = (100, "ignored", Spans("x", "y")),
        };

        List<ReadTimeSessionToolSummary> tools = ToolFigureMath.BuildToolSummaries(
            projection,
            turnCount: 4,
            definitions,
            toolsInvoked: ["costly", "undeclared"],
            Counts(("costly", 2), ("undeclared", 1)),
            Counts(("costly", 1)));

        Assert.Equal(
            [
                new ReadTimeSessionToolSummary("ranked", "ranked-server", 100, 0, 3, 0, 300, false),
                new ReadTimeSessionToolSummary("ranked-undefined", null, 0, 0, 4, 0, 50, true),
                new ReadTimeSessionToolSummary("costly", "srv", 40, 2, 4, 1, 160, true),
                new ReadTimeSessionToolSummary("cheap-a", null, 5, 0, 4, 0, 20, false),
                new ReadTimeSessionToolSummary("cheap-b", null, 5, 0, 4, 0, 20, false),
                new ReadTimeSessionToolSummary("undeclared", null, 0, 1, 0, 0, 0, true),
            ],
            tools);
    }

    [Fact]
    public void BuildToolSummaries_WithoutATurnCount_CountsTheSpansThatDefinedTheTool()
    {
        Dictionary<string, (long SchemaTokens, string? Server, HashSet<string> SpanIds)> definitions = new(StringComparer.Ordinal)
        {
            ["tool"] = (10, null, Spans("x", "y")),
        };

        ReadTimeSessionToolSummary tool = Assert.Single(
            ToolFigureMath.BuildToolSummaries(null, 0, definitions, [], Counts(), Counts()));

        Assert.Equal((2, 20L), (tool.TurnsResident, tool.TotalSchemaCost));
    }

    [Fact]
    public void BuildServerSummaries_ListsProjectedServersFirstThenOthersByCost()
    {
        StoredSessionProjection? projection = Projection(servers: [new StoredSchemaServerTokens("projected", 1)]);
        ReadTimeSessionToolSummary[] tools =
        [
            new("a", "small", 1, 0, 1, 0, 10, false),
            new("b", "large", 2, 3, 1, 0, 90, true),
            new("c", "large", 4, 0, 1, 0, 5, false),
            new("d", null, 9, 9, 1, 0, 900, true),
        ];

        List<ReadTimeSessionServerSummary> servers = ToolFigureMath.BuildServerSummaries(projection, tools);

        Assert.Equal(
            [
                new ReadTimeSessionServerSummary("projected", true, 0, 0, 0, 0, 0),
                new ReadTimeSessionServerSummary("large", true, 2, 6, 3, 1, 5),
                new ReadTimeSessionServerSummary("small", true, 1, 1, 0, 1, 10),
            ],
            servers);
    }

    [Fact]
    public void ResolveUnusedRange_BoundsTheCostByCachedAndFreshRates()
    {
        StoredSessionProjection? projection = Projection(unusedResidencies: 1_000_000);

        Assert.Equal(
            new UnusedSchemaRange(1_000_000, 0.2, 2, "USD"),
            ToolFigureMath.ResolveUnusedRange(projection, "copilot-cli", ["claude-sonnet-5-5"], null));
        Assert.Equal(
            new UnusedSchemaRange(1_000_000, 1_000_000, 3_000_000, "USD"),
            ToolFigureMath.ResolveUnusedRange(projection, "claude-code", ["test-model"], new TestRates()));
    }

    [Theory]
    [InlineData("copilot-cli", "unlisted-model")]
    [InlineData("claude-code", "unlisted-model")]
    [InlineData("claude-code", null)]
    public void ResolveUnusedRange_WithoutARate_ReturnsTheResidenciesUnpriced(string harnessId, string? model)
    {
        UnusedSchemaRange? range = ToolFigureMath.ResolveUnusedRange(
            Projection(unusedResidencies: 70), harnessId, model is null ? [] : [model], new TestRates());

        Assert.Equal(new UnusedSchemaRange(70, 0, 70, null), range);
    }

    [Fact]
    public void ResolveUnusedRange_WithoutMeasuredResidencies_ReturnsNull()
    {
        Assert.Null(ToolFigureMath.ResolveUnusedRange(null, "claude-code", ["test-model"], new TestRates()));
        Assert.Null(ToolFigureMath.ResolveUnusedRange(Projection(), "claude-code", ["test-model"], new TestRates()));
    }

    [Fact]
    public void BuildServerTokens_PrefersTheSchemaAndOtherwiseTotalsMeasuredToolCosts()
    {
        ReadTimeSessionToolSummary[] tools =
        [
            new("a", "small", 1, 0, 1, 0, 10, false),
            new("b", "large", 2, 3, 1, 0, 90, true),
            new("c", "large", 4, 0, 1, 0, 5, false),
            new("d", "free", 0, 1, 0, 0, 0, true),
            new("e", null, 9, 9, 1, 0, 900, true),
        ];
        StoredSessionSchema schema = new(0, 0, [], [new StoredSchemaServerTokens("stored", 7)]);

        Assert.Equal([new StoredSchemaServerTokens("stored", 7)], ToolFigureMath.BuildServerTokens(schema, tools));
        Assert.Equal(
            [new StoredSchemaServerTokens("large", 95), new StoredSchemaServerTokens("small", 10)],
            ToolFigureMath.BuildServerTokens(null, tools));
    }

    [Fact]
    public void SummarizeTools_ReturnsMaximumTotalAndUnusedCount()
    {
        ReadTimeSessionToolSummary[] tools =
        [
            new("a", null, 1, 0, 1, 0, 10, false),
            new("b", null, 2, 3, 1, 0, 90, true),
        ];

        Assert.Equal((90L, 100L, 1), ToolFigureMath.SummarizeTools(tools));
        Assert.Equal((null, 0L, 0), ToolFigureMath.SummarizeTools([]));
    }

    private static StoredSessionProjection? Projection(
        IReadOnlyList<StoredSchemaRankedTool>? ranked = null,
        IReadOnlyList<StoredSchemaServerTokens>? servers = null,
        long? unusedResidencies = null) =>
        ToolFigureMath.BuildSchemaProjection("s", new StoredSessionSchema(0, 0, ranked ?? [], servers ?? [], unusedResidencies));

    private static HashSet<string> Spans(params string[] ids) => new(ids, StringComparer.Ordinal);

    private static Dictionary<string, int> Counts(params (string Name, int Count)[] counts) =>
        counts.ToDictionary(static entry => entry.Name, static entry => entry.Count, StringComparer.Ordinal);

    private sealed class TestRates : IModelPricingLookup
    {
        public ModelCosts? GetModelCosts(string model) =>
            string.Equals(model, "test-model", StringComparison.Ordinal) ? new ModelCosts(3, 0, 0, 1, 0, 1, true) : null;
    }
}
