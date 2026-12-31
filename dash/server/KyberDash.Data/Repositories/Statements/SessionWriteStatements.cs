using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Stores a session, or updates the one with the same id.</summary>
[StoreSql("""
    INSERT INTO session (session_id, harness_id, native_session_id)
    VALUES ($sessionId, $harnessId, $nativeSessionId)
    ON CONFLICT(session_id) DO UPDATE SET harness_id = excluded.harness_id, native_session_id = excluded.native_session_id;
    """)]
internal sealed record UpsertSession : IStoreStatement
{
    /// <summary>Key of the session.</summary>
    public required string SessionId { get; init => field = StoreValue.NonEmptyText("session", "session_id", value); }

    /// <summary>Harness the session ran in.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("session", "harness_id", value); }

    /// <summary>The harness's own id for the session.</summary>
    public required string NativeSessionId { get; init => field = StoreValue.Text("session", "native_session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$nativeSessionId", SqliteType.Text).Value = NativeSessionId;
    }
}

/// <summary>Gives the sessions of a harness that has none of their records to the harness of their latest record.</summary>
[StoreSql("""
    UPDATE session SET harness_id = (
    SELECT r.harness_id FROM record_session_link rsl JOIN record r ON r.span_id = rsl.span_id
    WHERE rsl.session_key = session.session_id ORDER BY r.started_at_utc DESC, r.span_id DESC LIMIT 1)
    WHERE harness_id = $harnessId
    AND EXISTS (SELECT 1 FROM record_session_link rsl WHERE rsl.session_key = session.session_id)
    AND NOT EXISTS (
    SELECT 1 FROM record_session_link rsl JOIN record r ON r.span_id = rsl.span_id
    WHERE rsl.session_key = session.session_id AND r.harness_id = $harnessId);
    """)]
internal sealed record AssignSessionsToRemainingHarness : IStoreStatement
{
    /// <summary>Harness the sessions are stored under.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("session", "harness_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Deletes the working directory of a session.</summary>
[StoreSql("DELETE FROM session_workspace WHERE session_id = $sessionId;")]
internal sealed record DeleteSessionWorkspace : IStoreStatement
{
    /// <summary>Session to clear.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_workspace", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Deletes the repository name of a session.</summary>
[StoreSql("DELETE FROM session_repository WHERE session_id = $sessionId;")]
internal sealed record DeleteSessionRepository : IStoreStatement
{
    /// <summary>Session to clear.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_repository", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Deletes the branch name of a session.</summary>
[StoreSql("DELETE FROM session_branch WHERE session_id = $sessionId;")]
internal sealed record DeleteSessionBranch : IStoreStatement
{
    /// <summary>Session to clear.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_branch", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Deletes the title of a session.</summary>
[StoreSql("DELETE FROM session_title WHERE session_id = $sessionId;")]
internal sealed record DeleteSessionTitle : IStoreStatement
{
    /// <summary>Session to clear.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_title", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Deletes the reported model usage of a session.</summary>
[StoreSql("DELETE FROM session_model_usage WHERE session_id = $sessionId;")]
internal sealed record DeleteSessionModelUsage : IStoreStatement
{
    /// <summary>Session to clear.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_model_usage", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Stores the directory a session worked in.</summary>
[StoreSql("INSERT INTO session_workspace (session_id, working_directory) VALUES ($sessionId, $workingDirectory);")]
internal sealed record InsertSessionWorkspace : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_workspace", "session_id", value); }

    /// <summary>Path of the directory.</summary>
    public required string WorkingDirectory { get; init => field = StoreValue.Text("session_workspace", "working_directory", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$workingDirectory", SqliteType.Text).Value = WorkingDirectory;
    }
}

/// <summary>Stores the repository a session worked in.</summary>
[StoreSql("INSERT INTO session_repository (session_id, repo_name) VALUES ($sessionId, $repoName);")]
internal sealed record InsertSessionRepository : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_repository", "session_id", value); }

    /// <summary>Name of the repository.</summary>
    public required string RepoName { get; init => field = StoreValue.Text("session_repository", "repo_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$repoName", SqliteType.Text).Value = RepoName;
    }
}

/// <summary>Stores the branch a session worked on.</summary>
[StoreSql("INSERT INTO session_branch (session_id, branch_name) VALUES ($sessionId, $branchName);")]
internal sealed record InsertSessionBranch : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_branch", "session_id", value); }

    /// <summary>Name of the branch.</summary>
    public required string BranchName { get; init => field = StoreValue.Text("session_branch", "branch_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$branchName", SqliteType.Text).Value = BranchName;
    }
}

/// <summary>Stores the title of a session.</summary>
[StoreSql("INSERT INTO session_title (session_id, title) VALUES ($sessionId, $title);")]
internal sealed record InsertSessionTitle : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_title", "session_id", value); }

    /// <summary>The title.</summary>
    public required string Title { get; init => field = StoreValue.Text("session_title", "title", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$title", SqliteType.Text).Value = Title;
    }
}

/// <summary>Stores one count of the usage a harness reported for a session.</summary>
[StoreSql("""
    INSERT INTO session_model_usage (session_id, snapshot_position, model_id, token_class, token_count)
    VALUES ($sessionId, $snapshotPosition, $modelId, $tokenClass, $tokenCount);
    """)]
internal sealed record InsertSessionModelUsage : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_model_usage", "session_id", value); }

    /// <summary>Position of the report in the session.</summary>
    public required int SnapshotPosition { get; init; }

    /// <summary>Model the count is for.</summary>
    public required string ModelId { get; init => field = StoreValue.Text("session_model_usage", "model_id", value); }

    /// <summary>Which tokens were counted.</summary>
    public required TokenClass TokenClass { get; init => field = StoreValue.InSet(value, StoredVocabulary.FormatTokenClass); }

    /// <summary>The count.</summary>
    public required long TokenCount { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$snapshotPosition", SqliteType.Integer).Value = SnapshotPosition;
        parameters.Add("$modelId", SqliteType.Text).Value = ModelId;
        parameters.Add("$tokenClass", SqliteType.Text).Value = StoredVocabulary.FormatTokenClass(TokenClass);
        parameters.Add("$tokenCount", SqliteType.Integer).Value = TokenCount;
    }
}
