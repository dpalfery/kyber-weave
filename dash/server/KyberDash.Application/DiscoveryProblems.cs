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
    internal static void Store(SourceDiscoveryResult discovery, IRelationalStoreWriter writer, IOperationalStore store)
    {
        foreach (CollectedProblem problem in discovery.Problems)
        {
            writer.WriteProblem(problem);
        }

        HashSet<string> reported = new(discovery.Problems.Select(static problem => problem.ProblemKey), StringComparer.Ordinal);
        foreach (IGrouping<string, ListedDatabase> databases in (discovery.ListedDatabases ?? [])
                     .GroupBy(static database => database.HarnessId, StringComparer.Ordinal))
        {
            HashSet<string> paths = new(databases.Select(static database => database.DatabasePath), StringComparer.Ordinal);
            foreach (StoredIngestProblem stored in store.ListIngestProblems(databases.Key))
            {
                if (stored.Problem.Location is { } location && paths.Contains(location) && !reported.Contains(stored.Problem.ProblemKey))
                {
                    writer.DeleteProblem(stored.Problem.ProblemKey);
                }
            }
        }
    }
}
