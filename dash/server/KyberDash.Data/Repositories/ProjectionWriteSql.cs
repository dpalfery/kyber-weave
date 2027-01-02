using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>The statements that replace each kind of precomputed row and its child rows.</summary>
internal static class ProjectionWriteSql
{
    internal static void AppendSessionProjectionReplace(List<IStoreStatement> statements, StoredSessionProjection projection)
    {
        if (projection.Context is not null && projection.ContextUnmeasurableReason is not null)
        {
            throw new DashValidationException(
                StoreErrorCodes.ConstraintViolatedCode,
                "StoredSessionProjection cannot supply both Context and ContextUnmeasurableReason.");
        }

        if (projection.Schema is not null && projection.SchemaUnmeasurableReason is not null)
        {
            throw new DashValidationException(
                StoreErrorCodes.ConstraintViolatedCode,
                "StoredSessionProjection cannot supply both Schema and SchemaUnmeasurableReason.");
        }

        string sessionId = projection.SessionId;
        statements.Add(new DeleteSessionProjection { SessionId = sessionId });
        statements.Add(new InsertSessionProjection
        {
            SessionId = sessionId,
            Label = projection.Label,
            IsSubagent = projection.IsSubagent,
            SpanCount = projection.SpanCount,
            StartedAtUtc = projection.StartedAtUtc,
            EndedAtUtc = projection.EndedAtUtc,
        });

        if (projection.ParentSessionId is not null)
        {
            statements.Add(new InsertSessionProjectionParent { SessionId = sessionId, ParentSessionId = projection.ParentSessionId });
        }

        if (projection.AgentName is not null)
        {
            statements.Add(new InsertSessionProjectionAgent { SessionId = sessionId, AgentName = projection.AgentName });
        }

        if (projection.IncludedInParent)
        {
            statements.Add(new InsertSessionProjectionIncludedInParent { SessionId = sessionId });
        }

        if (projection.RequestSpanIds is not null)
        {
            for (int i = 0; i < projection.RequestSpanIds.Count; i++)
            {
                statements.Add(new InsertSessionRequest { SessionId = sessionId, Position = i, RequestSpanId = projection.RequestSpanIds[i] });
            }
        }

        if (projection.Turns is not null)
        {
            AppendSessionTurns(statements, sessionId, projection.Turns);
        }

        if (projection.Context is not null)
        {
            AppendSessionContext(statements, sessionId, projection.Context);
        }
        else if (projection.ContextUnmeasurableReason is not null)
        {
            statements.Add(new InsertSessionContextUnmeasurable { SessionId = sessionId, Reason = projection.ContextUnmeasurableReason });
        }

        if (projection.Schema is not null)
        {
            AppendSessionSchema(statements, sessionId, projection.Schema);
        }
        else if (projection.SchemaUnmeasurableReason is not null)
        {
            statements.Add(new InsertSessionSchemaUnmeasurable { SessionId = sessionId, Reason = projection.SchemaUnmeasurableReason });
        }

        foreach (string spanId in projection.TimelineSubagentSpanIds ?? [])
        {
            statements.Add(new InsertSessionTimelineSubagent { SessionId = sessionId, SpanId = spanId });
        }

        foreach (string spanId in projection.TimelineAuxiliarySpanIds ?? [])
        {
            statements.Add(new InsertSessionTimelineAuxiliary { SessionId = sessionId, SpanId = spanId });
        }
    }

    internal static void AppendSessionTurns(List<IStoreStatement> statements, string sessionId, IEnumerable<StoredSessionTurn> turns)
    {
        foreach (StoredSessionTurn turn in turns)
        {
            ArgumentNullException.ThrowIfNull(turn);
            if (!string.Equals(turn.SessionId, sessionId, StringComparison.Ordinal))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"StoredSessionTurn.SessionId '{turn.SessionId}' does not match '{sessionId}'.");
            }

            statements.Add(new InsertSessionTurn { SessionId = sessionId, Position = turn.Position, SpanId = turn.SpanId });
        }
    }

    private static void AppendSessionContext(List<IStoreStatement> statements, string sessionId, StoredSessionContext context)
    {
        statements.Add(new InsertSessionContext
        {
            SessionId = sessionId,
            ContextLimit = context.ContextLimit,
            ContextLimitSource = context.ContextLimitSource,
            ResidualTotal = context.ResidualTotal,
            FreshJumpFactor = context.FreshJumpFactor,
            AccumulationRate = context.AccumulationRate,
        });

        foreach (string bucket in context.ObservedBuckets ?? [])
        {
            statements.Add(new InsertSessionContextObservedPart { SessionId = sessionId, Bucket = bucket });
        }

        foreach (StoredSessionContextDerivedCount counter in context.DerivedCounts ?? [])
        {
            ArgumentNullException.ThrowIfNull(counter);
            statements.Add(new InsertSessionContextDerivedCount { SessionId = sessionId, Counter = counter.Counter, Count = counter.Count });
        }

        foreach (int turnIndex in context.FlaggedTurnIndexes ?? [])
        {
            statements.Add(new InsertSessionContextFlaggedTurn { SessionId = sessionId, TurnIndex = turnIndex });
        }

        foreach (StoredSessionContextTurn turn in context.Turns ?? [])
        {
            ArgumentNullException.ThrowIfNull(turn);
            AppendSessionContextTurn(statements, sessionId, turn);
        }
    }

    private static void AppendSessionContextTurn(List<IStoreStatement> statements, string sessionId, StoredSessionContextTurn turn)
    {
        int position = turn.Position;
        statements.Add(new InsertSessionContextTurn
        {
            SessionId = sessionId,
            Position = position,
            InputTokens = turn.InputTokens,
            BucketedTokens = turn.BucketedTokens,
            ResidualTokens = turn.ResidualTokens,
            ResidualAttribution = turn.ResidualAttribution,
            BuiltinToolDefinitionTokens = turn.BuiltinToolDefinitionTokens,
            FreshInput = turn.FreshInput,
        });

        SqlText.RequireMatchedPair(turn.Headroom.HasValue, turn.Pressure.HasValue, "session_context_turn_headroom", "headroom", "pressure");
        if (turn.Headroom is long headroom && turn.Pressure is double pressure)
        {
            statements.Add(new InsertSessionContextTurnHeadroom { SessionId = sessionId, Position = position, Headroom = headroom, Pressure = pressure });
        }

        if (turn.AccumulationRate is double rate)
        {
            statements.Add(new InsertSessionContextTurnAccumulation { SessionId = sessionId, Position = position, Rate = rate });
        }

        foreach (StoredTurnBucketTokens bucket in turn.Buckets ?? [])
        {
            ArgumentNullException.ThrowIfNull(bucket);
            statements.Add(new InsertSessionContextTurnBucket { SessionId = sessionId, Position = position, Bucket = bucket.Bucket, Tokens = bucket.Tokens });
        }

        foreach (StoredTurnServerDefinitionTokens server in turn.ServerDefinitions ?? [])
        {
            ArgumentNullException.ThrowIfNull(server);
            statements.Add(new InsertSessionContextTurnServerDefinitions { SessionId = sessionId, Position = position, Server = server.Server, Tokens = server.Tokens });
        }

        foreach (TokenizerLabel label in turn.Tokenizers)
        {
            ArgumentNullException.ThrowIfNull(label);
            statements.Add(new InsertSessionContextTurnTokenizer { SessionId = sessionId, Position = position, Tokenizer = label.Tokenizer, IsModelOwn = label.IsModelOwn });
        }

        SqlText.RequireMatchedPair(
            turn.StrippedBlockCount.HasValue,
            turn.StrippedTokens.HasValue,
            "session_context_turn_stripped_instructions",
            "block_count",
            "tokens");
        if (turn.StrippedBlockCount is long blockCount && turn.StrippedTokens is long strippedTokens)
        {
            statements.Add(new InsertSessionContextTurnStrippedInstructions { SessionId = sessionId, Position = position, BlockCount = blockCount, Tokens = strippedTokens });
        }

        SqlText.RequireMatchedPair(
            turn.PreviousFreshInput.HasValue,
            turn.FreshJumpFactor.HasValue,
            "session_context_turn_fresh_jump",
            "previous_fresh_input",
            "factor");
        if (turn.PreviousFreshInput is long previousFreshInput && turn.FreshJumpFactor is double factor)
        {
            statements.Add(new InsertSessionContextTurnFreshJump { SessionId = sessionId, Position = position, PreviousFreshInput = previousFreshInput, Factor = factor });
        }

        if (turn.NonResidentTokens is long nonResidentTokens)
        {
            statements.Add(new InsertSessionContextTurnNonResident { SessionId = sessionId, Position = position, Tokens = nonResidentTokens });
        }
    }

    private static void AppendSessionSchema(List<IStoreStatement> statements, string sessionId, StoredSessionSchema schema)
    {
        statements.Add(new InsertSessionSchema { SessionId = sessionId, InvocationCount = schema.InvocationCount, TurnCount = schema.TurnCount });

        foreach (StoredSchemaRankedTool tool in schema.RankedTools ?? [])
        {
            ArgumentNullException.ThrowIfNull(tool);
            statements.Add(new InsertSessionSchemaRankedTool
            {
                SessionId = sessionId,
                Position = tool.Position,
                ToolName = tool.ToolName,
                CostTokens = tool.CostTokens,
                Invoked = tool.Invoked,
            });
            if (tool.ServerName is not null)
            {
                statements.Add(new InsertSessionSchemaRankedToolServer { SessionId = sessionId, Position = tool.Position, ServerName = tool.ServerName });
            }
        }

        foreach (StoredSchemaServerTokens server in schema.Servers ?? [])
        {
            ArgumentNullException.ThrowIfNull(server);
            statements.Add(new InsertSessionSchemaServer { SessionId = sessionId, ServerName = server.ServerName, Tokens = server.Tokens });
        }

        if (schema.UnusedTokenResidencies is long unused)
        {
            statements.Add(new InsertSessionSchemaUnused { SessionId = sessionId, TokenResidencies = unused });
        }
    }

    internal static void AppendRunUpsert(List<IStoreStatement> statements, StoredRun run)
    {
        SqlText.RequireMatchedPair(run.StartedAtUtc is not null, run.EndedAtUtc is not null, "run_bounds", "started_at_utc", "ended_at_utc");

        statements.Add(new UpsertRun
        {
            RunId = run.RunId,
            HarnessId = run.HarnessId,
            GroupingBasis = run.GroupingBasis,
            GroupingRule = run.GroupingRule,
            ExecutionCount = run.ExecutionCount,
        });
        statements.Add(new DeleteRunLabel { RunId = run.RunId });
        statements.Add(new DeleteRunWorkingDirectory { RunId = run.RunId });
        statements.Add(new DeleteRunBounds { RunId = run.RunId });

        if (run.Label is not null)
        {
            statements.Add(new InsertRunLabel { RunId = run.RunId, Label = run.Label });
        }

        if (run.WorkingDirectory is not null)
        {
            statements.Add(new InsertRunWorkingDirectory { RunId = run.RunId, WorkingDirectory = run.WorkingDirectory });
        }

        if (run.StartedAtUtc is not null && run.EndedAtUtc is not null)
        {
            statements.Add(new InsertRunBounds { RunId = run.RunId, StartedAtUtc = run.StartedAtUtc, EndedAtUtc = run.EndedAtUtc });
        }
    }

    internal static void AppendExecutionReplace(List<IStoreStatement> statements, StoredExecution execution)
    {
        statements.Add(new UpsertExecution
        {
            ExecutionId = execution.ExecutionId,
            RunId = execution.RunId,
            HarnessId = execution.HarnessId,
            IsRoot = execution.IsRoot,
        });
        statements.Add(new DeleteExecutionSession { ExecutionId = execution.ExecutionId });
        statements.Add(new DeleteExecutionParent { ExecutionId = execution.ExecutionId });
        statements.Add(new DeleteExecutionAgent { ExecutionId = execution.ExecutionId });
        statements.Add(new DeleteExecutionBounds { ExecutionId = execution.ExecutionId });
    }

    internal static void AppendExecutionDetails(List<IStoreStatement> statements, StoredExecution execution)
    {
        string executionId = execution.ExecutionId;
        if (execution.SessionId is not null)
        {
            statements.Add(new InsertExecutionSession { ExecutionId = executionId, SessionId = execution.SessionId });
        }

        if (execution.ParentExecutionId is not null)
        {
            statements.Add(new InsertExecutionParent { ExecutionId = executionId, ParentExecutionId = execution.ParentExecutionId });
        }

        if (execution.AgentName is not null)
        {
            statements.Add(new InsertExecutionAgent { ExecutionId = executionId, AgentName = execution.AgentName });
        }

        SqlText.RequireMatchedPair(
            execution.StartedAtUtc is not null,
            execution.EndedAtUtc is not null,
            "execution_bounds",
            "started_at_utc",
            "ended_at_utc");
        if (execution.StartedAtUtc is not null && execution.EndedAtUtc is not null)
        {
            statements.Add(new InsertExecutionBounds { ExecutionId = executionId, StartedAtUtc = execution.StartedAtUtc, EndedAtUtc = execution.EndedAtUtc });
        }
    }

    internal static void AppendHarnessRollupReplace(List<IStoreStatement> statements, StoredHarnessRollup rollup)
    {
        statements.Add(new DeleteHarnessRollup { HarnessId = rollup.HarnessId });
        statements.Add(new InsertHarnessRollup
        {
            HarnessId = rollup.HarnessId,
            SessionCount = rollup.SessionCount,
            RunCount = rollup.RunCount,
            ExecutionCount = rollup.ExecutionCount,
            UnknownWindowSessions = rollup.UnknownWindowSessions,
            WindowSessionsTotal = rollup.WindowSessionsTotal,
        });

        foreach (StoredHarnessRollupMetric metric in rollup.Metrics ?? [])
        {
            ArgumentNullException.ThrowIfNull(metric);
            statements.Add(new InsertHarnessRollupMetric { HarnessId = rollup.HarnessId, Metric = metric.Metric, Value = metric.Value, Basis = metric.Basis });
        }
    }

    internal static void AppendFindingReplace(List<IStoreStatement> statements, StoredFinding finding)
    {
        string findingId = finding.FindingId;
        statements.Add(new DeleteFinding { FindingId = findingId });
        statements.Add(new InsertFinding
        {
            FindingId = findingId,
            DetectorId = finding.DetectorId,
            Title = finding.Title,
            Mechanism = finding.Mechanism,
            Confidence = finding.Confidence,
            Recommendation = finding.Recommendation,
            OutcomeRiskCaveat = finding.OutcomeRiskCaveat,
            RankScore = finding.RankScore,
        });

        if (finding.EstimatedWasteTokens is long waste)
        {
            statements.Add(new InsertFindingEstimatedWaste { FindingId = findingId, Tokens = waste });
        }

        if (finding.ErrorBar is not null)
        {
            statements.Add(new InsertFindingErrorBar { FindingId = findingId, Lower = finding.ErrorBar.Lower, Upper = finding.ErrorBar.Upper });
        }

        if (finding.EvidenceLinks is not null)
        {
            for (int i = 0; i < finding.EvidenceLinks.Count; i++)
            {
                FindingEvidenceLink link = finding.EvidenceLinks[i];
                ArgumentNullException.ThrowIfNull(link);
                statements.Add(new InsertFindingEvidenceLink
                {
                    FindingId = findingId,
                    Position = i,
                    SpanId = link.SpanId,
                    TurnIndex = link.TurnIndex,
                    Description = link.Description,
                });
            }
        }

        if (finding.RunId is not null)
        {
            statements.Add(new InsertFindingRun { FindingId = findingId, RunId = finding.RunId });
        }

        if (finding.SessionId is not null)
        {
            statements.Add(new InsertFindingSession { FindingId = findingId, SessionId = finding.SessionId });
        }

        if (finding.MeasurementClass is not null)
        {
            statements.Add(new InsertFindingMeasurementClass { FindingId = findingId, MeasurementClass = finding.MeasurementClass });
        }

        if (finding.ConfidenceBasis is not null)
        {
            statements.Add(new InsertFindingConfidenceBasis { FindingId = findingId, ConfidenceBasis = finding.ConfidenceBasis });
        }

        if (finding.WhatWouldRaiseIt is not null)
        {
            statements.Add(new InsertFindingWhatWouldRaiseIt { FindingId = findingId, Text = finding.WhatWouldRaiseIt });
        }

        if (finding.CompactionHazard is not null)
        {
            statements.Add(new InsertFindingCompactionHazard
            {
                FindingId = findingId,
                ContextLimit = finding.CompactionHazard.ContextLimit,
                ContextLimitSource = finding.CompactionHazard.ContextLimitSource,
            });
        }
    }

    internal static void AppendPredictionReplace(List<IStoreStatement> statements, StoredPrediction prediction)
    {
        string predictionId = prediction.PredictionId;
        statements.Add(new DeletePrediction { PredictionId = predictionId });
        statements.Add(new InsertPrediction
        {
            PredictionId = predictionId,
            FindingId = prediction.FindingId,
            RunId = prediction.RunId,
            PredictedWasteTokens = prediction.PredictedWasteTokens,
            Confidence = prediction.Confidence,
            ConfidenceTier = prediction.ConfidenceTier,
            CreatedAtUtc = prediction.CreatedAtUtc,
        });

        if (prediction.ComparisonRunId is not null)
        {
            statements.Add(new InsertPredictionComparison { PredictionId = predictionId, ComparisonRunId = prediction.ComparisonRunId });
        }

        if (prediction.ObservedDeltaTokens is long observed)
        {
            statements.Add(new InsertPredictionObservedDelta { PredictionId = predictionId, Tokens = observed });
        }

        if (prediction.CalibrationScore is double score)
        {
            statements.Add(new InsertPredictionCalibration { PredictionId = predictionId, Score = score });
        }
    }
}
