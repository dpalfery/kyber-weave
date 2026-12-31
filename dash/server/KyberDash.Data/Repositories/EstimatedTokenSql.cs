using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;

namespace KyberDash.Data.Repositories;

/// <summary>Builds the statements that remove estimated token counts from the records of a file.</summary>
internal static class EstimatedTokenSql
{
    /// <summary>
    /// Clears the estimates. The caller starts a full projection pass so that no figure worked out from them stays,
    /// so sessions whose text was deleted are made to take part in it.
    /// </summary>
    /// <param name="harnessId">Harness the file belongs to.</param>
    /// <param name="sourceLocator">Path of the file.</param>
    /// <param name="estimated">Which token counts of the file are estimates.</param>
    /// <returns>The statements, in order.</returns>
    public static IReadOnlyList<IStoreStatement> Clear(string harnessId, string sourceLocator, EstimatedRecordTokens estimated)
    {
        string harness = StoreValue.Text("source", "harness_id", harnessId);
        string locator = StoreValue.Text("source", "locator", sourceLocator);
        IReadOnlyList<IStoreStatement> tokens = estimated switch
        {
            EstimatedRecordTokens.AllRecordTokens =>
            [
                new DeleteFileTokenCounts { HarnessId = harness, Locator = locator },
                new DeleteFileReportedTotals { HarnessId = harness, Locator = locator },
            ],
            EstimatedRecordTokens.RecordsWithoutReportedTotal =>
                [new DeleteFileTokenCountsWithoutTotal { HarnessId = harness, Locator = locator }],
            _ => throw new ArgumentOutOfRangeException(nameof(estimated), estimated, "Unsupported estimated token scope."),
        };
        return [.. tokens, new RebuildTextDeletedSessionsOfFile { HarnessId = harness, Locator = locator }];
    }
}
