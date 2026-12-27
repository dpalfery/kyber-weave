using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>The statements that replace each kind of precomputed row and its child rows.</summary>
internal static class ProjectionWriteSql
{
    internal static void AppendSessionProjectionReplace(SqlBatch batch, StoredSessionProjection projection)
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

        string sessionId = SqlText.GuardedText("session_projection", "session_id", projection.SessionId);
        string label = SqlText.GuardedText("session_projection", "label", projection.Label);
        string started = SqlText.GuardedText("session_projection", "started_at_utc", projection.StartedAtUtc);
        string ended = SqlText.GuardedText("session_projection", "ended_at_utc", projection.EndedAtUtc);

        string deleteSessionIdParam = batch.Add(sessionId);
        batch.Append($"DELETE FROM session_projection WHERE session_id = {deleteSessionIdParam};\n");

        string insertSessionIdParam = batch.Add(sessionId);
        string labelParam = batch.Add(label);
        string isSubagentParam = batch.Add(projection.IsSubagent ? 1 : 0);
        string spanCountParam = batch.Add(projection.SpanCount);
        string startedParam = batch.Add(started);
        string endedParam = batch.Add(ended);
        batch.Append(
            $"INSERT INTO session_projection (session_id, label, is_subagent, span_count, started_at_utc, ended_at_utc) VALUES ({insertSessionIdParam}, {labelParam}, {isSubagentParam}, {spanCountParam}, {startedParam}, {endedParam});\n");

        SqlText.AppendOptionalTextChild(batch, "session_projection_parent", "session_id", sessionId, "parent_session_id", projection.ParentSessionId);
        SqlText.AppendOptionalTextChild(batch, "session_projection_agent", "session_id", sessionId, "agent_name", projection.AgentName);

        if (projection.IncludedInParent)
        {
            string includedSessionIdParam = batch.Add(sessionId);
            batch.Append($"INSERT INTO session_projection_included_in_parent (session_id) VALUES ({includedSessionIdParam});\n");
        }

        if (projection.RequestSpanIds is not null)
        {
            for (int i = 0; i < projection.RequestSpanIds.Count; i++)
            {
                string requestSpanValue = SqlText.GuardedText("session_request", "request_span_id", projection.RequestSpanIds[i]);
                string requestSessionIdParam = batch.Add(sessionId);
                string requestPositionParam = batch.Add(i);
                string requestSpanParam = batch.Add(requestSpanValue);
                batch.Append(
                    $"INSERT INTO session_request (session_id, position, request_span_id) VALUES ({requestSessionIdParam}, {requestPositionParam}, {requestSpanParam});\n");
            }
        }

        if (projection.Turns is not null)
        {
            foreach (StoredSessionTurn turn in projection.Turns)
            {
                ArgumentNullException.ThrowIfNull(turn);
                if (!string.Equals(turn.SessionId, projection.SessionId, StringComparison.Ordinal))
                {
                    throw new DashValidationException(
                        StoreErrorCodes.ConstraintViolatedCode,
                        $"StoredSessionTurn.SessionId '{turn.SessionId}' does not match '{projection.SessionId}'.");
                }

                string turnSpanId = SqlText.GuardedText("session_turn", "span_id", turn.SpanId);
                string turnSessionIdParam = batch.Add(sessionId);
                string turnPositionParam = batch.Add(turn.Position);
                string turnSpanIdParam = batch.Add(turnSpanId);
                batch.Append(
                    $"INSERT INTO session_turn (session_id, position, span_id) VALUES ({turnSessionIdParam}, {turnPositionParam}, {turnSpanIdParam});\n");
            }
        }

        if (projection.Context is not null)
        {
            AppendSessionContext(batch, sessionId, projection.Context);
        }
        else
        {
            SqlText.AppendOptionalTextChild(batch, "session_context_unmeasurable", "session_id", sessionId, "reason", projection.ContextUnmeasurableReason);
        }

        if (projection.Schema is not null)
        {
            AppendSessionSchema(batch, sessionId, projection.Schema);
        }
        else
        {
            SqlText.AppendOptionalTextChild(batch, "session_schema_unmeasurable", "session_id", sessionId, "reason", projection.SchemaUnmeasurableReason);
        }

        if (projection.TimelineSubagentSpanIds is not null)
        {
            foreach (string spanId in projection.TimelineSubagentSpanIds)
            {
                string subagentSpanValue = SqlText.GuardedText("session_timeline_subagent", "span_id", spanId);
                string subagentSessionIdParam = batch.Add(sessionId);
                string subagentSpanParam = batch.Add(subagentSpanValue);
                batch.Append($"INSERT INTO session_timeline_subagent (session_id, span_id) VALUES ({subagentSessionIdParam}, {subagentSpanParam});\n");
            }
        }

        if (projection.TimelineAuxiliarySpanIds is not null)
        {
            foreach (string spanId in projection.TimelineAuxiliarySpanIds)
            {
                string auxiliarySpanValue = SqlText.GuardedText("session_timeline_auxiliary", "span_id", spanId);
                string auxiliarySessionIdParam = batch.Add(sessionId);
                string auxiliarySpanParam = batch.Add(auxiliarySpanValue);
                batch.Append($"INSERT INTO session_timeline_auxiliary (session_id, span_id) VALUES ({auxiliarySessionIdParam}, {auxiliarySpanParam});\n");
            }
        }
    }

    private static void AppendSessionContext(SqlBatch batch, string sessionId, StoredSessionContext context)
    {
        string sourceValue = SqlText.GuardedText("session_context", "context_limit_source", context.ContextLimitSource);
        double freshJumpFactor = SqlText.RequireFiniteReal("session_context", "fresh_jump_factor", context.FreshJumpFactor);
        double accumulationRate = SqlText.RequireFiniteReal("session_context", "accumulation_rate", context.AccumulationRate);

        string contextSessionIdParam = batch.Add(sessionId);
        string contextLimitParam = batch.Add(context.ContextLimit);
        string sourceParam = batch.Add(sourceValue);
        string residualTotalParam = batch.Add(context.ResidualTotal);
        string freshJumpParam = batch.Add(freshJumpFactor);
        string accumulationParam = batch.Add(accumulationRate);
        batch.Append(
            $"INSERT INTO session_context (session_id, context_limit, context_limit_source, residual_total, fresh_jump_factor, accumulation_rate) VALUES ({contextSessionIdParam}, {contextLimitParam}, {sourceParam}, {residualTotalParam}, {freshJumpParam}, {accumulationParam});\n");

        if (context.ObservedBuckets is not null)
        {
            foreach (string bucket in context.ObservedBuckets)
            {
                string bucketValue = SqlText.GuardedText("session_context_observed_part", "bucket", bucket);
                string observedSessionIdParam = batch.Add(sessionId);
                string bucketParam = batch.Add(bucketValue);
                batch.Append($"INSERT INTO session_context_observed_part (session_id, bucket) VALUES ({observedSessionIdParam}, {bucketParam});\n");
            }
        }

        if (context.DerivedCounts is not null)
        {
            foreach (StoredSessionContextDerivedCount counter in context.DerivedCounts)
            {
                ArgumentNullException.ThrowIfNull(counter);
                string counterValue = SqlText.GuardedText("session_context_derived_count", "counter", counter.Counter);
                string countSessionIdParam = batch.Add(sessionId);
                string counterParam = batch.Add(counterValue);
                string countParam = batch.Add(counter.Count);
                batch.Append(
                    $"INSERT INTO session_context_derived_count (session_id, counter, count) VALUES ({countSessionIdParam}, {counterParam}, {countParam});\n");
            }
        }

        if (context.FlaggedTurnIndexes is not null)
        {
            foreach (int turnIndex in context.FlaggedTurnIndexes)
            {
                string flaggedSessionIdParam = batch.Add(sessionId);
                string turnIndexParam = batch.Add(turnIndex);
                batch.Append($"INSERT INTO session_context_flagged_turn (session_id, turn_index) VALUES ({flaggedSessionIdParam}, {turnIndexParam});\n");
            }
        }

        if (context.Turns is not null)
        {
            foreach (StoredSessionContextTurn turn in context.Turns)
            {
                ArgumentNullException.ThrowIfNull(turn);
                AppendSessionContextTurn(batch, sessionId, turn);
            }
        }
    }

    private static void AppendSessionContextTurn(SqlBatch batch, string sessionId, StoredSessionContextTurn turn)
    {
        string attributionValue = SqlText.GuardedText("session_context_turn", "residual_attribution", turn.ResidualAttribution);

        string turnSessionIdParam = batch.Add(sessionId);
        string turnPositionParam = batch.Add(turn.Position);
        string inputTokensParam = batch.Add(turn.InputTokens);
        string bucketedTokensParam = batch.Add(turn.BucketedTokens);
        string residualTokensParam = batch.Add(turn.ResidualTokens);
        string attributionParam = batch.Add(attributionValue);
        string builtinTokensParam = batch.Add(turn.BuiltinToolDefinitionTokens);
        string freshInputParam = batch.Add(turn.FreshInput);
        batch.Append(
            $"INSERT INTO session_context_turn (session_id, position, input_tokens, bucketed_tokens, residual_tokens, residual_attribution, builtin_tool_definition_tokens, fresh_input) " +
            $"VALUES ({turnSessionIdParam}, {turnPositionParam}, {inputTokensParam}, {bucketedTokensParam}, {residualTokensParam}, {attributionParam}, {builtinTokensParam}, {freshInputParam});\n");

        SqlText.RequireMatchedPair(turn.Headroom.HasValue, turn.Pressure.HasValue, "session_context_turn_headroom", "headroom", "pressure");
        if (turn.Headroom.HasValue && turn.Pressure.HasValue)
        {
            double pressure = SqlText.RequireFiniteReal("session_context_turn_headroom", "pressure", turn.Pressure.Value);
            string headroomSessionIdParam = batch.Add(sessionId);
            string headroomPositionParam = batch.Add(turn.Position);
            string headroomParam = batch.Add(turn.Headroom.Value);
            string pressureParam = batch.Add(pressure);
            batch.Append(
                $"INSERT INTO session_context_turn_headroom (session_id, position, headroom, pressure) VALUES ({headroomSessionIdParam}, {headroomPositionParam}, {headroomParam}, {pressureParam});\n");
        }

        if (turn.AccumulationRate.HasValue)
        {
            double rate = SqlText.RequireFiniteReal("session_context_turn_accumulation", "rate", turn.AccumulationRate.Value);
            string rateSessionIdParam = batch.Add(sessionId);
            string ratePositionParam = batch.Add(turn.Position);
            string rateParam = batch.Add(rate);
            batch.Append(
                $"INSERT INTO session_context_turn_accumulation (session_id, position, rate) VALUES ({rateSessionIdParam}, {ratePositionParam}, {rateParam});\n");
        }

        if (turn.Buckets is not null)
        {
            foreach (StoredTurnBucketTokens bucket in turn.Buckets)
            {
                ArgumentNullException.ThrowIfNull(bucket);
                string bucketValue = SqlText.GuardedText("session_context_turn_bucket", "bucket", bucket.Bucket);
                string bucketSessionIdParam = batch.Add(sessionId);
                string bucketPositionParam = batch.Add(turn.Position);
                string bucketParam = batch.Add(bucketValue);
                string bucketTokensParam = batch.Add(bucket.Tokens);
                batch.Append(
                    $"INSERT INTO session_context_turn_bucket (session_id, position, bucket, tokens) VALUES ({bucketSessionIdParam}, {bucketPositionParam}, {bucketParam}, {bucketTokensParam});\n");
            }
        }

        if (turn.ServerDefinitions is not null)
        {
            foreach (StoredTurnServerDefinitionTokens server in turn.ServerDefinitions)
            {
                ArgumentNullException.ThrowIfNull(server);
                string serverValue = SqlText.GuardedText("session_context_turn_server_definitions", "server", server.Server);
                string serverSessionIdParam = batch.Add(sessionId);
                string serverPositionParam = batch.Add(turn.Position);
                string serverParam = batch.Add(serverValue);
                string serverTokensParam = batch.Add(server.Tokens);
                batch.Append(
                    $"INSERT INTO session_context_turn_server_definitions (session_id, position, server, tokens) VALUES ({serverSessionIdParam}, {serverPositionParam}, {serverParam}, {serverTokensParam});\n");
            }
        }

        foreach (TokenizerLabel label in turn.Tokenizers)
        {
            ArgumentNullException.ThrowIfNull(label);
            string tokenizerValue = SqlText.GuardedText("session_context_turn_tokenizer", "tokenizer", label.Tokenizer);
            string tokenizerSessionIdParam = batch.Add(sessionId);
            string tokenizerPositionParam = batch.Add(turn.Position);
            string tokenizerParam = batch.Add(tokenizerValue);
            string isModelOwnParam = batch.Add(label.IsModelOwn ? 1 : 0);
            batch.Append(
                $"INSERT INTO session_context_turn_tokenizer (session_id, position, tokenizer, is_model_own) VALUES ({tokenizerSessionIdParam}, {tokenizerPositionParam}, {tokenizerParam}, {isModelOwnParam});\n");
        }

        SqlText.RequireMatchedPair(
            turn.StrippedBlockCount.HasValue,
            turn.StrippedTokens.HasValue,
            "session_context_turn_stripped_instructions",
            "block_count",
            "tokens");
        if (turn.StrippedBlockCount.HasValue && turn.StrippedTokens.HasValue)
        {
            string strippedSessionIdParam = batch.Add(sessionId);
            string strippedPositionParam = batch.Add(turn.Position);
            string blockCountParam = batch.Add(turn.StrippedBlockCount.Value);
            string strippedTokensParam = batch.Add(turn.StrippedTokens.Value);
            batch.Append(
                $"INSERT INTO session_context_turn_stripped_instructions (session_id, position, block_count, tokens) VALUES ({strippedSessionIdParam}, {strippedPositionParam}, {blockCountParam}, {strippedTokensParam});\n");
        }

        SqlText.RequireMatchedPair(
            turn.PreviousFreshInput.HasValue,
            turn.FreshJumpFactor.HasValue,
            "session_context_turn_fresh_jump",
            "previous_fresh_input",
            "factor");
        if (turn.PreviousFreshInput.HasValue && turn.FreshJumpFactor.HasValue)
        {
            double factor = SqlText.RequireFiniteReal("session_context_turn_fresh_jump", "factor", turn.FreshJumpFactor.Value);
            string jumpSessionIdParam = batch.Add(sessionId);
            string jumpPositionParam = batch.Add(turn.Position);
            string previousFreshInputParam = batch.Add(turn.PreviousFreshInput.Value);
            string factorParam = batch.Add(factor);
            batch.Append(
                $"INSERT INTO session_context_turn_fresh_jump (session_id, position, previous_fresh_input, factor) VALUES ({jumpSessionIdParam}, {jumpPositionParam}, {previousFreshInputParam}, {factorParam});\n");
        }

        if (turn.NonResidentTokens.HasValue)
        {
            string nonResidentSessionIdParam = batch.Add(sessionId);
            string nonResidentPositionParam = batch.Add(turn.Position);
            string nonResidentTokensParam = batch.Add(turn.NonResidentTokens.Value);
            batch.Append(
                $"INSERT INTO session_context_turn_non_resident (session_id, position, tokens) VALUES ({nonResidentSessionIdParam}, {nonResidentPositionParam}, {nonResidentTokensParam});\n");
        }
    }

    private static void AppendSessionSchema(SqlBatch batch, string sessionId, StoredSessionSchema schema)
    {
        string schemaSessionIdParam = batch.Add(sessionId);
        string invocationCountParam = batch.Add(schema.InvocationCount);
        string turnCountParam = batch.Add(schema.TurnCount);
        batch.Append(
            $"INSERT INTO session_schema (session_id, invocation_count, turn_count) VALUES ({schemaSessionIdParam}, {invocationCountParam}, {turnCountParam});\n");

        if (schema.RankedTools is not null)
        {
            foreach (StoredSchemaRankedTool tool in schema.RankedTools)
            {
                ArgumentNullException.ThrowIfNull(tool);
                string toolNameValue = SqlText.GuardedText("session_schema_ranked_tool", "tool_name", tool.ToolName);
                string rankedSessionIdParam = batch.Add(sessionId);
                string rankedPositionParam = batch.Add(tool.Position);
                string rankedToolNameParam = batch.Add(toolNameValue);
                string costTokensParam = batch.Add(tool.CostTokens);
                string invokedParam = batch.Add(tool.Invoked ? 1 : 0);
                batch.Append(
                    $"INSERT INTO session_schema_ranked_tool (session_id, position, tool_name, cost_tokens, invoked) VALUES ({rankedSessionIdParam}, {rankedPositionParam}, {rankedToolNameParam}, {costTokensParam}, {invokedParam});\n");

                if (tool.ServerName is not null)
                {
                    string serverValue = SqlText.GuardedText("session_schema_ranked_tool_server", "server_name", tool.ServerName);
                    string serverSessionIdParam = batch.Add(sessionId);
                    string serverPositionParam = batch.Add(tool.Position);
                    string serverParam = batch.Add(serverValue);
                    batch.Append(
                        $"INSERT INTO session_schema_ranked_tool_server (session_id, position, server_name) VALUES ({serverSessionIdParam}, {serverPositionParam}, {serverParam});\n");
                }
            }
        }

        if (schema.Servers is not null)
        {
            foreach (StoredSchemaServerTokens server in schema.Servers)
            {
                ArgumentNullException.ThrowIfNull(server);
                string serverValue = SqlText.GuardedText("session_schema_server", "server_name", server.ServerName);
                string schemaServerSessionIdParam = batch.Add(sessionId);
                string serverNameParam = batch.Add(serverValue);
                string serverTokensParam = batch.Add(server.Tokens);
                batch.Append(
                    $"INSERT INTO session_schema_server (session_id, server_name, tokens) VALUES ({schemaServerSessionIdParam}, {serverNameParam}, {serverTokensParam});\n");
            }
        }

        SqlText.AppendOptionalLongChild(batch, "session_schema_unused", "session_id", sessionId, "token_residencies", schema.UnusedTokenResidencies);
    }

    internal static void AppendRunUpsert(SqlBatch batch, StoredRun run)
    {
        SqlText.RequireMatchedPair(run.StartedAtUtc is not null, run.EndedAtUtc is not null, "run_bounds", "started_at_utc", "ended_at_utc");

        string runId = SqlText.GuardedText("run", "run_id", run.RunId);
        string harnessId = SqlText.GuardedText("run", "harness_id", run.HarnessId);
        string basis = SqlText.GuardedText("run", "grouping_basis", run.GroupingBasis);
        string rule = SqlText.GuardedText("run", "grouping_rule", run.GroupingRule);

        string insertRunIdParam = batch.Add(runId);
        string insertHarnessIdParam = batch.Add(harnessId);
        string basisParam = batch.Add(basis);
        string ruleParam = batch.Add(rule);
        string executionCountParam = batch.Add(run.ExecutionCount);
        batch.Append(
            $"INSERT INTO run (run_id, harness_id, grouping_basis, grouping_rule, execution_count) VALUES ({insertRunIdParam}, {insertHarnessIdParam}, {basisParam}, {ruleParam}, {executionCountParam}) ");
        batch.Append("ON CONFLICT(run_id) DO UPDATE SET harness_id = excluded.harness_id, grouping_basis = excluded.grouping_basis, grouping_rule = excluded.grouping_rule, execution_count = excluded.execution_count;\n");

        string deleteLabelRunIdParam = batch.Add(runId);
        batch.Append($"DELETE FROM run_label WHERE run_id = {deleteLabelRunIdParam};\n");
        string deleteWorkingDirectoryRunIdParam = batch.Add(runId);
        batch.Append($"DELETE FROM run_working_directory WHERE run_id = {deleteWorkingDirectoryRunIdParam};\n");
        string deleteBoundsRunIdParam = batch.Add(runId);
        batch.Append($"DELETE FROM run_bounds WHERE run_id = {deleteBoundsRunIdParam};\n");

        SqlText.AppendOptionalTextChild(batch, "run_label", "run_id", runId, "label", run.Label);
        SqlText.AppendOptionalTextChild(batch, "run_working_directory", "run_id", runId, "working_directory", run.WorkingDirectory);

        if (run.StartedAtUtc is not null && run.EndedAtUtc is not null)
        {
            string started = SqlText.GuardedText("run_bounds", "started_at_utc", run.StartedAtUtc);
            string ended = SqlText.GuardedText("run_bounds", "ended_at_utc", run.EndedAtUtc);
            string boundsRunIdParam = batch.Add(runId);
            string startedParam = batch.Add(started);
            string endedParam = batch.Add(ended);
            batch.Append($"INSERT INTO run_bounds (run_id, started_at_utc, ended_at_utc) VALUES ({boundsRunIdParam}, {startedParam}, {endedParam});\n");
        }
    }

    internal static void AppendHarnessRollupReplace(SqlBatch batch, StoredHarnessRollup rollup)
    {
        string harnessId = SqlText.GuardedText("harness_rollup", "harness_id", rollup.HarnessId);

        string deleteHarnessIdParam = batch.Add(harnessId);
        batch.Append($"DELETE FROM harness_rollup WHERE harness_id = {deleteHarnessIdParam};\n");

        string insertHarnessIdParam = batch.Add(harnessId);
        string sessionCountParam = batch.Add(rollup.SessionCount);
        string runCountParam = batch.Add(rollup.RunCount);
        string executionCountParam = batch.Add(rollup.ExecutionCount);
        string unknownWindowSessionsParam = batch.Add(rollup.UnknownWindowSessions);
        string windowSessionsTotalParam = batch.Add(rollup.WindowSessionsTotal);
        batch.Append(
            $"INSERT INTO harness_rollup (harness_id, session_count, run_count, execution_count, unknown_window_sessions, window_sessions_total) " +
            $"VALUES ({insertHarnessIdParam}, {sessionCountParam}, {runCountParam}, {executionCountParam}, {unknownWindowSessionsParam}, {windowSessionsTotalParam});\n");

        if (rollup.Metrics is not null)
        {
            foreach (StoredHarnessRollupMetric metric in rollup.Metrics)
            {
                ArgumentNullException.ThrowIfNull(metric);
                string metricValue = SqlText.GuardedText("harness_rollup_metric", "metric", metric.Metric);
                double value = SqlText.RequireFiniteReal("harness_rollup_metric", "value", metric.Value);
                string basisValue = SqlText.GuardedText("harness_rollup_metric", "basis", metric.Basis);
                string metricHarnessIdParam = batch.Add(harnessId);
                string metricParam = batch.Add(metricValue);
                string valueParam = batch.Add(value);
                string basisParam = batch.Add(basisValue);
                batch.Append(
                    $"INSERT INTO harness_rollup_metric (harness_id, metric, value, basis) VALUES ({metricHarnessIdParam}, {metricParam}, {valueParam}, {basisParam});\n");
            }
        }
    }

    internal static void AppendFindingReplace(SqlBatch batch, StoredFinding finding)
    {
        string findingId = SqlText.GuardedText("finding", "finding_id", finding.FindingId);
        string detectorId = SqlText.GuardedText("finding", "detector_id", finding.DetectorId);
        string title = SqlText.GuardedText("finding", "title", finding.Title);
        string mechanism = SqlText.GuardedText("finding", "mechanism", finding.Mechanism);
        string confidence = SqlText.GuardedText("finding", "confidence", finding.Confidence);
        string recommendation = SqlText.GuardedText("finding", "recommendation", finding.Recommendation);
        string caveat = SqlText.GuardedText("finding", "outcome_risk_caveat", finding.OutcomeRiskCaveat);
        double rankScore = SqlText.RequireFiniteReal("finding", "rank_score", finding.RankScore);

        string deleteFindingIdParam = batch.Add(findingId);
        batch.Append($"DELETE FROM finding WHERE finding_id = {deleteFindingIdParam};\n");

        string insertFindingIdParam = batch.Add(findingId);
        string detectorIdParam = batch.Add(detectorId);
        string titleParam = batch.Add(title);
        string mechanismParam = batch.Add(mechanism);
        string confidenceParam = batch.Add(confidence);
        string recommendationParam = batch.Add(recommendation);
        string caveatParam = batch.Add(caveat);
        string rankScoreParam = batch.Add(rankScore);
        batch.Append(
            $"INSERT INTO finding (finding_id, detector_id, title, mechanism, confidence, recommendation, outcome_risk_caveat, rank_score) " +
            $"VALUES ({insertFindingIdParam}, {detectorIdParam}, {titleParam}, {mechanismParam}, {confidenceParam}, {recommendationParam}, {caveatParam}, {rankScoreParam});\n");

        SqlText.AppendOptionalLongChild(batch, "finding_estimated_waste", "finding_id", findingId, "tokens", finding.EstimatedWasteTokens);

        if (finding.ErrorBar is not null)
        {
            double lower = SqlText.RequireFiniteReal("finding_error_bar", "lower", finding.ErrorBar.Lower);
            double upper = SqlText.RequireFiniteReal("finding_error_bar", "upper", finding.ErrorBar.Upper);
            string errorBarFindingIdParam = batch.Add(findingId);
            string lowerParam = batch.Add(lower);
            string upperParam = batch.Add(upper);
            batch.Append($"INSERT INTO finding_error_bar (finding_id, lower, upper) VALUES ({errorBarFindingIdParam}, {lowerParam}, {upperParam});\n");
        }

        if (finding.EvidenceLinks is not null)
        {
            for (int i = 0; i < finding.EvidenceLinks.Count; i++)
            {
                FindingEvidenceLink link = finding.EvidenceLinks[i];
                ArgumentNullException.ThrowIfNull(link);
                string spanIdValue = SqlText.GuardedText("finding_evidence_link", "span_id", link.SpanId);
                string descriptionValue = SqlText.GuardedText("finding_evidence_link", "description", link.Description);
                string linkFindingIdParam = batch.Add(findingId);
                string positionParam = batch.Add(i);
                string spanIdParam = batch.Add(spanIdValue);
                string turnIndexParam = batch.Add(link.TurnIndex);
                string descriptionParam = batch.Add(descriptionValue);
                batch.Append(
                    $"INSERT INTO finding_evidence_link (finding_id, position, span_id, turn_index, description) VALUES ({linkFindingIdParam}, {positionParam}, {spanIdParam}, {turnIndexParam}, {descriptionParam});\n");
            }
        }

        SqlText.AppendOptionalTextChild(batch, "finding_run", "finding_id", findingId, "run_id", finding.RunId);
        SqlText.AppendOptionalTextChild(batch, "finding_session", "finding_id", findingId, "session_id", finding.SessionId);
        SqlText.AppendOptionalTextChild(batch, "finding_measurement_class", "finding_id", findingId, "measurement_class", finding.MeasurementClass);
        SqlText.AppendOptionalTextChild(batch, "finding_confidence_basis", "finding_id", findingId, "confidence_basis", finding.ConfidenceBasis);
        SqlText.AppendOptionalTextChild(batch, "finding_what_would_raise_it", "finding_id", findingId, "text", finding.WhatWouldRaiseIt);

        if (finding.CompactionHazard is not null)
        {
            string sourceValue = SqlText.GuardedText("finding_compaction_hazard", "context_limit_source", finding.CompactionHazard.ContextLimitSource);
            string hazardFindingIdParam = batch.Add(findingId);
            string contextLimitParam = batch.Add(finding.CompactionHazard.ContextLimit);
            string sourceParam = batch.Add(sourceValue);
            batch.Append(
                $"INSERT INTO finding_compaction_hazard (finding_id, context_limit, context_limit_source) VALUES ({hazardFindingIdParam}, {contextLimitParam}, {sourceParam});\n");
        }
    }

    internal static void AppendPredictionReplace(SqlBatch batch, StoredPrediction prediction)
    {
        string predictionId = SqlText.GuardedText("prediction", "prediction_id", prediction.PredictionId);
        string findingId = SqlText.GuardedText("prediction", "finding_id", prediction.FindingId);
        string runId = SqlText.GuardedText("prediction", "run_id", prediction.RunId);
        double confidence = SqlText.RequireFiniteReal("prediction", "confidence", prediction.Confidence);
        string tier = SqlText.GuardedText("prediction", "confidence_tier", prediction.ConfidenceTier);
        string created = SqlText.GuardedText("prediction", "created_at_utc", prediction.CreatedAtUtc);

        string deletePredictionIdParam = batch.Add(predictionId);
        batch.Append($"DELETE FROM prediction WHERE prediction_id = {deletePredictionIdParam};\n");

        string insertPredictionIdParam = batch.Add(predictionId);
        string findingIdParam = batch.Add(findingId);
        string runIdParam = batch.Add(runId);
        string predictedWasteTokensParam = batch.Add(prediction.PredictedWasteTokens);
        string confidenceParam = batch.Add(confidence);
        string tierParam = batch.Add(tier);
        string createdParam = batch.Add(created);
        batch.Append(
            $"INSERT INTO prediction (prediction_id, finding_id, run_id, predicted_waste_tokens, confidence, confidence_tier, created_at_utc) " +
            $"VALUES ({insertPredictionIdParam}, {findingIdParam}, {runIdParam}, {predictedWasteTokensParam}, {confidenceParam}, {tierParam}, {createdParam});\n");

        SqlText.AppendOptionalTextChild(batch, "prediction_comparison", "prediction_id", predictionId, "comparison_run_id", prediction.ComparisonRunId);
        SqlText.AppendOptionalLongChild(batch, "prediction_observed_delta", "prediction_id", predictionId, "tokens", prediction.ObservedDeltaTokens);

        if (prediction.CalibrationScore.HasValue)
        {
            double score = SqlText.RequireFiniteReal("prediction_calibration", "score", prediction.CalibrationScore.Value);
            string calibrationPredictionIdParam = batch.Add(predictionId);
            string scoreParam = batch.Add(score);
            batch.Append($"INSERT INTO prediction_calibration (prediction_id, score) VALUES ({calibrationPredictionIdParam}, {scoreParam});\n");
        }
    }
}
