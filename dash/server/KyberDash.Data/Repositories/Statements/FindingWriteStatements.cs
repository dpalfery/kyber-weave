using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Deletes a finding and, by cascade, its details.</summary>
[StoreSql("DELETE FROM finding WHERE finding_id = $findingId;")]
internal sealed record DeleteFinding : IStoreStatement
{
    /// <summary>Finding to delete.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("finding", "finding_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
}

/// <summary>Deletes the findings of a session.</summary>
[StoreSql("DELETE FROM finding WHERE finding_id IN (SELECT finding_id FROM finding_session WHERE session_id = $sessionId);")]
internal sealed record DeleteFindingsOfSession : IStoreStatement
{
    /// <summary>Session to clear.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("finding_session", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Stores a finding.</summary>
[StoreSql("""
    INSERT INTO finding (finding_id, detector_id, title, mechanism, confidence, recommendation, outcome_risk_caveat, rank_score)
    VALUES ($findingId, $detectorId, $title, $mechanism, $confidence, $recommendation, $outcomeRiskCaveat, $rankScore);
    """)]
internal sealed record InsertFinding : IStoreStatement
{
    /// <summary>The finding.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("finding", "finding_id", value); }

    /// <summary>Detector that made it.</summary>
    public required string DetectorId { get; init => field = StoreValue.Text("finding", "detector_id", value); }

    /// <summary>The title.</summary>
    public required string Title { get; init => field = StoreValue.Text("finding", "title", value); }

    /// <summary>What went wrong.</summary>
    public required string Mechanism { get; init => field = StoreValue.Text("finding", "mechanism", value); }

    /// <summary>How sure the detector is.</summary>
    public required string Confidence { get; init => field = StoreValue.Text("finding", "confidence", value); }

    /// <summary>What to do.</summary>
    public required string Recommendation { get; init => field = StoreValue.Text("finding", "recommendation", value); }

    /// <summary>What may go wrong when it is done.</summary>
    public required string OutcomeRiskCaveat { get; init => field = StoreValue.Text("finding", "outcome_risk_caveat", value); }

    /// <summary>Where it ranks.</summary>
    public required double RankScore { get; init => field = StoreValue.Finite("finding", "rank_score", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
        parameters.Add("$detectorId", SqliteType.Text).Value = DetectorId;
        parameters.Add("$title", SqliteType.Text).Value = Title;
        parameters.Add("$mechanism", SqliteType.Text).Value = Mechanism;
        parameters.Add("$confidence", SqliteType.Text).Value = Confidence;
        parameters.Add("$recommendation", SqliteType.Text).Value = Recommendation;
        parameters.Add("$outcomeRiskCaveat", SqliteType.Text).Value = OutcomeRiskCaveat;
        parameters.Add("$rankScore", SqliteType.Real).Value = RankScore;
    }
}

/// <summary>Stores the waste a finding estimates.</summary>
[StoreSql("INSERT INTO finding_estimated_waste (finding_id, tokens) VALUES ($findingId, $tokens);")]
internal sealed record InsertFindingEstimatedWaste : IStoreStatement
{
    /// <summary>Finding the value belongs to.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("finding_estimated_waste", "finding_id", value); }

    /// <summary>The tokens.</summary>
    public required long Tokens { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
        parameters.Add("$tokens", SqliteType.Integer).Value = Tokens;
    }
}

/// <summary>Stores the range of a finding's estimate.</summary>
[StoreSql("INSERT INTO finding_error_bar (finding_id, lower, upper) VALUES ($findingId, $lower, $upper);")]
internal sealed record InsertFindingErrorBar : IStoreStatement
{
    /// <summary>Finding the value belongs to.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("finding_error_bar", "finding_id", value); }

    /// <summary>Lowest value.</summary>
    public required double Lower { get; init => field = StoreValue.Finite("finding_error_bar", "lower", value); }

    /// <summary>Highest value.</summary>
    public required double Upper { get; init => field = StoreValue.Finite("finding_error_bar", "upper", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
        parameters.Add("$lower", SqliteType.Real).Value = Lower;
        parameters.Add("$upper", SqliteType.Real).Value = Upper;
    }
}

/// <summary>Stores one piece of evidence of a finding.</summary>
[StoreSql("""
    INSERT INTO finding_evidence_link (finding_id, position, span_id, turn_index, description)
    VALUES ($findingId, $position, $spanId, $turnIndex, $description);
    """)]
internal sealed record InsertFindingEvidenceLink : IStoreStatement
{
    /// <summary>Finding the value belongs to.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("finding_evidence_link", "finding_id", value); }

    /// <summary>Position of the evidence.</summary>
    public required int Position { get; init; }

    /// <summary>Span it points at.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("finding_evidence_link", "span_id", value); }

    /// <summary>Turn it points at.</summary>
    public required int TurnIndex { get; init => field = StoreValue.NotNegative(value); }

    /// <summary>What it shows.</summary>
    public required string Description { get; init => field = StoreValue.Text("finding_evidence_link", "description", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$turnIndex", SqliteType.Integer).Value = TurnIndex;
        parameters.Add("$description", SqliteType.Text).Value = Description;
    }
}

/// <summary>Stores the run of a finding.</summary>
[StoreSql("INSERT INTO finding_run (finding_id, run_id) VALUES ($findingId, $runId);")]
internal sealed record InsertFindingRun : IStoreStatement
{
    /// <summary>Finding the value belongs to.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("finding_run", "finding_id", value); }

    /// <summary>The run.</summary>
    public required string RunId { get; init => field = StoreValue.Text("finding_run", "run_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
    }
}

/// <summary>Stores the session of a finding.</summary>
[StoreSql("INSERT INTO finding_session (finding_id, session_id) VALUES ($findingId, $sessionId);")]
internal sealed record InsertFindingSession : IStoreStatement
{
    /// <summary>Finding the value belongs to.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("finding_session", "finding_id", value); }

    /// <summary>The session.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("finding_session", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
    }
}

/// <summary>Stores how a finding was measured.</summary>
[StoreSql("INSERT INTO finding_measurement_class (finding_id, measurement_class) VALUES ($findingId, $measurementClass);")]
internal sealed record InsertFindingMeasurementClass : IStoreStatement
{
    /// <summary>Finding the value belongs to.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("finding_measurement_class", "finding_id", value); }

    /// <summary>The class.</summary>
    public required string MeasurementClass { get; init => field = StoreValue.Text("finding_measurement_class", "measurement_class", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
        parameters.Add("$measurementClass", SqliteType.Text).Value = MeasurementClass;
    }
}

/// <summary>Stores what a finding's confidence rests on.</summary>
[StoreSql("INSERT INTO finding_confidence_basis (finding_id, confidence_basis) VALUES ($findingId, $confidenceBasis);")]
internal sealed record InsertFindingConfidenceBasis : IStoreStatement
{
    /// <summary>Finding the value belongs to.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("finding_confidence_basis", "finding_id", value); }

    /// <summary>The basis.</summary>
    public required string ConfidenceBasis { get; init => field = StoreValue.Text("finding_confidence_basis", "confidence_basis", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
        parameters.Add("$confidenceBasis", SqliteType.Text).Value = ConfidenceBasis;
    }
}

/// <summary>Stores what would make a finding surer.</summary>
[StoreSql("INSERT INTO finding_what_would_raise_it (finding_id, text) VALUES ($findingId, $text);")]
internal sealed record InsertFindingWhatWouldRaiseIt : IStoreStatement
{
    /// <summary>Finding the value belongs to.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("finding_what_would_raise_it", "finding_id", value); }

    /// <summary>The text.</summary>
    public required string Text { get; init => field = StoreValue.Text("finding_what_would_raise_it", "text", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
        parameters.Add("$text", SqliteType.Text).Value = Text;
    }
}

/// <summary>Stores the context window a finding warns about.</summary>
[StoreSql("INSERT INTO finding_compaction_hazard (finding_id, context_limit, context_limit_source) VALUES ($findingId, $contextLimit, $contextLimitSource);")]
internal sealed record InsertFindingCompactionHazard : IStoreStatement
{
    /// <summary>Finding the value belongs to.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("finding_compaction_hazard", "finding_id", value); }

    /// <summary>Size of the window in tokens.</summary>
    public required long ContextLimit { get; init; }

    /// <summary>Where the size came from.</summary>
    public required string ContextLimitSource { get; init => field = StoreValue.Text("finding_compaction_hazard", "context_limit_source", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
        parameters.Add("$contextLimit", SqliteType.Integer).Value = ContextLimit;
        parameters.Add("$contextLimitSource", SqliteType.Text).Value = ContextLimitSource;
    }
}

/// <summary>Deletes a prediction and, by cascade, its details.</summary>
[StoreSql("DELETE FROM prediction WHERE prediction_id = $predictionId;")]
internal sealed record DeletePrediction : IStoreStatement
{
    /// <summary>Prediction to delete.</summary>
    public required string PredictionId { get; init => field = StoreValue.Text("prediction", "prediction_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$predictionId", SqliteType.Text).Value = PredictionId;
}

/// <summary>Stores a prediction.</summary>
[StoreSql("""
    INSERT INTO prediction (prediction_id, finding_id, run_id, predicted_waste_tokens, confidence, confidence_tier, created_at_utc)
    VALUES ($predictionId, $findingId, $runId, $predictedWasteTokens, $confidence, $confidenceTier, $createdAtUtc);
    """)]
internal sealed record InsertPrediction : IStoreStatement
{
    /// <summary>The prediction.</summary>
    public required string PredictionId { get; init => field = StoreValue.Text("prediction", "prediction_id", value); }

    /// <summary>Finding it is about.</summary>
    public required string FindingId { get; init => field = StoreValue.Text("prediction", "finding_id", value); }

    /// <summary>Run it was made for.</summary>
    public required string RunId { get; init => field = StoreValue.Text("prediction", "run_id", value); }

    /// <summary>Waste it predicts, in tokens.</summary>
    public required long PredictedWasteTokens { get; init; }

    /// <summary>How sure it is.</summary>
    public required double Confidence { get; init => field = StoreValue.Finite("prediction", "confidence", value); }

    /// <summary>Name of that level.</summary>
    public required string ConfidenceTier { get; init => field = StoreValue.Text("prediction", "confidence_tier", value); }

    /// <summary>When it was made.</summary>
    public required string CreatedAtUtc { get; init => field = StoreValue.NonEmptyText("prediction", "created_at_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$predictionId", SqliteType.Text).Value = PredictionId;
        parameters.Add("$findingId", SqliteType.Text).Value = FindingId;
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
        parameters.Add("$predictedWasteTokens", SqliteType.Integer).Value = PredictedWasteTokens;
        parameters.Add("$confidence", SqliteType.Real).Value = Confidence;
        parameters.Add("$confidenceTier", SqliteType.Text).Value = ConfidenceTier;
        parameters.Add("$createdAtUtc", SqliteType.Text).Value = CreatedAtUtc;
    }
}

/// <summary>Stores the run a prediction is compared with.</summary>
[StoreSql("INSERT INTO prediction_comparison (prediction_id, comparison_run_id) VALUES ($predictionId, $comparisonRunId);")]
internal sealed record InsertPredictionComparison : IStoreStatement
{
    /// <summary>Prediction the value belongs to.</summary>
    public required string PredictionId { get; init => field = StoreValue.Text("prediction_comparison", "prediction_id", value); }

    /// <summary>The run.</summary>
    public required string ComparisonRunId { get; init => field = StoreValue.Text("prediction_comparison", "comparison_run_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$predictionId", SqliteType.Text).Value = PredictionId;
        parameters.Add("$comparisonRunId", SqliteType.Text).Value = ComparisonRunId;
    }
}

/// <summary>Stores the change seen after a prediction.</summary>
[StoreSql("INSERT INTO prediction_observed_delta (prediction_id, tokens) VALUES ($predictionId, $tokens);")]
internal sealed record InsertPredictionObservedDelta : IStoreStatement
{
    /// <summary>Prediction the value belongs to.</summary>
    public required string PredictionId { get; init => field = StoreValue.Text("prediction_observed_delta", "prediction_id", value); }

    /// <summary>The change in tokens.</summary>
    public required long Tokens { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$predictionId", SqliteType.Text).Value = PredictionId;
        parameters.Add("$tokens", SqliteType.Integer).Value = Tokens;
    }
}

/// <summary>Stores how good a prediction was.</summary>
[StoreSql("INSERT INTO prediction_calibration (prediction_id, score) VALUES ($predictionId, $score);")]
internal sealed record InsertPredictionCalibration : IStoreStatement
{
    /// <summary>Prediction the value belongs to.</summary>
    public required string PredictionId { get; init => field = StoreValue.Text("prediction_calibration", "prediction_id", value); }

    /// <summary>The score.</summary>
    public required double Score { get; init => field = StoreValue.Finite("prediction_calibration", "score", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$predictionId", SqliteType.Text).Value = PredictionId;
        parameters.Add("$score", SqliteType.Real).Value = Score;
    }
}
