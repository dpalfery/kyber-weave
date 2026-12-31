using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;

namespace KyberDash.Application;

/// <summary>Stores what a discovery pass found wrong, and removes what an earlier pass found that is no longer so.</summary>
internal static class DiscoveryProblems
{
    /// <summary>
    /// Writes the problems of a pass. For each database the pass read to the end, it also deletes the stored problems
    /// that name the database as their location and that the pass did not report again. A problem of one conversation's
    /// import names the conversation too, so it stays.
    /// </summary>
    internal static void Store(SourceDiscoveryResult discovery, IRelationalStoreWriter writer)
    {
        foreach (CollectedProblem problem in discovery.Problems)
        {
            writer.WriteProblem(problem);
        }

        string[] reported = [.. discovery.Problems.Select(static problem => problem.ProblemKey)];
        foreach (IGrouping<string, ListedDatabase> databases in (discovery.ListedDatabases ?? [])
                     .GroupBy(static database => database.HarnessId, StringComparer.Ordinal))
        {
            writer.DeleteProblemsNotReported(databases.Key, [.. databases.Select(static database => database.DatabasePath)], reported);
        }
    }
}
