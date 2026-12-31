using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the reads of predictions share, and which statement answers a filter.</summary>
internal static class PredictionSql
{
    /// <summary>Selects predictions with their details.</summary>
    internal const string Predictions = """
        SELECT p.prediction_id, p.finding_id, p.run_id, p.predicted_waste_tokens, p.confidence,
        p.confidence_tier, p.created_at_utc, pc.comparison_run_id, pod.tokens, pcal.score
        FROM prediction p
        LEFT JOIN prediction_comparison pc ON pc.prediction_id = p.prediction_id
        LEFT JOIN prediction_observed_delta pod ON pod.prediction_id = p.prediction_id
        LEFT JOIN prediction_calibration pcal ON pcal.prediction_id = p.prediction_id
        """;

    /// <summary>Makes the statement that reads predictions by the filters given.</summary>
    /// <param name="runId">Run a prediction must have, or <see langword="null"/> for any.</param>
    /// <param name="findingId">Finding a prediction must have, or <see langword="null"/> for any.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement PredictionsFor(string? runId, string? findingId) =>
        runId is not null ? new PredictionsOfRun { RunId = runId, FindingId = findingId }
        : findingId is not null ? new PredictionsOfFinding { FindingId = findingId }
        : new AllPredictions();
}

/// <summary>Reads every prediction, in storage order.</summary>
[StoreSql($"""
    {PredictionSql.Predictions}
    ORDER BY p.rowid ASC
    """)]
internal sealed record AllPredictions : IStoreStatement;

/// <summary>Reads one prediction.</summary>
[StoreSql($"""
    {PredictionSql.Predictions}
    WHERE p.prediction_id = $predictionId
    """)]
internal sealed record PredictionById : IStoreStatement
{
    /// <summary>Prediction to read.</summary>
    public required string PredictionId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$predictionId", SqliteType.Text).Value = PredictionId;
}

/// <summary>Reads the predictions of one run, in storage order.</summary>
[StoreSql($"""
    {PredictionSql.Predictions}
    WHERE p.run_id = $runId AND ($findingId IS NULL OR p.finding_id = $findingId)
    ORDER BY p.rowid ASC
    """)]
internal sealed record PredictionsOfRun : IStoreStatement
{
    /// <summary>Run to read.</summary>
    public required string RunId { get; init => field = StoreValue.Key(value); }

    /// <summary>Finding a prediction must also have, or <see langword="null"/> for any.</summary>
    public required string? FindingId { get; init => field = value is null ? null : StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
        parameters.Add("$findingId", SqliteType.Text).Value = StoreValue.OrNull(FindingId);
    }
}

/// <summary>Reads the predictions of one finding, in storage order.</summary>
[StoreSql($"""
    {PredictionSql.Predictions}
    WHERE p.finding_id = $findingId
    ORDER BY p.rowid ASC
    """)]
internal sealed record PredictionsOfFinding : IStoreStatement
{
    /// <summary>Finding to read.</summary>
    public required string FindingId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
}
