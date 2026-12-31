using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>The statements that store an ingest problem and its details.</summary>
internal static class IngestProblemSql
{
    /// <summary>Returns the statement that deletes one problem.</summary>
    internal static IReadOnlyList<IStoreStatement> Delete(string problemKey) => [new DeleteIngestProblem { ProblemKey = problemKey }];

    /// <summary>Returns the statement that deletes a harness's problems at some locations, except those reported again.</summary>
    internal static IReadOnlyList<IStoreStatement> DeleteNotReported(
        string harnessId,
        IReadOnlyCollection<string> locations,
        IReadOnlyCollection<string> reportedProblemKeys) =>
    [
        new DeleteIngestProblemsNotReported
        {
            HarnessId = harnessId,
            Locations = locations,
            ReportedProblemKeys = reportedProblemKeys,
        },
    ];

    /// <summary>Returns the statement that deletes the problems with one code of settled sessions and of sessions no longer stored.</summary>
    internal static IReadOnlyList<IStoreStatement> DeleteSettled(string code, IReadOnlyCollection<string> settledSessionKeys) =>
        [new DeleteSettledSessionProblems { Code = code, SettledSessionKeys = settledSessionKeys }];

    internal static void AppendUpsert(List<IStoreStatement> batch, CollectedProblem problem)
    {
        string key = problem.ProblemKey;
        batch.Add(new UpsertIngestProblem
        {
            ProblemKey = key,
            Severity = SeverityToStore(problem.Severity),
            Code = problem.Code,
            Message = problem.Message,
        });

        batch.Add(new DeleteIngestProblemSpan { ProblemKey = key });
        batch.Add(new DeleteIngestProblemLocation { ProblemKey = key });
        batch.Add(new DeleteIngestProblemSession { ProblemKey = key });
        batch.Add(new DeleteIngestProblemHarness { ProblemKey = key });
        batch.Add(new DeleteIngestProblemTimestamp { ProblemKey = key });
        batch.Add(new DeleteIngestProblemStack { ProblemKey = key });

        if (problem.SpanId is not null)
        {
            batch.Add(new InsertIngestProblemSpan { ProblemKey = key, SpanId = problem.SpanId });
        }

        if (problem.Location is not null)
        {
            batch.Add(new InsertIngestProblemLocation { ProblemKey = key, Location = problem.Location });
        }

        if (problem.SessionKey is not null)
        {
            batch.Add(new InsertIngestProblemSession { ProblemKey = key, SessionId = problem.SessionKey });
        }

        if (problem.HarnessId is not null)
        {
            batch.Add(new InsertIngestProblemHarness { ProblemKey = key, HarnessId = problem.HarnessId });
        }

        if (problem.TimestampUtc is not null)
        {
            batch.Add(new InsertIngestProblemTimestamp { ProblemKey = key, TimestampUtc = problem.TimestampUtc });
        }

        if (problem.Stack is not null)
        {
            batch.Add(new InsertIngestProblemStack { ProblemKey = key, Stack = problem.Stack });
        }
    }

    /// <summary>Returns the severity a mapper named. Any word but <c>error</c> and <c>warning</c> is refused.</summary>
    private static ProblemSeverity SeverityToStore(string severity) =>
        StoreValue.Text("ingest_problem", "severity", severity) switch
        {
            "error" => ProblemSeverity.Error,
            "warning" => ProblemSeverity.Warning,
            _ => throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, $"Unsupported ProblemSeverity '{severity}'."),
        };
}
