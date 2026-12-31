using KyberDash.Core.Repositories;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Stores a problem, or updates the one with the same key.</summary>
[StoreSql("""
    INSERT INTO ingest_problem (problem_key, severity, code, message)
    VALUES ($problemKey, $severity, $code, $message)
    ON CONFLICT(problem_key) DO UPDATE SET severity = excluded.severity, code = excluded.code, message = excluded.message;
    """)]
internal sealed record UpsertIngestProblem : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <summary>How bad it is.</summary>
    public required ProblemSeverity Severity { get; init => field = StoreValue.InSet(value, StoredVocabulary.FormatProblemSeverity); }

    /// <summary>Code of the problem.</summary>
    public required string Code { get; init => field = StoreValue.Text("ingest_problem", "code", value); }

    /// <summary>The message.</summary>
    public required string Message { get; init => field = StoreValue.Text("ingest_problem", "message", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
        parameters.Add("$severity", SqliteType.Text).Value = StoredVocabulary.FormatProblemSeverity(Severity);
        parameters.Add("$code", SqliteType.Text).Value = Code;
        parameters.Add("$message", SqliteType.Text).Value = Message;
    }
}

/// <summary>Deletes a problem and, by cascade, its details.</summary>
[StoreSql("DELETE FROM ingest_problem WHERE problem_key = $problemKey;")]
internal sealed record DeleteIngestProblem : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
}

/// <summary>
/// Deletes the problems of one harness at some locations, except those just reported again. The harness index narrows
/// the rows first.
/// </summary>
[StoreSql("""
    DELETE FROM ingest_problem
    WHERE problem_id IN (
        SELECT iph.problem_id
        FROM ingest_problem_harness AS iph
        CROSS JOIN ingest_problem_location AS ipl ON ipl.problem_id = iph.problem_id
        WHERE iph.harness_id = $harnessId AND ipl.location IN (SELECT value FROM json_each($locations)))
      AND problem_key NOT IN (SELECT value FROM json_each($reportedProblemKeys));
    """)]
internal sealed record DeleteIngestProblemsNotReported : IStoreStatement
{
    /// <summary>Harness the problems belong to.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <summary>Locations that were checked.</summary>
    public required IReadOnlyCollection<string> Locations { get; init => field = StoreValue.Keys(value); }

    /// <summary>Keys of the problems the check found.</summary>
    public required IReadOnlyCollection<string> ReportedProblemKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$locations", SqliteType.Text).Value = StoreValue.JsonArray(Locations);
        parameters.Add("$reportedProblemKeys", SqliteType.Text).Value = StoreValue.JsonArray(ReportedProblemKeys);
    }
}

/// <summary>
/// Deletes the problems with one code and, by cascade, their details, when their session is settled or no longer stored.
/// </summary>
[StoreSql("""
    DELETE FROM ingest_problem
    WHERE code = $code AND problem_id IN (
        SELECT problem_id FROM ingest_problem_session
        WHERE session_id IN (SELECT value FROM json_each($settledSessionKeys))
           OR session_id NOT IN (SELECT session_id FROM session));
    """)]
internal sealed record DeleteSettledSessionProblems : IStoreStatement
{
    /// <summary>Code of the problems.</summary>
    public required string Code { get; init => field = StoreValue.Text("ingest_problem", "code", value); }

    /// <summary>Keys of the sessions that no longer have the problem.</summary>
    public required IReadOnlyCollection<string> SettledSessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$code", SqliteType.Text).Value = Code;
        parameters.Add("$settledSessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SettledSessionKeys);
    }
}

/// <summary>Deletes the span of a problem.</summary>
[StoreSql("DELETE FROM ingest_problem_span WHERE problem_id = (SELECT problem_id FROM ingest_problem WHERE problem_key = $problemKey);")]
internal sealed record DeleteIngestProblemSpan : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
}

/// <summary>Deletes the location of a problem.</summary>
[StoreSql("DELETE FROM ingest_problem_location WHERE problem_id = (SELECT problem_id FROM ingest_problem WHERE problem_key = $problemKey);")]
internal sealed record DeleteIngestProblemLocation : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
}

/// <summary>Deletes the session of a problem.</summary>
[StoreSql("DELETE FROM ingest_problem_session WHERE problem_id = (SELECT problem_id FROM ingest_problem WHERE problem_key = $problemKey);")]
internal sealed record DeleteIngestProblemSession : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
}

/// <summary>Deletes the harness of a problem.</summary>
[StoreSql("DELETE FROM ingest_problem_harness WHERE problem_id = (SELECT problem_id FROM ingest_problem WHERE problem_key = $problemKey);")]
internal sealed record DeleteIngestProblemHarness : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
}

/// <summary>Deletes the time of a problem.</summary>
[StoreSql("DELETE FROM ingest_problem_timestamp WHERE problem_id = (SELECT problem_id FROM ingest_problem WHERE problem_key = $problemKey);")]
internal sealed record DeleteIngestProblemTimestamp : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
}

/// <summary>Deletes the stack trace of a problem.</summary>
[StoreSql("DELETE FROM ingest_problem_stack WHERE problem_id = (SELECT problem_id FROM ingest_problem WHERE problem_key = $problemKey);")]
internal sealed record DeleteIngestProblemStack : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
}

/// <summary>Stores the span of a problem.</summary>
[StoreSql("""
    INSERT INTO ingest_problem_span (problem_id, span_id)
    SELECT problem_id, $spanId FROM ingest_problem WHERE problem_key = $problemKey;
    """)]
internal sealed record InsertIngestProblemSpan : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <summary>Span the problem is about.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("ingest_problem_span", "span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
    }
}

/// <summary>Stores the location of a problem.</summary>
[StoreSql("""
    INSERT INTO ingest_problem_location (problem_id, location)
    SELECT problem_id, $location FROM ingest_problem WHERE problem_key = $problemKey;
    """)]
internal sealed record InsertIngestProblemLocation : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <summary>Where the problem is.</summary>
    public required string Location { get; init => field = StoreValue.Text("ingest_problem_location", "location", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
        parameters.Add("$location", SqliteType.Text).Value = Location;
    }
}

/// <summary>Stores the session of a problem.</summary>
[StoreSql("""
    INSERT INTO ingest_problem_session (problem_id, session_id)
    SELECT problem_id, $sessionId FROM ingest_problem WHERE problem_key = $problemKey;
    """)]
internal sealed record InsertIngestProblemSession : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <summary>Session the problem is about.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("ingest_problem_session", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
    }
}

/// <summary>Stores the harness of a problem.</summary>
[StoreSql("""
    INSERT INTO ingest_problem_harness (problem_id, harness_id)
    SELECT problem_id, $harnessId FROM ingest_problem WHERE problem_key = $problemKey;
    """)]
internal sealed record InsertIngestProblemHarness : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <summary>Harness the problem is about.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("ingest_problem_harness", "harness_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
    }
}

/// <summary>Stores the time of a problem.</summary>
[StoreSql("""
    INSERT INTO ingest_problem_timestamp (problem_id, timestamp_utc)
    SELECT problem_id, $timestampUtc FROM ingest_problem WHERE problem_key = $problemKey;
    """)]
internal sealed record InsertIngestProblemTimestamp : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <summary>When the problem happened, as the text its mapper made. It is stored unchanged.</summary>
    public required string TimestampUtc { get; init => field = StoreValue.NonEmptyText("ingest_problem_timestamp", "timestamp_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
        parameters.Add("$timestampUtc", SqliteType.Text).Value = TimestampUtc;
    }
}

/// <summary>Stores the stack trace of a problem.</summary>
[StoreSql("""
    INSERT INTO ingest_problem_stack (problem_id, stack)
    SELECT problem_id, $stack FROM ingest_problem WHERE problem_key = $problemKey;
    """)]
internal sealed record InsertIngestProblemStack : IStoreStatement
{
    /// <summary>Key of the problem.</summary>
    public required string ProblemKey { get; init => field = StoreValue.Text("ingest_problem", "problem_key", value); }

    /// <summary>The stack trace.</summary>
    public required string Stack { get; init => field = StoreValue.Text("ingest_problem_stack", "stack", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$problemKey", SqliteType.Text).Value = ProblemKey;
        parameters.Add("$stack", SqliteType.Text).Value = Stack;
    }
}
