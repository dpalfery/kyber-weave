---
id: dash/field-register
title: Field register — native reader properties and relational schema dispositions
doc-type: reference
status: current
component: KyberDash
owner: dpalfery
last-reviewed: 2027-01-02
keywords:
  - field register
  - native reader
  - relational schema
  - zcode
---

# Field register — native reader properties and relational schema dispositions

This register maps every C# property on KyberDash's native transcript reader types, OTLP wire-ingest types, and hook mapper types to its target column in the normalized relational schema (`RelationalSchemaCatalog`) or documents why it is `dropped`.

`FieldRegisterTests` reflects each harness's native types against the sections below and fails if any property is undocumented, duplicated, stale, mapped to a non-existent catalog column, or `dropped` without a reason. For collector DTO invariants and field-level extraction rules, see `CollectedTypes` and `DefinedFieldList`; for retired v24 table dispositions, see `LegacyTableReplacementMap`; for live collection status and runtime gates, see [Telemetry inventory](telemetry-inventory.md).

An OTLP `llm.invoke` span or log that sent no token counters stores no `record_token_count` rows. File-refresh span mappers write a row only for a class that mapper parsed; a present but malformed key, or an alias the mapper does not read, is not a measurement. A reported zero stores a row with count `0`. An omitted sibling class stays omitted. A negative counter is an `ingest_problem` and writes no record. The live JSON and protobuf trace decoders reject a span that lacks `startTimeUnixNano` or `endTimeUnixNano` before mapping. A timestamp that cannot be parsed, or that is `0`, is unusable; the batch mapper then also accepts a positive `StartTimeUnixNano`. A span without a usable start records `OTLP_SPAN_INVALID_TIMESTAMP` and writes no record. A duration that is missing, non-finite, negative or ends past the last calendar date writes no `record_reported_duration` row; the timeline API then serializes `durationMs` as null.

## claude-code

Claude Code ingests from two paths: the local JSONL transcript path (`ClaudeTranscriptMapper` mapping `ClaudeTranscriptLine`, `ClaudeTranscriptMessage`, `ClaudeTranscriptUsage`, and `ClaudeTranscriptContentBlock` directly to `CollectedBatch`, alongside legacy `TranscriptReaderRepository.ReadClaudeTurns` / `ReadClaudeEnvelopes` producing `ClaudeTurnGroup`, `ClaudeUsageLine`, `SourceRecordEnvelope`, `ParsedProviderCall`, `ReaderTurn`, and `ContentPart`) and the OTLP collector/adapter (`ClaudeCodeAdapter` and `ClaudeSpanMapper` via `OtlpSpanNative` over `OtlpSpan`, `OtlpLog`, `OtlpMetric`, and `RawSpan`).

In `ClaudeTranscriptMapper` (parser contract version `"3"` via `HarnessSourceRegistry.ClaudeTranscriptV3ParserContractVersion`), each JSONL line maps to `CollectedSession`, `CollectedRecord` (`llm.invoke` parent turns and paired `tool.invoke` child spans), `CollectedContentPart`, `CollectedToolCall`, and `CollectedRecordSignals`:

- `ClaudeTranscriptLine`: `SessionId` maps to `session.native_session_id` / `record_session_link.session_key` (falling back to transcript file stem), and `IsSidechain` (`isSidechain`), `AgentId` (`agentId`) and nested `subagents/agent-*.jsonl` paths feed `ResolveSessionId`: normal turns use `line.SessionId` (falling back to transcript file stem), while sidechain/subagent records isolate to `${parentSessionId}#agent-{bareId}` (resolving `parentSessionId` from `line.SessionId` or the directory immediately above `subagents/`, and stripping any leading `agent-` from `AgentId` or filename stem). `CanonSessionProjectorEngine.BuildStoredSessionProjection` splits `#agent-` keys into `IsSubagent = true` and `ParentSessionId` while excluding subagent turns from parent context. `Subtype` (`subtype == "compact_boundary"` on `type == "system"`) and `IsCompactSummary` (`isCompactSummary == true`) mark compaction transitions that fold onto the next kept `llm.invoke` turn via `CollectedRecord.AgentInstanceId = "claude:compact_boundary"` (persisted in `record_agent_instance.agent_instance_id` with no schema change, hydrated by `CanonRecordHydration.Hydrate` onto `CanonicalRecord.Raw["claude.compact_boundary"]` without emitting synthetic `ContentPart` text so cumulative prompt reconstruction resets at compaction). `SessionTitle` (`customTitle` / `aiTitle`, trimmed to 200 chars) maps to `session_title.title`; `Timestamp` maps to `record.started_at_utc` (or `record_end.ended_at_utc` when pairing `tool_result` timestamps); `RequestId` (`requestId`) maps to `record_request_id.request_id`, the provider request id the OTLP `request_id` joins to (schema 27; with the `Anthropic` `message.id` stored as `record_response_id.response_id` it is what the projector's twin join reads); `TerminationReason` (`terminationReason`, `stop_reason`, or `exit`/`result`) and `ExitCode` (`exitCode`, `exit_code`, `code`) map to `record.status`; `AttributionMcpServer` maps to `content_part_server.server_name`; `ListedSkills` (a `skill_listing` attachment's `names`, or the names of its `- name: description` content lines) maps to `record_skill_listing.skill_name` on the turn record the attachment precedes, with the listing text dropped; `RequestShapeHash` (`shapeHash` on `api-request` and `api-request-shape` lines) picks the request shape a turn advertised, and `RequestShapeTools` (`shape.tools`, one `ClaudeTranscriptToolSchema` per tool: `Name` to `tool_definition.tool_name` with `mcp__<server>__<tool>` to `tool_definition_server.server_name`, and `SchemaText` measured into `tool_definition.schema_tokens` and `tool_definition_tokenizer` and then dropped, being a JSON document) maps to the `tool_definition` rows of every turn whose request names that shape; `RecordType` outside `exit`/`result`/`attachment`/`api-request`/`api-request-shape` and malformed/non-object JSONL lines are dropped after grouping.
- `ClaudeTranscriptMessage`: `Id` seeds deterministic `record.span_id` (`synth:claude-code:<sessionId>:<id>`, or SHA-256 fallback digest when absent). In `MergeClaudeGroups` / `IsMatchingClaudeUsage`, streamed assistant entries sharing the same non-empty `message.id` within a session coalesce across advancing usage counters — retaining the earliest deterministic `RecordId` (preserving `record.span_id` uniqueness), accumulating ordered content blocks, keeping the non-empty `Model`, and taking the latest `Usage` snapshot; entries without `message.id` fall back to equal-usage 60 s merging and usage-less tail lines fold into the preceding turn of the same session. `Role` maps to `content_part_role.role_name` and gates `CanonFindings.DetectUserCorrection` (`record_correction` / `record_correction_rule`); `Model` maps to `record_model.model_id` (omitted when absent); `ScalarContent` (including numeric and boolean values in text slots) maps through `ToolContentMeasurer` to `content_part_text.part_text` or `content_part_withheld`; `Blocks` unpacks `text`, `thinking`, `tool_use`, and `tool_result` entries (unknown block types are dropped).
- `ClaudeTranscriptUsage`: `InputTokens`, `OutputTokens`, `CacheReadInputTokens`, `CacheCreationInputTokens`, and `ReasoningTokens` map conditionally (absent JSON keys emit no `record_token_count` row) to `token_class` values `input`, `output`, `cache_read`, `cache_write`, and `reasoning` plus `record_reported_total` (`input` sum and `output`).
- `ClaudeTranscriptContentBlock`: `text` and `thinking` map to `content_part` (`conversation_history`, withholding JSON objects/arrays and nested JSON strings while preserving prose with JSON fragments and numeric/boolean scalars). `tool_use` emits both a `conversation_history` `CollectedContentPart` (`<toolName>` or `<toolName> <rawInputText>`, measured via `ToolContentMeasurer`) and a child `tool.invoke` span (`tool_call.call_id`, `tool_call.tool_name`, `mcp__<server>__<tool>` -> `tool_call_mcp`, and `RawInputText` measured with 64 KiB cap and SHA-256 fingerprint), and a `Skill` call's `input.skill` maps to `record_skill_invocation.skill_name` on the turn record, as does a `<command-name>/name</command-name>` slash command naming a skill the transcript listed. For non-document plain text exceeding `MaxToolResultBytes` (64 KiB), `AppendMeasuredContentParts` splits cleanly on intact `<system-reminder>...</system-reminder>` boundaries (`ComputeSystemReminderSafeCut` backs up before any unclosed tag) into a `PlainText` prefix (recording `content_part_truncation.original_utf8_bytes`) plus one `Withheld` (`CollectedWithheldText`) continuation part measuring **only the unretained remainder tail** via `ToolContentMeasurer.Measure` (never double-counting the retained 64 KiB prefix). `tool_result` pairs across turns by `ToolUseId`, maps `ResultContentText` through `ToolContentMeasurer` onto `tool_call_result_*` (without fingerprint) and `content_part` (`tool_result_content`), and maps `IsError` / `ExitCode` / `ErrorCode` onto `tool_call_outcome`, `tool_call_error`, `tool_call_error_code`, and `tool_call_exit_code`; image and document blocks inside a result are dropped rather than kept as their JSON; `InputIsString` is a transient serialization discriminator dropped after hashing.
- Read-side context projection (`CanonSessionProjectorEngine.BuildClaudeContextTurns` & `KyberBridgeEngine.BuildContextPayload`): reconstructs cumulative multi-turn Claude prompt buckets (`system_prompt`, `instruction_context`, `conversation_history`, `tool_result_content`) in a linear `O(T)` pass over pre-counted summary `ContextPart`s (`Derived = true`, `Text = string.Empty`), excluding Turn `k`'s own assistant output and thinking from Turn `k`'s input buckets and resetting on `claude.compact_boundary`. Claude JSONL transcripts record no `system_prompt`, and `CanonSynth.MeasurabilityFor("claude")` still declares `tool_definitions` unmeasured for the family when no schema exists, so `/charts` (`KyberBridgeEngine.AddTranscriptOmissionTelemetry`) emits `missingBuckets` and `residualReasons` for `system_prompt` and — only when `projection.Schema` is `null` and `tool_definitions` is absent from `observedBuckets` — for `tool_definitions`, explaining why those omitted buckets remain in `residual`.

For OTLP span mapping into static collector DTOs, `OtlpSpanNative` extracts canonical `gen_ai.*`, `claude.*`, and `claude_code.*` attributes from `OtlpSpan` (model, session, cache-exclusive token usage, cost, content parts, tool calls, and `invoke_agent` invocations), and `ClaudeSpanMapper` maps model (`llm.invoke`), tool (`tool.invoke`), and agent (`agent.invoke`) spans with `client`/`internal` kinds into `CollectedRecord` DTOs while measuring tool inputs/results and content parts via `ToolContentMeasurer`. A counter-less Claude `llm.invoke` span stores no token rows. The live receiver writes that span through `CanonIngestPipeline` and `ClaudeCodeAdapter`, not through `ClaudeSpanMapper`.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `ClaudeTurnGroup` | `SessionId` | mapped | `session.native_session_id`, `record_session_link.session_key`, `record_provenance_native_session.native_session_id` | Falls back to transcript file stem when absent. |
| `ClaudeTurnGroup` | `NativeRecordId` | mapped | `record_provenance_native_record.native_record_id`, `record.span_id` | Seeds deterministic record identity (`synth:<session>:<nativeRecordId>`). |
| `ClaudeTurnGroup` | `Timestamp` | mapped | `record.started_at_utc` | ISO-8601 UTC timestamp (`1970-01-01T00:00:00.000Z` fallback when absent). |
| `ClaudeTurnGroup` | `Model` | mapped | `record_model.model_id` | Extracted from assistant message metadata (`unknown` fallback). |
| `ClaudeTurnGroup` | `InputTokens` | mapped | `record_token_count.token_count` | Exclusive input tokens (`token_class = input`). |
| `ClaudeTurnGroup` | `OutputTokens` | mapped | `record_token_count.token_count` | Output tokens (`token_class = output`). |
| `ClaudeTurnGroup` | `CacheReadTokens` | mapped | `record_token_count.token_count` | Cache-read tokens (`token_class = cache_read`). |
| `ClaudeTurnGroup` | `CacheCreationTokens` | mapped | `record_token_count.token_count` | Cache-write tokens (`token_class = cache_write`). |
| `ClaudeTurnGroup` | `Turn` | mapped | nested: ReaderTurn | Carries extracted parts, tool calls, tool results, and turn signals. |
| `ClaudeTurnGroup` | `SessionTitle` | mapped | `session_title.title` | Populated from `customTitle` or `aiTitle` JSONL entries. |
| `ClaudeUsageLine` | `MessageId` | mapped | `record_provenance_native_record.native_record_id` | Propagated to `ClaudeTurnGroup.NativeRecordId`. |
| `ClaudeUsageLine` | `SessionId` | mapped | `session.native_session_id`, `record_session_link.session_key` | Propagated to `ClaudeTurnGroup.SessionId`. |
| `ClaudeUsageLine` | `Model` | mapped | `record_model.model_id` | Propagated to `ClaudeTurnGroup.Model`. |
| `ClaudeUsageLine` | `InputTokens` | mapped | `record_token_count.token_count` | Propagated to `ClaudeTurnGroup.InputTokens` (`token_class = input`). |
| `ClaudeUsageLine` | `OutputTokens` | mapped | `record_token_count.token_count` | Propagated to `ClaudeTurnGroup.OutputTokens` (`token_class = output`). |
| `ClaudeUsageLine` | `CacheReadTokens` | mapped | `record_token_count.token_count` | Propagated to `ClaudeTurnGroup.CacheReadTokens` (`token_class = cache_read`). |
| `ClaudeUsageLine` | `CacheCreationTokens` | mapped | `record_token_count.token_count` | Propagated to `ClaudeTurnGroup.CacheCreationTokens` (`token_class = cache_write`). |
| `ClaudeUsageLine` | `Timestamp` | mapped | `record.started_at_utc` | Propagated to `ClaudeTurnGroup.Timestamp`. |
| `SourceRecordEnvelope` | `HarnessId` | mapped | `harness.harness_id`, `source.harness_id`, `record.harness_id`, `session.harness_id`, `record_provenance.harness_id` | Canonical harness identifier (`claude-code`). |
| `SourceRecordEnvelope` | `SourceKey` | mapped | `source.locator`, `source_checkpoint.source_key`, `record_provenance.source_key` | Transcript file path or unit key. |
| `SourceRecordEnvelope` | `NativeSessionId` | mapped | `session.native_session_id`, `record_provenance_native_session.native_session_id` | Native harness session id. |
| `SourceRecordEnvelope` | `NativeRecordId` | mapped | `record_provenance_native_record.native_record_id` | Native message id within the transcript. |
| `SourceRecordEnvelope` | `SourceRevision` | mapped | `source_checkpoint.revision_token`, `record_provenance.source_revision` | File mtime/size revision fingerprint. |
| `SourceRecordEnvelope` | `Format` | mapped | `source_checkpoint.format` | Parser format identifier (`claude-jsonl`). |
| `SourceRecordEnvelope` | `ParserId` | mapped | `source_checkpoint.parser_id` | Reader identifier (`claude-transcript-reader`). |
| `SourceRecordEnvelope` | `ParserContractVersion` | mapped | `source_checkpoint.parser_contract_version`, `record_provenance.parser_version` | Contract version governing checkpoint invalidation (`"3"` for `claude-code` via `ClaudeTranscriptV3ParserContractVersion`). |
| `SourceRecordEnvelope` | `ImportedAt` | mapped | `record_provenance.imported_at_utc` | UTC import timestamp. |
| `SourceRecordEnvelope` | `LocationToken` | mapped | `record_provenance.location_token` | Optional offset locator inside the transcript unit. |
| `SourceRecordEnvelope` | `Call` | mapped | nested: ParsedProviderCall | Carries model usage, timing, and call-level metadata. |
| `SourceRecordEnvelope` | `ReaderTurn` | mapped | nested: ReaderTurn | Carries transcript parts, tool calls, tool results, and turn signals. |
| `SourceRecordProvenance` | `HarnessId` | mapped | `record_provenance.harness_id` | Attributed harness identifier. |
| `SourceRecordProvenance` | `SourceKey` | mapped | `record_provenance.source_key` | Source unit locator. |
| `SourceRecordProvenance` | `NativeSessionId` | mapped | `record_provenance_native_session.native_session_id` | Native session identifier when present. |
| `SourceRecordProvenance` | `NativeRecordId` | mapped | `record_provenance_native_record.native_record_id` | Native record identifier or fallback digest. |
| `SourceRecordProvenance` | `RecordDigest` | dropped | — | Fallback SHA-256 digest folds directly into `record.span_id` (`synth:<hash>`) when `NativeRecordId` is absent rather than occupying a separate provenance column. |
| `SourceRecordProvenance` | `SourceRevision` | mapped | `record_provenance.source_revision` | Revision fingerprint of the native file. |
| `SourceRecordProvenance` | `ParserContractVersion` | mapped | `record_provenance.parser_version` | Parser contract version stored on provenance. |
| `SourceRecordProvenance` | `ImportedAt` | mapped | `record_provenance.imported_at_utc` | UTC timestamp when imported. |
| `SourceRecordProvenance` | `LocationToken` | mapped | `record_provenance.location_token` | Byte/line offset inside source unit. |
| `SourceRecordProvenance` | `Format` | mapped | `source_checkpoint.format` | Source format recorded at checkpoint level rather than per-record provenance. |
| `SourceRecordProvenance` | `ParserId` | mapped | `source_checkpoint.parser_id` | Parser id recorded at checkpoint level rather than per-record provenance. |
| `ParsedProviderCall` | `Timestamp` | mapped | `record.started_at_utc` | Model call start timestamp. |
| `ParsedProviderCall` | `Provider` | mapped | `record.harness_id` | Normalized via `CanonSynth.HarnessIdFor` when `Envelope.HarnessId` is absent. |
| `ParsedProviderCall` | `Model` | mapped | `record_model.model_id` | Reported model identifier. |
| `ParsedProviderCall` | `InputTokens` | mapped | `record_token_count.token_count` | Exclusive input token count (`token_class = input`). |
| `ParsedProviderCall` | `OutputTokens` | mapped | `record_token_count.token_count` | Output token count (`token_class = output`). |
| `ParsedProviderCall` | `CacheReadInputTokens` | mapped | `record_token_count.token_count` | Authoritative cache-read count (`token_class = cache_read`). |
| `ParsedProviderCall` | `CacheCreationInputTokens` | mapped | `record_token_count.token_count` | Cache-creation count (`token_class = cache_write`). |
| `ParsedProviderCall` | `CachedInputTokens` | mapped | `record_token_count.token_count` | Legacy cache-read fallback (`token_class = cache_read`) used only when `CacheReadInputTokens` is zero. |
| `ParsedProviderCall` | `ReasoningTokens` | mapped | `record_token_count.token_count` | Reasoning token count (`token_class = reasoning`). |
| `ParsedProviderCall` | `CostUsd` | mapped | `record_reported_cost.amount` | Persisted only when harness-reported (`USD` currency); table-calculated costs (from published rates) are computed at read/projection time. |
| `ParsedProviderCall` | `CostIsCalculated` | dropped | — | Published-rate status is derived from rate-table lookup vs. presence of a `record_reported_cost` row rather than persisted on `record`. |
| `ParsedProviderCall` | `CostHarnessReported` | dropped | — | Provenance flag gating `record_reported_cost` insertion; absence of a `record_reported_cost` row represents un-reported cost. |
| `ParsedProviderCall` | `SessionId` | mapped | `session.native_session_id`, `record_session_link.session_key` | Session correlation key. |
| `ParsedProviderCall` | `DeduplicationKey` | dropped | — | Transient upstream dedup string superseded by deterministic `record.span_id` and `record_provenance` keys. |
| `ParsedProviderCall` | `TurnId` | mapped | `record_provenance_native_record.native_record_id`, `record.span_id` | Native turn identifier used for span identity and deduplication. |
| `ParsedProviderCall` | `RecordIdentity` | mapped | `record_provenance_native_record.native_record_id`, `record.span_id` | Explicit native record identity overriding `TurnId` when supplied. |
| `ParsedProviderCall` | `Initiator` | dropped | — | Compaction/shutdown rollup tag evaluated during synthesis to determine output measurability; not stored as a relational column. |
| `ParsedProviderCall` | `ActiveDurationMs` | mapped | `record_reported_duration.duration_ms` | Reported active turn duration in milliseconds. |
| `ParsedProviderCall` | `SessionTitle` | mapped | `session_title.title` | Session title extracted from transcript metadata. |
| `ParsedProviderCall` | `Tools` | dropped | — | Legacy un-structured tool-name list (`raw["tools"]`); structured invocations map through `ReaderTurn.ToolCalls` into `tool_call`. |
| `ParsedProviderCall` | `BashCommands` | dropped | — | Legacy raw bash command summary (`raw["bashCommands"]`); superseded by structured `ReaderToolCall` inputs in `tool_call_input_*`. |
| `ParsedProviderCall` | `ToolSequence` | dropped | — | Legacy ordered tool-name array (`raw["toolSequence"]`); call ordering is derived from `record.started_at_utc` across child `tool_call` rows. |
| `ParsedProviderCall` | `WebSearchRequests` | dropped | — | Legacy provider counter (`raw["webSearchRequests"]`) with no normalized column; web search invocations are persisted as `tool_call` spans. |
| `ParsedProviderCall` | `Skills` | mapped | `record_skill_invocation.skill_name` | Invoked skill identifiers. |
| `ParsedProviderCall` | `SkillsListed` | dropped | — | The legacy reader's skill listing (`kyber.skills.listed`) is not stored from this path; the Claude transcript mapper stores listed names in `record_skill_listing` instead. |
| `ListedSkillsPayload` | `IsInitial` | dropped | — | Skill catalog listing metadata (`kyber.skills.listed`) is omitted from `RelationalSchemaCatalog`. |
| `ListedSkillsPayload` | `Skills` | dropped | — | Uninvoked skill catalog entries (`kyber.skills.listed`) are omitted from `RelationalSchemaCatalog`. |
| `ListedSkillItem` | `Name` | dropped | — | Skill catalog item name (`kyber.skills.listed`) is omitted from `RelationalSchemaCatalog`; invoked skills map via `ParsedProviderCall.Skills`. |
| `ListedSkillItem` | `Description` | dropped | — | Skill catalog description (`kyber.skills.listed`) is omitted from `RelationalSchemaCatalog`. |
| `ReaderTurn` | `Parts` | mapped | nested: ContentPart | Ordered turn content parts (`content_part.*`). |
| `ReaderTurn` | `SessionId` | mapped | `session.native_session_id`, `record_session_link.session_key` | Session identifier discovered on turn lines. |
| `ReaderTurn` | `ContextWindow` | dropped | — | Claude Code transcripts and telemetry name no context size, so the reader never sets one and nothing is stored for this harness. A size another tool reports is stored per turn (`record_reported_context_window`, see the Codex, Cursor and Copilot VS Code rows). |
| `ReaderTurn` | `DeclaredContextWindow` | mapped | `record_declared_context_window.declared_context_window` | Explicit harness-declared context limit. |
| `ReaderTurn` | `TerminationReason` | mapped | `record.status` | Normalized into `record.status` (`ok`, `error`, `unset`, `unspecified`). |
| `ReaderTurn` | `ExitCode` | mapped | `record.status` | Non-zero turn exit code maps `record.status` to `error`. |
| `ReaderTurn` | `IsCorrection` | mapped | `record_correction.span_id` | Emits a `record_correction` presence row when true. |
| `ReaderTurn` | `CorrectionRule` | mapped | `record_correction_rule.correction_rule` | Identifier of the matched user-correction rule. |
| `ReaderTurn` | `NativeRecordId` | mapped | `record_provenance_native_record.native_record_id` | Native message identifier. |
| `ReaderTurn` | `Timestamp` | mapped | `record.started_at_utc` | Turn UTC timestamp when present. |
| `ReaderTurn` | `ToolCalls` | mapped | nested: ReaderToolCall | Child `tool.invoke` call records. |
| `ReaderTurn` | `ToolResults` | mapped | nested: ReaderToolResult | Tool execution outcomes and result metrics paired to `ToolCalls`. |
| `ReaderTurn` | `ToolsOffered` | dropped | — | Bare offered tool name strings lack schema token counts and MCP server attribution required by `tool_definition`. |
| `ReaderToolCall` | `Id` | mapped | `tool_call.call_id` | Tool call correlation identifier. |
| `ReaderToolCall` | `Name` | mapped | `tool_call.tool_name` | Invoked tool name. |
| `ReaderToolCall` | `Arguments` | mapped | `tool_call_input_size.utf8_bytes`, `tool_call_input_size.characters`, `tool_call_input_fingerprint.sha256`, `tool_call_input_text.text` | Measured via `ToolContentMeasurer`; JSON object/array plain text is withheld (`tool_call_input_text` omitted). |
| `ReaderToolCall` | `RawArgumentsString` | mapped | `tool_call_input_size.utf8_bytes`, `tool_call_input_size.characters`, `tool_call_input_fingerprint.sha256`, `tool_call_input_text.text`, `tool_call_input_truncation.original_utf8_bytes` | Measured via `ToolContentMeasurer` with 64 KiB plain-text cap. |
| `ReaderToolCall` | `Timestamp` | mapped | `record.started_at_utc` | Timestamp on the synthesized child `tool.invoke` span. |
| `ReaderToolCall` | `DurationMs` | mapped | `record_reported_duration.duration_ms` | Reported tool duration in milliseconds. |
| `ReaderToolResult` | `ToolCallId` | mapped | `tool_call.call_id` | Pairs result to its `ReaderToolCall`. |
| `ReaderToolResult` | `Name` | mapped | `tool_call.tool_name` | Corroborates or supplies tool name when missing on call. |
| `ReaderToolResult` | `Content` | mapped | `tool_call_result_size.utf8_bytes`, `tool_call_result_size.characters`, `tool_call_result_text.text`, `tool_call_result_truncation.original_utf8_bytes`, `content_part_text.part_text` | Measured via `ToolContentMeasurer`; JSON object/array plain text is withheld. |
| `ReaderToolResult` | `IsError` | mapped | `tool_call_outcome.succeeded`, `record.status` | `false` yields `succeeded = 1` and `ok`; `true` yields `succeeded = 0` and `error`. |
| `ReaderToolResult` | `Timestamp` | mapped | `record_end.ended_at_utc`, `record_reported_duration.duration_ms` | Derives child span end time and duration when paired with call timestamp. |
| `ContentPart` | `Part` | mapped | `content_part.bucket` | Maps to canonical `ContentBucket` enum literal. |
| `ContentPart` | `Text` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_withheld.characters`, `content_part_withheld.measured_tokens` | Classified via `ToolContentMeasurer`; JSON object/array payloads populate `content_part_withheld` instead of `content_part_text`. |
| `ContentPart` | `Tokens` | mapped | `content_part_reported_tokens.token_count` | Harness-reported token count for the part. |
| `ContentPart` | `Server` | mapped | `content_part_server.server_name` | Ground-truth MCP server attribution. |
| `ContentPart` | `Role` | mapped | `content_part_role.role_name` | Message role (`system`, `user`, `assistant`, `tool`). |
| `ContentPart` | `Order` | mapped | `content_part.position` | Zero-based part ordinal within the turn. |
| `ContentPart` | `Resident` | mapped | `content_part_residency.is_resident` | Context residency indicator (`0` or `1`). |
| `ContentPart` | `Truncated` | dropped | — | Boolean truncation flag is replaced by the exact original length in `content_part_truncation.original_utf8_bytes`. |
| `ContentPart` | `Tokenizer` | mapped | `content_part_withheld_tokenizer.tokenizer` | Tokenizer that measured a withheld part's count; absent for a harness-reported count, and a measured count with no label reads as not measured. |
| `ContentPart` | `TokenizerIsModelOwn` | mapped | `content_part_withheld_tokenizer.is_model_own` | Whether the measuring tokenizer is the model's own (`1`) or the named standard stand-in (`0`). |
| `RefreshSourceInput` | `HarnessId` | mapped | `source_checkpoint.harness_id`, `source.harness_id` | Harness owning the discovered source unit. |
| `RefreshSourceInput` | `SourceKey` | mapped | `source_checkpoint.source_key`, `source.locator` | Stable unit path or locator. |
| `RefreshSourceInput` | `ProviderId` | mapped | `source_checkpoint.provider_id` | Upstream provider identifier (`claude`). |
| `RefreshSourceInput` | `ParserId` | mapped | `source_checkpoint.parser_id` | Reader identifier (`claude-transcript-reader`). |
| `RefreshSourceInput` | `ParserContractVersion` | mapped | `source_checkpoint.parser_contract_version` | Contract version for checkpoint validity. |
| `RefreshSourceInput` | `Format` | mapped | `source_checkpoint.format` | Source format (`claude-jsonl`). |
| `RefreshSourceInput` | `SourceRootLabel` | mapped | `source_checkpoint.source_root_label` | Non-PII logical root label (`~/.claude/projects`). |
| `RefreshSourceInput` | `RevisionToken` | mapped | `source_checkpoint.revision_token` | Source revision token (`mtime:size`). |
| `RefreshSourceInput` | `LoadEnvelopes` | dropped | — | Deferred in-memory reader delegate (`Func`) invoked during refresh; not persistable data. |
| `OtlpSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace correlation identifier. |
| `OtlpSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span key (or quarantined span key). |
| `OtlpSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier for child spans. |
| `OtlpSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `OtlpSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind (`unspecified`, `internal`, `server`, `client`, `producer`, `consumer`). |
| `OtlpSpan` | `StartTimeUnixNano` | mapped | `record.started_at_utc` | Converted to ISO-8601 UTC `Timestamp`; raw nanosecond string is not persisted separately. |
| `OtlpSpan` | `EndTimeUnixNano` | mapped | `record_end.ended_at_utc` | End instant used for duration calculation and `record_end`. |
| `OtlpSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | ISO-8601 UTC start timestamp. |
| `OtlpSpan` | `DurationMs` | mapped | `record_reported_duration.duration_ms` | Rounded to non-negative integer milliseconds. |
| `OtlpSpan` | `Status` | mapped | nested: OtlpStatus | Normalized span status and error message. |
| `OtlpSpan` | `Attributes` | mapped | nested: RawSpan | Routed to `RawSpan.Attributes` and `OtlpSpanNative`; `ClaudeCodeAdapter` and `ClaudeSpanMapper` extract `gen_ai.*`/`claude*` usage, session, model, cost, tool calls, agent invocations, and content parts while unmapped/PII keys are dropped. |
| `OtlpSpan` | `Resource` | mapped | `source.locator`, `quarantined_span_source.source` | `service.name` populates `source.locator`; remaining resource attributes are dropped after attribution. |
| `OtlpSpan` | `Scope` | mapped | nested: OtlpScope | Decoded instrumentation scope; dropped from relational persistence. |
| `OtlpStatus` | `Code` | mapped | `record.status` | Normalized lowercase status (`unset`, `ok`, `error`). |
| `OtlpStatus` | `Message` | mapped | `record_error.message` | Persisted when status indicates an error. |
| `OtlpScope` | `Name` | dropped | — | Instrumentation scope name has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpScope` | `Version` | dropped | — | Instrumentation scope version has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpLog` | `LogId` | dropped | — | Legacy `pending_logs`/`quarantined_logs`/`enriched_logs` tables were removed per DD-10 (`LegacyTableReplacementMap`); no raw log id is persisted. |
| `OtlpLog` | `TraceId` | mapped | `record_trace.trace_id`, `ingest_problem_span.span_id` | Trace correlation when mapped to collector DTOs or diagnostics; raw log table removed per DD-10. |
| `OtlpLog` | `SpanId` | mapped | `record.span_id`, `ingest_problem_span.span_id` | Span correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SessionId` | mapped | `record_session_link.session_key`, `ingest_problem_session.session_id` | Session correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `Timestamp` | mapped | `record.started_at_utc`, `ingest_problem_timestamp.timestamp_utc` | Log event timestamp mapped on collector DTOs or diagnostics. |
| `OtlpLog` | `Body` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `ingest_problem.message` | Mapped on receipt into typed collector parts or `ingest_problem`; raw payload is discarded per DD-10. |
| `OtlpLog` | `Attributes` | dropped | — | Unstructured OTLP log `attributes_json` is dropped per DD-10 (`LegacyTableReplacementMap`); only typed fields are mapped. |
| `OtlpLog` | `Resource` | mapped | `source.locator` | `service.name` identifies source; remaining `resource_json` is dropped per DD-10. |
| `OtlpLog` | `Scope` | dropped | — | OTLP log instrumentation scope is not persisted in `RelationalSchemaCatalog` per DD-10. |
| `OtlpMetric` | `Name` | mapped | `metric_point.name` | Metric instrument name. |
| `OtlpMetric` | `Description` | dropped | — | Human-readable metric description has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `Unit` | mapped | `metric_point_unit.unit` | Metric unit string when present. |
| `OtlpMetric` | `Kind` | mapped | `metric_point.kind` | Metric kind (`gauge`, `sum`, `histogram`, etc.). |
| `OtlpMetric` | `AggregationTemporality` | mapped | `metric_point_temporality.aggregation_temporality` | OTLP temporality enum integer. |
| `OtlpMetric` | `IsMonotonic` | dropped | — | Sum monotonicity flag has no column in `metric_point` or its child tables in `RelationalSchemaCatalog`. |
| `OtlpMetric` | `DataPoints` | mapped | nested: OtlpMetricDataPoint | Normalized data points persisted under `metric_point.*`. |
| `OtlpMetric` | `Resource` | mapped | `metric_point_source.source` | `service.name` populates `metric_point_source.source`; `resource_json` was removed per `LegacyTableReplacementMap`. |
| `OtlpMetric` | `Scope` | dropped | — | `scope_json` on `metric_point` was removed per `LegacyTableReplacementMap` because it was written and never read. |
| `OtlpMetricDataPoint` | `Attributes` | dropped | — | `attributes_json` on `metric_point` was removed per `LegacyTableReplacementMap`; attributes fold into `metric_point.point_key`. |
| `OtlpMetricDataPoint` | `TimeUnixNano` | mapped | `metric_point_time.time_unix_nano`, `metric_point_timestamp.timestamp_utc` | Observation timestamp in nanoseconds and UTC ISO string. |
| `OtlpMetricDataPoint` | `StartTimeUnixNano` | mapped | `metric_point_start_time.start_time_unix_nano` | Cumulative window start timestamp in nanoseconds. |
| `OtlpMetricDataPoint` | `Value` | mapped | `metric_point_value.value` | Gauge/sum scalar value. |
| `OtlpMetricDataPoint` | `Count` | mapped | `metric_point_count.point_count` | Histogram observation count. |
| `OtlpMetricDataPoint` | `Sum` | mapped | `metric_point_sum.point_sum` | Histogram observation sum. |
| `RawSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span identifier. |
| `RawSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace identifier when present. |
| `RawSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier when present. |
| `RawSpan` | `Source` | mapped | `source.locator`, `quarantined_span_source.source` | Emitting `service.name` (or `otlp` fallback). |
| `RawSpan` | `Attributes` | mapped | `record.op`, `record_model.model_id`, `record_session_link.session_key`, `record_token_count.token_count`, `record_reported_total.token_count`, `record_reported_cost.amount`, `record_reported_cost.currency`, `record_skill_invocation.skill_name`, `record_agent_instance.agent_instance_id`, `record_declared_context_window.declared_context_window`, `record_edit_failure.failure_count`, `record_correction_rule.correction_rule`, `record_error.message`, `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `tool_call.call_id`, `tool_call.tool_name`, `tool_call_mcp.server_name`, `tool_call_mcp.server_tool_name`, `tool_call_input_size.utf8_bytes`, `tool_call_input_fingerprint.sha256`, `tool_call_input_text.text`, `tool_call_result_size.utf8_bytes`, `tool_call_result_text.text`, `tool_call_outcome.succeeded`, `tool_call_error.message`, `tool_call_error_code.code`, `tool_call_exit_code.exit_code`, `agent_invocation.agent_name`, `agent_invocation_spawn.spawning_record_id`, `agent_invocation_outcome.succeeded`, `agent_invocation_error.message` | `ClaudeCodeAdapter` and `ClaudeSpanMapper` (via `OtlpSpanNative`) extract `gen_ai.*`/`claude*` exclusive token usage, reported totals/cost, session, model, parts (withholding JSON payloads via `ToolContentMeasurer`), tool calls (`tool.invoke`), and `invoke_agent` (`agent.invoke`) fields; unmapped/PII keys are dropped without storing `raw`. |
| `RawSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `RawSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `RawSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | Optional ISO start timestamp. |

## codex

Codex ingests from two paths: the local rollout JSONL transcript reader (`TranscriptReaderRepository.ReadCodexTurns` / `ReadCodexEnvelopes` producing `SourceRecordEnvelope`, `ParsedProviderCall`, `ReaderTurn`, and `ContentPart`, plus `CodexRolloutMapper` over `CodexRolloutDocument`, `CodexRolloutTurn`, `CodexRolloutToolCall`, `CodexRolloutToolResult`, `CodexRolloutMessage`, and `CodexRolloutUsage` mapping directly to `CollectedBatch`) and the OTLP collector/adapter (`CodexAdapter` and `CodexSpanMapper` via `OtlpSpanNative` over `OtlpSpan`, `OtlpLog`, `OtlpMetric`, and `RawSpan`).

For OTLP span mapping into static collector DTOs, `CodexSpanMapper` filters `OtlpSpan` attributes to the `CodexAdapter` allowlist (`model`, `slug`, `conversation.id`, `gen_ai.session.id`, `session.id`, `event.timestamp`, `gen_ai.usage.*`, `codex.usage.*`) before `OtlpSpanNative` extraction, maps usage-bearing spans to `llm.invoke` `CollectedRecord`s with the cache-inclusive token convention (`gen_ai.usage.cache_write.input_tokens` and `codex.usage.reasoning_output_tokens`), prefers `conversation.id` for the session key, and drops prompts, tool payloads, `user.email`, and account identifiers without storing `raw`. When input is present, cache greater than reported input fails validation with a negative fresh input and is not reinterpreted as exclusive. Cache-only Codex, with input absent, keeps the cache row and invents no input row. The accepted fixture name `codex.response` classifies as `llm.invoke` even when counters are absent. A counter-less Codex model span stores no token rows. The production `handle_responses` span name remains an owner-capture gate.

For rollout tool invocation pairing, `CodexRolloutMapper` correlates `function_call`, `custom_tool_call`, and `local_shell_call` items with `function_call_output`, `custom_tool_call_output`, and `local_shell_call_output` items by `call_id` (falling back to `id`) into child `tool.invoke` `CollectedRecord`s, measuring all payloads via `ToolContentMeasurer` so JSON `arguments`/`input`/`action` retain only byte/character measurements and canonical SHA-256 fingerprints while plain-text `custom_tool_call.input` and `local_shell_call_output.output` payloads are preserved (bounded to 64 KiB). A `function_call` whose `namespace` has Codex's documented `mcp__<server>` form maps the server to `tool_call_mcp.server_name` and the bare `name` to `tool_call_mcp.server_tool_name`; any other namespace leaves the split absent because the server is never guessed. Per OpenAI's [Local shell](https://developers.openai.com/api/docs/guides/tools-local-shell) reference (DD-17a), `local_shell_call` maps with `tool_name = local_shell`, retains only size and SHA-256 fingerprint for `action` (`PlainText` withheld), and maps `status` to `tool_call_outcome` (`completed` -> `succeeded = 1`, `incomplete` -> `succeeded = 0`, `in_progress` -> absent row).

For OTLP tool-result log mapping, `OtlpLogMapper.Map` routes a `codex.tool_result` log attributed to the OTLP Codex harness through `CodexToolResultMapper`, which maps it to a `tool.invoke` `CollectedRecord` in place of the generic log record. Attribute names follow the authoritative `openai/codex` telemetry source ([`codex-rs/otel/src/tool_result.rs`](https://github.com/openai/codex/blob/main/codex-rs/otel/src/tool_result.rs), documented in [`codex-rs/otel/README.md`](https://github.com/openai/codex/blob/main/codex-rs/otel/README.md)) (DD-17b): `tool_name` (the bare name) maps to `tool_call.tool_name` and `record.name`, `call_id` maps to `tool_call.call_id`, `success` maps to `tool_call_outcome.succeeded` and `record.status` (`true` -> `ok`, `false` -> `error`, absent -> `unset`), a non-empty `mcp_server` maps to `tool_call_mcp.server_name` with the bare `tool_name` as `tool_call_mcp.server_tool_name` (empty means a built-in tool and leaves the split absent), and `duration_ms` maps to `record_reported_duration.duration_ms`. Codex emits the event after the tool completes, so the log timestamp is the call's end: `record_end.ended_at_utc` is the log timestamp and `record.started_at_utc` is that instant minus `duration_ms`; with no duration, or one too long to give a representable start, the log timestamp is the start and no duration or end row is written. The session key prefers the decoded log session id, falling back to the `conversation.id` event attribute, and `model` maps to `record_model.model_id`. The log-only `arguments` (a JSON document) and `output` excerpt (tool-specific text) are dropped without measurement or fingerprint per DD-3 and OD-6, so the tool record carries no `tool_call_input_*`, `tool_call_result_*`, or `content_part` rows; every other event attribute (`tool_namespace`, `tool_result_seq`, `mcp_server_origin`, `agent_name`, `product_sku`, `output_truncated`, length/line counters, `tool_origin`, `mcp_tool`, and session/account metadata) is dropped because it is not part of the canonical `tool.invoke` shape, and identity attributes are already stripped at OTLP decode. A `codex.tool_result` event missing `tool_name` or `call_id`, or carrying an unparseable timestamp, reports a payload-free `ingest_problem` (`CODEX_TOOL_RESULT_INVALID`, or `OTLP_LOG_INVALID_TIMESTAMP`) instead of a record.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `SourceRecordEnvelope` | `HarnessId` | mapped | `harness.harness_id`, `source.harness_id`, `record.harness_id`, `session.harness_id`, `record_provenance.harness_id` | Canonical harness identifier (`codex-cli` / `codex`). |
| `SourceRecordEnvelope` | `SourceKey` | mapped | `source.locator`, `source_checkpoint.source_key`, `record_provenance.source_key` | Rollout JSONL file path. |
| `SourceRecordEnvelope` | `NativeSessionId` | mapped | `session.native_session_id`, `record_provenance_native_session.native_session_id` | Native Codex session id from `session_meta`. |
| `SourceRecordEnvelope` | `NativeRecordId` | mapped | `record_provenance_native_record.native_record_id` | Native turn identifier when supplied. |
| `SourceRecordEnvelope` | `SourceRevision` | mapped | `source_checkpoint.revision_token`, `record_provenance.source_revision` | File mtime/size revision fingerprint. |
| `SourceRecordEnvelope` | `Format` | mapped | `source_checkpoint.format` | Parser format identifier (`codex-jsonl`). |
| `SourceRecordEnvelope` | `ParserId` | mapped | `source_checkpoint.parser_id` | Reader identifier (`codex-transcript-reader`). |
| `SourceRecordEnvelope` | `ParserContractVersion` | mapped | `source_checkpoint.parser_contract_version`, `record_provenance.parser_version` | Contract version governing checkpoint invalidation (`"2"` for Codex rollouts via `CodexMcpServerParserContractVersion`). |
| `SourceRecordEnvelope` | `ImportedAt` | mapped | `record_provenance.imported_at_utc` | UTC import timestamp. |
| `SourceRecordEnvelope` | `LocationToken` | mapped | `record_provenance.location_token` | Optional offset locator inside rollout file. |
| `SourceRecordEnvelope` | `Call` | mapped | nested: ParsedProviderCall | Carries `token_count` metrics and model identity. |
| `SourceRecordEnvelope` | `ReaderTurn` | mapped | nested: ReaderTurn | Carries `system_prompt`, `instruction_context`, `conversation_history`, `tool_result_content`, and tool calls. |
| `SourceRecordProvenance` | `HarnessId` | mapped | `record_provenance.harness_id` | Attributed harness identifier. |
| `SourceRecordProvenance` | `SourceKey` | mapped | `record_provenance.source_key` | Rollout file path. |
| `SourceRecordProvenance` | `NativeSessionId` | mapped | `record_provenance_native_session.native_session_id` | Native session identifier. |
| `SourceRecordProvenance` | `NativeRecordId` | mapped | `record_provenance_native_record.native_record_id` | Native record identifier or fallback digest. |
| `SourceRecordProvenance` | `RecordDigest` | dropped | — | Deterministic SHA-256 fallback digest folds into `record.span_id` (`synth:<hash>`) when `NativeRecordId` is absent. |
| `SourceRecordProvenance` | `SourceRevision` | mapped | `record_provenance.source_revision` | Revision fingerprint of the native file. |
| `SourceRecordProvenance` | `ParserContractVersion` | mapped | `record_provenance.parser_version` | Parser contract version stored on provenance. |
| `SourceRecordProvenance` | `ImportedAt` | mapped | `record_provenance.imported_at_utc` | UTC import timestamp. |
| `SourceRecordProvenance` | `LocationToken` | mapped | `record_provenance.location_token` | Byte/line offset inside source unit. |
| `SourceRecordProvenance` | `Format` | mapped | `source_checkpoint.format` | Source format recorded at checkpoint level rather than per-record provenance. |
| `SourceRecordProvenance` | `ParserId` | mapped | `source_checkpoint.parser_id` | Parser id recorded at checkpoint level rather than per-record provenance. |
| `ParsedProviderCall` | `Timestamp` | mapped | `record.started_at_utc` | Turn `token_count` event timestamp. |
| `ParsedProviderCall` | `Provider` | mapped | `record.harness_id` | Normalized via `CanonSynth.HarnessIdFor` (`codex`). |
| `ParsedProviderCall` | `Model` | mapped | `record_model.model_id` | Model id from `session_meta` or `token_count.info.model`. |
| `ParsedProviderCall` | `InputTokens` | mapped | `record_token_count.token_count` | Exclusive uncached input (`input_tokens - cached_input_tokens`, `token_class = input`). |
| `ParsedProviderCall` | `OutputTokens` | mapped | `record_token_count.token_count` | Output tokens (`token_class = output`). |
| `ParsedProviderCall` | `CacheReadInputTokens` | mapped | `record_token_count.token_count` | Cached input tokens (`token_class = cache_read`). |
| `ParsedProviderCall` | `CacheCreationInputTokens` | mapped | `record_token_count.token_count` | Cache-write tokens (`token_class = cache_write`). |
| `ParsedProviderCall` | `CachedInputTokens` | mapped | `record_token_count.token_count` | Legacy cache-read fallback (`token_class = cache_read`). |
| `ParsedProviderCall` | `ReasoningTokens` | mapped | `record_token_count.token_count` | Reasoning output tokens (`token_class = reasoning`). |
| `ParsedProviderCall` | `CostUsd` | mapped | `record_reported_cost.amount` | Persisted only when harness-reported (`USD` currency); Codex file costs are calculated from published rates at read time. |
| `ParsedProviderCall` | `CostIsCalculated` | dropped | — | Published-rate status is derived from rate-table lookup vs. presence of a `record_reported_cost` row rather than persisted on `record`. |
| `ParsedProviderCall` | `CostHarnessReported` | dropped | — | Provenance flag gating `record_reported_cost` insertion; absence of a `record_reported_cost` row represents un-reported cost. |
| `ParsedProviderCall` | `SessionId` | mapped | `session.native_session_id`, `record_session_link.session_key` | Session correlation key. |
| `ParsedProviderCall` | `DeduplicationKey` | dropped | — | Transient upstream dedup string superseded by deterministic `record.span_id` and `record_provenance` keys. |
| `ParsedProviderCall` | `TurnId` | mapped | `record_provenance_native_record.native_record_id`, `record.span_id` | Native turn identifier used for span identity and deduplication. |
| `ParsedProviderCall` | `RecordIdentity` | mapped | `record_provenance_native_record.native_record_id`, `record.span_id` | Explicit native record identity overriding `TurnId`. |
| `ParsedProviderCall` | `Initiator` | dropped | — | Rollup discriminator evaluated during synthesis; not stored as a relational column. |
| `ParsedProviderCall` | `ActiveDurationMs` | mapped | `record_reported_duration.duration_ms` | Reported active turn duration in milliseconds. |
| `ParsedProviderCall` | `SessionTitle` | mapped | `session_title.title` | Session title when supplied. |
| `ParsedProviderCall` | `Tools` | dropped | — | Legacy un-structured tool-name summary (`raw["tools"]`); structured tool calls map through `ReaderTurn.ToolCalls` into `tool_call`. |
| `ParsedProviderCall` | `BashCommands` | dropped | — | Legacy raw bash command preview list (`raw["bashCommands"]`); superseded by `tool_call_input_*`. |
| `ParsedProviderCall` | `ToolSequence` | dropped | — | Legacy ordered tool-name array (`raw["toolSequence"]`); call ordering derives from `record.started_at_utc` across child `tool_call` spans. |
| `ParsedProviderCall` | `WebSearchRequests` | dropped | — | Legacy provider counter (`raw["webSearchRequests"]`) with no normalized column; web search calls persist as `tool_call` spans. |
| `ParsedProviderCall` | `Skills` | mapped | `record_skill_invocation.skill_name` | Invoked skill identifiers. |
| `ParsedProviderCall` | `SkillsListed` | dropped | — | The legacy reader's skill listing (`kyber.skills.listed`) is not stored from this path; the Claude transcript mapper stores listed names in `record_skill_listing` instead. |
| `ListedSkillsPayload` | `IsInitial` | dropped | — | Skill catalog listing metadata (`kyber.skills.listed`) is omitted from `RelationalSchemaCatalog`. |
| `ListedSkillsPayload` | `Skills` | dropped | — | Uninvoked skill catalog entries (`kyber.skills.listed`) are omitted from `RelationalSchemaCatalog`. |
| `ListedSkillItem` | `Name` | dropped | — | Skill catalog item name (`kyber.skills.listed`) is omitted from `RelationalSchemaCatalog`. |
| `ListedSkillItem` | `Description` | dropped | — | Skill catalog description (`kyber.skills.listed`) is omitted from `RelationalSchemaCatalog`. |
| `ReaderTurn` | `Parts` | mapped | nested: ContentPart | Snapshot of `system_prompt`, `instruction_context` (`agents_md`), `conversation_history`, and `tool_result_content`. |
| `ReaderTurn` | `SessionId` | mapped | `session.native_session_id`, `record_session_link.session_key` | Session id from `session_meta`. |
| `ReaderTurn` | `ContextWindow` | mapped | `record_reported_context_window.context_window`, `record_reported_context_window.window_source` | Rollout `model_context_window`, from `token_count.info` or the latest `task_started`, stored per turn. |
| `ReaderTurn` | `DeclaredContextWindow` | mapped | `record_declared_context_window.declared_context_window` | Explicit declared context limit when supplied. |
| `ReaderTurn` | `TerminationReason` | mapped | `record.status` | Maps `task_complete` to `ok` and failure/abort events to `error`/`unspecified`. |
| `ReaderTurn` | `ExitCode` | mapped | `record.status` | Non-zero exit code from `task_failed`/`error` maps `record.status` to `error`. |
| `ReaderTurn` | `IsCorrection` | mapped | `record_correction.span_id` | Emits a `record_correction` presence row when true. |
| `ReaderTurn` | `CorrectionRule` | mapped | `record_correction_rule.correction_rule` | Identifier of the matched user-correction rule. |
| `ReaderTurn` | `NativeRecordId` | mapped | `record_provenance_native_record.native_record_id` | Native turn identifier when present. |
| `ReaderTurn` | `Timestamp` | mapped | `record.started_at_utc` | Turn UTC timestamp when present. |
| `ReaderTurn` | `ToolCalls` | mapped | nested: ReaderToolCall | Synthesized from `function_call`, `custom_tool_call`, and `local_shell_call` (OpenAI Local shell reference, DD-17a) items. |
| `ReaderTurn` | `ToolResults` | mapped | nested: ReaderToolResult | Synthesized from `function_call_output`, `custom_tool_call_output`, and `local_shell_call_output` (OpenAI Local shell reference, DD-17a) items. |
| `ReaderTurn` | `ToolsOffered` | dropped | — | Bare offered tool names lack schema token counts and MCP server attribution required by `tool_definition`. |
| `ReaderToolCall` | `Id` | mapped | `tool_call.call_id` | Extracted from `call_id` with `id` fallback across `function_call`, `custom_tool_call`, and `local_shell_call` (`CodexRolloutToolCall.CallId`). |
| `ReaderToolCall` | `Name` | mapped | `tool_call.tool_name` | Tool name from `function_call`/`custom_tool_call`, or `local_shell` for `local_shell_call` per OpenAI Local shell reference (`CodexRolloutToolCall.ToolName`). |
| `ReaderToolCall` | `Arguments` | mapped | `tool_call_input_size.utf8_bytes`, `tool_call_input_size.characters`, `tool_call_input_fingerprint.sha256`, `tool_call_input_text.text` | Measured via `ToolContentMeasurer`; JSON `function_call.arguments` and `local_shell_call.action` (OpenAI Local shell reference) retain measurements and SHA-256 fingerprint only (`PlainText` withheld). |
| `ReaderToolCall` | `RawArgumentsString` | mapped | `tool_call_input_size.utf8_bytes`, `tool_call_input_size.characters`, `tool_call_input_fingerprint.sha256`, `tool_call_input_text.text`, `tool_call_input_truncation.original_utf8_bytes` | Measured via `ToolContentMeasurer` from `function_call.arguments` (JSON withheld), `local_shell_call.action` (size and SHA-256 fingerprint only, `PlainText` withheld), or `custom_tool_call.input` (plain-text preserved up to 64 KiB). |
| `ReaderToolCall` | `Timestamp` | mapped | `record.started_at_utc` | Rollout entry timestamp on child `tool.invoke` span. |
| `ReaderToolCall` | `DurationMs` | mapped | `record_reported_duration.duration_ms` | Reported tool duration in milliseconds. |
| `ReaderToolResult` | `ToolCallId` | mapped | `tool_call.call_id` | Pairs result to its `ReaderToolCall` (including `local_shell_call_output` paired with `local_shell_call`). |
| `ReaderToolResult` | `Name` | mapped | `tool_call.tool_name` | Corroborates tool name when present. |
| `ReaderToolResult` | `Content` | mapped | `tool_call_result_size.utf8_bytes`, `tool_call_result_size.characters`, `tool_call_result_text.text`, `tool_call_result_truncation.original_utf8_bytes`, `content_part_text.part_text` | Measured via `ToolContentMeasurer`; plain `local_shell_call_output.output` (OpenAI Local shell reference) is kept as `tool_call_result_text.text` while JSON object/array plain text is withheld. |
| `ReaderToolResult` | `IsError` | mapped | `tool_call_outcome.succeeded`, `record.status` | Maps tool result outcome and `local_shell_call.status` (`completed` -> `succeeded = 1`, `incomplete` -> `succeeded = 0`, `in_progress` -> absent outcome row; DD-17a) to `succeeded` (`0`/`1`) and `record.status`. |
| `ReaderToolResult` | `Timestamp` | mapped | `record_end.ended_at_utc`, `record_reported_duration.duration_ms` | Computes child span end time and duration when paired with call timestamp. |
| `ContentPart` | `Part` | mapped | `content_part.bucket` | Maps to canonical `ContentBucket` enum literal. |
| `ContentPart` | `Text` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_withheld.characters`, `content_part_withheld.measured_tokens` | Classified via `ToolContentMeasurer`; JSON object/array payloads populate `content_part_withheld`. |
| `ContentPart` | `Tokens` | mapped | `content_part_reported_tokens.token_count` | Harness-reported token count for the part. |
| `ContentPart` | `Server` | mapped | `content_part_server.server_name` | Ground-truth MCP server attribution. |
| `ContentPart` | `Role` | mapped | `content_part_role.role_name` | Message role. |
| `ContentPart` | `Order` | mapped | `content_part.position` | Zero-based part ordinal within turn snapshot. |
| `ContentPart` | `Resident` | mapped | `content_part_residency.is_resident` | Context residency indicator (`0` or `1`). |
| `ContentPart` | `Truncated` | dropped | — | Boolean truncation flag is replaced by the measured original byte length in `content_part_truncation.original_utf8_bytes`. |
| `ContentPart` | `Tokenizer` | mapped | `content_part_withheld_tokenizer.tokenizer` | Tokenizer that measured a withheld part's count; absent for a harness-reported count, and a measured count with no label reads as not measured. |
| `ContentPart` | `TokenizerIsModelOwn` | mapped | `content_part_withheld_tokenizer.is_model_own` | Whether the measuring tokenizer is the model's own (`1`) or the named standard stand-in (`0`). |
| `RefreshSourceInput` | `HarnessId` | mapped | `source_checkpoint.harness_id`, `source.harness_id` | Harness owning the discovered rollout (`codex-cli`). |
| `RefreshSourceInput` | `SourceKey` | mapped | `source_checkpoint.source_key`, `source.locator` | Rollout JSONL path. |
| `RefreshSourceInput` | `ProviderId` | mapped | `source_checkpoint.provider_id` | Upstream provider identifier (`codex`). |
| `RefreshSourceInput` | `ParserId` | mapped | `source_checkpoint.parser_id` | Reader identifier (`codex-transcript-reader`). |
| `RefreshSourceInput` | `ParserContractVersion` | mapped | `source_checkpoint.parser_contract_version` | Contract version for checkpoint validity. |
| `RefreshSourceInput` | `Format` | mapped | `source_checkpoint.format` | Source format (`codex-jsonl`). |
| `RefreshSourceInput` | `SourceRootLabel` | mapped | `source_checkpoint.source_root_label` | Non-PII logical root label (`~/.codex/sessions`). |
| `RefreshSourceInput` | `RevisionToken` | mapped | `source_checkpoint.revision_token` | Source revision token (`mtime:size`). |
| `RefreshSourceInput` | `LoadEnvelopes` | dropped | — | Deferred in-memory reader delegate (`Func`) invoked during refresh; not persistable data. |
| `OtlpSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace correlation identifier. |
| `OtlpSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span key (or quarantined span key). |
| `OtlpSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier. |
| `OtlpSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `OtlpSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `OtlpSpan` | `StartTimeUnixNano` | mapped | `record.started_at_utc` | Converted to ISO-8601 UTC `Timestamp`; raw nanosecond string is not persisted separately. |
| `OtlpSpan` | `EndTimeUnixNano` | mapped | `record_end.ended_at_utc` | End instant used for duration calculation and `record_end`. |
| `OtlpSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | ISO-8601 UTC start timestamp. |
| `OtlpSpan` | `DurationMs` | mapped | `record_reported_duration.duration_ms` | Rounded to non-negative integer milliseconds. |
| `OtlpSpan` | `Status` | mapped | nested: OtlpStatus | Normalized span status and error message. |
| `OtlpSpan` | `Attributes` | mapped | nested: RawSpan | `CodexAdapter` and `CodexSpanMapper` (via `OtlpSpanNative`) allowlist only `model`, `slug`, `conversation.id`, `gen_ai.session.id`, `session.id`, `event.timestamp`, `gen_ai.usage.*`, and `codex.usage.*`; prompts, tool args/results, `user.email`, and account ids are dropped without storing `raw`. |
| `OtlpSpan` | `Resource` | mapped | `source.locator`, `quarantined_span_source.source` | `service.name` populates `source.locator`; remaining resource attributes are dropped after attribution. |
| `OtlpSpan` | `Scope` | mapped | nested: OtlpScope | Decoded instrumentation scope; dropped from relational persistence. |
| `OtlpStatus` | `Code` | mapped | `record.status` | Normalized lowercase status (`unset`, `ok`, `error`). |
| `OtlpStatus` | `Message` | mapped | `record_error.message` | Persisted when status indicates an error. |
| `OtlpScope` | `Name` | dropped | — | Instrumentation scope name has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpScope` | `Version` | dropped | — | Instrumentation scope version has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpLog` | `LogId` | dropped | — | Legacy `pending_logs`/`quarantined_logs`/`enriched_logs` tables were removed per DD-10 (`LegacyTableReplacementMap`); no raw log id is persisted. |
| `OtlpLog` | `TraceId` | mapped | `record_trace.trace_id`, `ingest_problem_span.span_id` | Trace correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SpanId` | mapped | `record.span_id`, `ingest_problem_span.span_id` | Span correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SessionId` | mapped | `record_session_link.session_key`, `ingest_problem_session.session_id` | Session correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `Timestamp` | mapped | `record.started_at_utc`, `ingest_problem_timestamp.timestamp_utc` | Log event timestamp mapped on collector DTOs or diagnostics. |
| `OtlpLog` | `Body` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `ingest_problem.message` | Mapped on receipt into typed collector parts or `ingest_problem`; raw payload is discarded per DD-10. |
| `OtlpLog` | `Attributes` | dropped | — | Unstructured OTLP log `attributes_json` is dropped per DD-10 (`LegacyTableReplacementMap`); only typed fields are mapped. |
| `OtlpLog` | `Resource` | mapped | `source.locator` | `service.name` identifies source; remaining `resource_json` is dropped per DD-10. |
| `OtlpLog` | `Scope` | dropped | — | OTLP log instrumentation scope is not persisted in `RelationalSchemaCatalog` per DD-10. |
| `OtlpMetric` | `Name` | mapped | `metric_point.name` | Metric instrument name. |
| `OtlpMetric` | `Description` | dropped | — | Human-readable metric description has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `Unit` | mapped | `metric_point_unit.unit` | Metric unit string when present. |
| `OtlpMetric` | `Kind` | mapped | `metric_point.kind` | Metric kind (`gauge`, `sum`, `histogram`, etc.). |
| `OtlpMetric` | `AggregationTemporality` | mapped | `metric_point_temporality.aggregation_temporality` | OTLP temporality enum integer. |
| `OtlpMetric` | `IsMonotonic` | dropped | — | Sum monotonicity flag has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `DataPoints` | mapped | nested: OtlpMetricDataPoint | Normalized data points persisted under `metric_point.*`. |
| `OtlpMetric` | `Resource` | mapped | `metric_point_source.source` | `service.name` populates `metric_point_source.source`; `resource_json` was removed per `LegacyTableReplacementMap`. |
| `OtlpMetric` | `Scope` | dropped | — | `scope_json` on `metric_point` was removed per `LegacyTableReplacementMap` because it was written and never read. |
| `OtlpMetricDataPoint` | `Attributes` | dropped | — | `attributes_json` on `metric_point` was removed per `LegacyTableReplacementMap`; attributes fold into `metric_point.point_key`. |
| `OtlpMetricDataPoint` | `TimeUnixNano` | mapped | `metric_point_time.time_unix_nano`, `metric_point_timestamp.timestamp_utc` | Observation timestamp in nanoseconds and UTC ISO string. |
| `OtlpMetricDataPoint` | `StartTimeUnixNano` | mapped | `metric_point_start_time.start_time_unix_nano` | Cumulative window start timestamp in nanoseconds. |
| `OtlpMetricDataPoint` | `Value` | mapped | `metric_point_value.value` | Gauge/sum scalar value. |
| `OtlpMetricDataPoint` | `Count` | mapped | `metric_point_count.point_count` | Histogram observation count. |
| `OtlpMetricDataPoint` | `Sum` | mapped | `metric_point_sum.point_sum` | Histogram observation sum. |
| `RawSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span identifier. |
| `RawSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace identifier when present. |
| `RawSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier when present. |
| `RawSpan` | `Source` | mapped | `source.locator`, `quarantined_span_source.source` | Emitting `service.name` (or `otlp` fallback). |
| `RawSpan` | `Attributes` | mapped | `record_model.model_id`, `record_session_link.session_key`, `record_token_count.token_count` | `CodexAdapter` and `CodexSpanMapper` (via `OtlpSpanNative`) strip all keys outside the allowlist (`model`, `slug`, `conversation.id`, `gen_ai.session.id`, `session.id`, `event.timestamp`, `gen_ai.usage.*`, `codex.usage.*`) and drop prompts/tool payloads/PII without storing `raw`. |
| `RawSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `RawSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `RawSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | Optional ISO start timestamp. |

## droid

Factory (Droid) hooks emit contract-v1 `FactoryWireSpan` payloads via `FactoryHookMapper`, which arrive over OTLP as `OtlpSpan` / `RawSpan` and are normalized by `DroidAdapter`.

Droid OTLP spans are mapped to collector DTOs by `DroidSpanMapper` (`dash/server/KyberDash.Data/Harnesses/Otlp/DroidSpanMapper.cs`): span names drive the operation (`factory.session` -> `agent.invoke`, `factory.turn` -> `llm.invoke`, `factory.tool` -> `tool.invoke`); Droid keys win over canonical ones (`factory.session.id`, `factory.model.id`, `factory.tool.name`, `factory.tool.call_id`, `factory.tool.status`, `factory.tool.error_type`); `factory.turn.prompt.text` maps to a `user`-role `conversation_history` part; token classes follow the cache-inclusive convention; a counter-less Droid `llm.invoke` span stores no token rows; and Gemini-attributed spans (`gen_ai.system == "gemini"` or any `gemini.*` attribute) are excluded so they yield zero stored records.

Droid session files are read natively by `DroidSessionMapper` from `~/.factory/sessions/<dir>/*.jsonl` with the companion `<stem>.settings.json` settings file. Each JSONL line maps to a typed `DroidEntry` (`session_start` carrying `id`, `title`, and `cwd`; `message` carrying `role`, `timestamp`, and `content` blocks), and the settings file maps to `DroidSettings` (`model` plus session-level `tokenUsage` counters). `session_start.id` (falling back to the transcript file stem) maps to `session.native_session_id` / `record_session_link.session_key`; `session_start.title` (trimmed) maps to `session_title.title`; `session_start.cwd` maps to `session_workspace.working_directory` (sessions whose working directory is the Factory root itself are internal housekeeping and are dropped). Per-message `id` seeds deterministic `record.span_id` (`synth:droid:<sessionId>:<id>`, or a `msg-<n>` fallback); `timestamp` maps to `record.started_at_utc` with the import instant as fallback; `content` unpacks `text`, `thinking`, `tool_use`, and `tool_result` blocks (`tool_use` emits child `tool.invoke` spans with `tool_call.tool_name`, `tool_call.call_id`, `mcp__<server>__<tool>` server attribution, and input/result metrics; `Skill` inputs naming a skill emit `record_skill_invocation`; `tool_result` blocks pair outcomes onto their tool calls). Session-level `tokenUsage` counters are stored once as session usage, one `session_model_usage` snapshot per reported class (`input`, `output`, `cache_write`, `cache_read`, `reasoning`); per-call and per-turn tokens are not measured, so no assistant call carries a `record_token_count` row, and absent counters and the companion file itself emit no child rows. Stripped `model` (`custom:` prefixes, bracket segments, and trailing numeric suffixes removed) maps to `record_model.model_id` (absent when unknown); no cost is persisted because Droid reports none per call; cost is calculated from published rates at read/projection time. Malformed JSONL lines and settings report `ingest_problem` warnings and never fail the pass.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `FactoryWireSpan` | `TraceId` | mapped | `record_trace.trace_id` | Deterministic 32-hex trace id derived from `(sessionId, anchorId)`. |
| `FactoryWireSpan` | `SpanId` | mapped | `record.span_id` | Deterministic 16-hex span id derived from `(kind, sessionId, anchorId, role)`. |
| `FactoryWireSpan` | `Name` | mapped | `record.name`, `record.op` | `factory.session`, `factory.turn`, and `factory.tool` map to `agent.invoke`, `llm.invoke`, and `tool.invoke`. |
| `FactoryWireSpan` | `Kind` | mapped | `record.kind` | Wire `SPAN_KIND_INTERNAL` normalizes to `internal`. |
| `FactoryWireSpan` | `Attributes` | mapped | nested: FactoryWireEntry | Carries typed `factory.*` entries unpacked by `DroidAdapter`. |
| `FactoryWireEntry` | `Key` | mapped | `record_session_link.session_key`, `session_workspace.working_directory`, `record_model.model_id`, `content_part_text.part_text`, `tool_call.tool_name`, `tool_call.call_id`, `tool_call_outcome.succeeded`, `tool_call_error_code.code`, `tool_call_input_size.utf8_bytes`, `tool_call_result_size.utf8_bytes` | `factory.session.id`, `factory.cwd`, `factory.model.id`, `factory.turn.prompt.text`, `factory.tool.name`, `factory.tool.call_id`, `factory.tool.status`, `factory.tool.error_type`, `factory.tool.input_bytes`, and `factory.tool.result_bytes` map to their typed columns; `factory.contract_version`, `factory.message.id`, and `factory.turn.operation` are envelope-validation/correlation metadata dropped after attribution. |
| `FactoryWireEntry` | `Value` | mapped | nested: FactoryWireValue | Carries typed OTLP scalar value (`stringValue`, `intValue`, `doubleValue`). |
| `FactoryWireValue` | `StringValue` | mapped | `record_session_link.session_key`, `session_workspace.working_directory`, `record_model.model_id`, `content_part_text.part_text`, `tool_call.tool_name`, `tool_call.call_id`, `tool_call_outcome.succeeded`, `tool_call_error_code.code` | Decoded as string attribute value when present. |
| `FactoryWireValue` | `IntValue` | mapped | `tool_call_input_size.utf8_bytes`, `tool_call_result_size.utf8_bytes` | Decoded as 64-bit integer attribute value when present (`factory.tool.input_bytes`, `factory.tool.result_bytes`). |
| `FactoryWireValue` | `DoubleValue` | mapped | `record_reported_cost.amount` | Decoded as numeric attribute value when a floating-point `factory.*` attribute is emitted. |
| `FactoryMapOptions` | `ContentAllowed` | dropped | — | Consent gate flag controlling whether `FactoryHookMapper` emits `factory.turn.prompt.text`; not a persisted telemetry column. |
| `OtlpSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace correlation identifier. |
| `OtlpSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span key (or quarantined span key on invalid contract version). |
| `OtlpSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier. |
| `OtlpSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name (`factory.session`, `factory.turn`, `factory.tool`). |
| `OtlpSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `OtlpSpan` | `StartTimeUnixNano` | mapped | `record.started_at_utc` | Converted to ISO-8601 UTC `Timestamp`; raw nanosecond string is not persisted separately. |
| `OtlpSpan` | `EndTimeUnixNano` | mapped | `record_end.ended_at_utc` | End instant used for duration calculation and `record_end`. |
| `OtlpSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | ISO-8601 UTC start timestamp. |
| `OtlpSpan` | `DurationMs` | mapped | `record_reported_duration.duration_ms` | Rounded to non-negative integer milliseconds. |
| `OtlpSpan` | `Status` | mapped | nested: OtlpStatus | Normalized span status and error message. |
| `OtlpSpan` | `Attributes` | mapped | nested: RawSpan | Routed to `RawSpan.Attributes` for `DroidAdapter` extraction. |
| `OtlpSpan` | `Resource` | mapped | `source.locator`, `quarantined_span_source.source` | `service.name` populates `source.locator`; remaining resource attributes are dropped after attribution. |
| `OtlpSpan` | `Scope` | mapped | nested: OtlpScope | Decoded instrumentation scope; dropped from relational persistence. |
| `OtlpStatus` | `Code` | mapped | `record.status` | Normalized lowercase status (`unset`, `ok`, `error`). |
| `OtlpStatus` | `Message` | mapped | `record_error.message` | Persisted when status indicates an error. |
| `OtlpScope` | `Name` | dropped | — | Instrumentation scope name has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpScope` | `Version` | dropped | — | Instrumentation scope version has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpLog` | `LogId` | dropped | — | Legacy `pending_logs`/`quarantined_logs`/`enriched_logs` tables were removed per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `TraceId` | mapped | `record_trace.trace_id`, `ingest_problem_span.span_id` | Trace correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SpanId` | mapped | `record.span_id`, `ingest_problem_span.span_id` | Span correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SessionId` | mapped | `record_session_link.session_key`, `ingest_problem_session.session_id` | Session correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `Timestamp` | mapped | `record.started_at_utc`, `ingest_problem_timestamp.timestamp_utc` | Log event timestamp mapped on collector DTOs or diagnostics. |
| `OtlpLog` | `Body` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `ingest_problem.message` | Mapped on receipt into typed collector parts or `ingest_problem`; raw payload is discarded per DD-10. |
| `OtlpLog` | `Attributes` | dropped | — | Unstructured OTLP log `attributes_json` is dropped per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `Resource` | mapped | `source.locator` | `service.name` identifies source; remaining `resource_json` is dropped per DD-10. |
| `OtlpLog` | `Scope` | dropped | — | OTLP log instrumentation scope is not persisted in `RelationalSchemaCatalog` per DD-10. |
| `OtlpMetric` | `Name` | mapped | `metric_point.name` | Metric instrument name. |
| `OtlpMetric` | `Description` | dropped | — | Human-readable metric description has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `Unit` | mapped | `metric_point_unit.unit` | Metric unit string when present. |
| `OtlpMetric` | `Kind` | mapped | `metric_point.kind` | Metric kind (`gauge`, `sum`, `histogram`, etc.). |
| `OtlpMetric` | `AggregationTemporality` | mapped | `metric_point_temporality.aggregation_temporality` | OTLP temporality enum integer. |
| `OtlpMetric` | `IsMonotonic` | dropped | — | Sum monotonicity flag has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `DataPoints` | mapped | nested: OtlpMetricDataPoint | Normalized data points persisted under `metric_point.*`. |
| `OtlpMetric` | `Resource` | mapped | `metric_point_source.source` | `service.name` populates `metric_point_source.source`; `resource_json` was removed per `LegacyTableReplacementMap`. |
| `OtlpMetric` | `Scope` | dropped | — | `scope_json` on `metric_point` was removed per `LegacyTableReplacementMap` because it was written and never read. |
| `OtlpMetricDataPoint` | `Attributes` | dropped | — | `attributes_json` on `metric_point` was removed per `LegacyTableReplacementMap`; attributes fold into `metric_point.point_key`. |
| `OtlpMetricDataPoint` | `TimeUnixNano` | mapped | `metric_point_time.time_unix_nano`, `metric_point_timestamp.timestamp_utc` | Observation timestamp in nanoseconds and UTC ISO string. |
| `OtlpMetricDataPoint` | `StartTimeUnixNano` | mapped | `metric_point_start_time.start_time_unix_nano` | Cumulative window start timestamp in nanoseconds. |
| `OtlpMetricDataPoint` | `Value` | mapped | `metric_point_value.value` | Gauge/sum scalar value. |
| `OtlpMetricDataPoint` | `Count` | mapped | `metric_point_count.point_count` | Histogram observation count. |
| `OtlpMetricDataPoint` | `Sum` | mapped | `metric_point_sum.point_sum` | Histogram observation sum. |
| `RawSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span identifier. |
| `RawSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace identifier when present. |
| `RawSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier when present. |
| `RawSpan` | `Source` | mapped | `source.locator`, `quarantined_span_source.source` | Emitting `service.name` (or `otlp` fallback). |
| `RawSpan` | `Attributes` | mapped | `record_session_link.session_key`, `record_model.model_id`, `content_part_text.part_text`, `tool_call.tool_name`, `tool_call.call_id`, `tool_call_input_size.utf8_bytes`, `tool_call_result_size.utf8_bytes` | `DroidAdapter` extracts `factory.*` session, model, prompt, and tool telemetry; unmapped/PII keys are dropped. |
| `RawSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Maps `factory.session`, `factory.turn`, and `factory.tool` to `record.op`. |
| `RawSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `RawSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | Optional ISO start timestamp. |

## opencode

OpenCode V2 capture (`kyberdash-opencode`) posts contract-3 OTLP spans (`OtlpSpan`, `RawSpan`) claimed by `OpencodeAdapter`. Unrecognized contract versions are quarantined.

For OTLP span mapping into static collector DTOs, `OpenCodeSpanMapper` resolves ops from `opencode.span.kind` only on contract-`3` envelopes (`opencode.contract_version == "3"`): `step` maps to `llm.invoke`, `tool` maps to `tool.invoke` (named by `opencode.tool.name` with the span id as call id), and `request` maps to `agent.invoke`. Step usage (`opencode.usage.input`, `opencode.usage.cache_read`, `opencode.usage.cache_write`, `opencode.usage.output`, `opencode.usage.reasoning`) follows the cache-exclusive convention with output folded as `output + reasoning` (an overflowing sum folds to zero with no reasoning row, mirroring `OpencodeAdapter`). A negative reasoning counter is rejected even when output is absent. Positive or zero reasoning without output writes no reasoning row; `tool`/`request` spans and unsupported contract versions carry no usage tokens. A counter-less OpenCode `step` span stores no token rows. `opencode.session.id`, `opencode.model.id` (only when no canonical model key is present), and `opencode.cost` (finite non-negative harness USD) map to the session key, model, and reported cost; `opencode.prompt.text`, `opencode.context.system`, and `opencode.context.tools` map to conversation-history, system-prompt, and tool-definition parts measured through `ToolContentMeasurer`, so JSON payloads are withheld, never stored raw. Spans on unsupported envelopes fall back to generic op resolution per `CanonAdapters.CanonicalOp`. Negative token decompositions surface as `ingest_problem` rows; malformed OTLP payloads surface as `MALFORMED_OTLP_PAYLOAD` problems.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `OtlpSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace correlation identifier. |
| `OtlpSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span key (or quarantined span key on unsupported contract version). |
| `OtlpSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier linking `step`/`tool` spans to `request`. |
| `OtlpSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name (`opencode.tool.name` overrides for `tool` spans). |
| `OtlpSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `OtlpSpan` | `StartTimeUnixNano` | mapped | `record.started_at_utc` | Converted to ISO-8601 UTC `Timestamp`; raw nanosecond string is not persisted separately. |
| `OtlpSpan` | `EndTimeUnixNano` | mapped | `record_end.ended_at_utc` | End instant used for duration calculation and `record_end`. |
| `OtlpSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | ISO-8601 UTC start timestamp. |
| `OtlpSpan` | `DurationMs` | mapped | `record_reported_duration.duration_ms` | Rounded to non-negative integer milliseconds. |
| `OtlpSpan` | `Status` | mapped | nested: OtlpStatus | Normalized span status and error message. |
| `OtlpSpan` | `Attributes` | mapped | nested: RawSpan | Routed to `RawSpan.Attributes` for `OpencodeAdapter` extraction. |
| `OtlpSpan` | `Resource` | mapped | `source.locator`, `quarantined_span_source.source` | `service.name` populates `source.locator`; remaining resource attributes are dropped after attribution. |
| `OtlpSpan` | `Scope` | mapped | nested: OtlpScope | Decoded instrumentation scope; dropped from relational persistence. |
| `OtlpStatus` | `Code` | mapped | `record.status` | Normalized lowercase status (`unset`, `ok`, `error`). |
| `OtlpStatus` | `Message` | mapped | `record_error.message` | Persisted when status indicates an error. |
| `OtlpScope` | `Name` | dropped | — | Instrumentation scope name has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpScope` | `Version` | dropped | — | Instrumentation scope version has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpLog` | `LogId` | dropped | — | Legacy `pending_logs`/`quarantined_logs`/`enriched_logs` tables were removed per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `TraceId` | mapped | `record_trace.trace_id`, `ingest_problem_span.span_id` | Trace correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SpanId` | mapped | `record.span_id`, `ingest_problem_span.span_id` | Span correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SessionId` | mapped | `record_session_link.session_key`, `ingest_problem_session.session_id` | Session correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `Timestamp` | mapped | `record.started_at_utc`, `ingest_problem_timestamp.timestamp_utc` | Log event timestamp mapped on collector DTOs or diagnostics. |
| `OtlpLog` | `Body` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `ingest_problem.message` | Mapped on receipt into typed collector parts or `ingest_problem`; raw payload is discarded per DD-10. |
| `OtlpLog` | `Attributes` | dropped | — | Unstructured OTLP log `attributes_json` is dropped per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `Resource` | mapped | `source.locator` | `service.name` identifies source; remaining `resource_json` is dropped per DD-10. |
| `OtlpLog` | `Scope` | dropped | — | OTLP log instrumentation scope is not persisted in `RelationalSchemaCatalog` per DD-10. |
| `OtlpMetric` | `Name` | mapped | `metric_point.name` | Metric instrument name. |
| `OtlpMetric` | `Description` | dropped | — | Human-readable metric description has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `Unit` | mapped | `metric_point_unit.unit` | Metric unit string when present. |
| `OtlpMetric` | `Kind` | mapped | `metric_point.kind` | Metric kind (`gauge`, `sum`, `histogram`, etc.). |
| `OtlpMetric` | `AggregationTemporality` | mapped | `metric_point_temporality.aggregation_temporality` | OTLP temporality enum integer. |
| `OtlpMetric` | `IsMonotonic` | dropped | — | Sum monotonicity flag has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `DataPoints` | mapped | nested: OtlpMetricDataPoint | Normalized data points persisted under `metric_point.*`. |
| `OtlpMetric` | `Resource` | mapped | `metric_point_source.source` | `service.name` populates `metric_point_source.source`; `resource_json` was removed per `LegacyTableReplacementMap`. |
| `OtlpMetric` | `Scope` | dropped | — | `scope_json` on `metric_point` was removed per `LegacyTableReplacementMap` because it was written and never read. |
| `OtlpMetricDataPoint` | `Attributes` | dropped | — | `attributes_json` on `metric_point` was removed per `LegacyTableReplacementMap`; attributes fold into `metric_point.point_key`. |
| `OtlpMetricDataPoint` | `TimeUnixNano` | mapped | `metric_point_time.time_unix_nano`, `metric_point_timestamp.timestamp_utc` | Observation timestamp in nanoseconds and UTC ISO string. |
| `OtlpMetricDataPoint` | `StartTimeUnixNano` | mapped | `metric_point_start_time.start_time_unix_nano` | Cumulative window start timestamp in nanoseconds. |
| `OtlpMetricDataPoint` | `Value` | mapped | `metric_point_value.value` | Gauge/sum scalar value. |
| `OtlpMetricDataPoint` | `Count` | mapped | `metric_point_count.point_count` | Histogram observation count. |
| `OtlpMetricDataPoint` | `Sum` | mapped | `metric_point_sum.point_sum` | Histogram observation sum. |
| `RawSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span identifier. |
| `RawSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace identifier when present. |
| `RawSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier when present. |
| `RawSpan` | `Source` | mapped | `source.locator`, `quarantined_span_source.source` | Emitting `service.name` (or `otlp` fallback). |
| `RawSpan` | `Attributes` | mapped | `record.op`, `record_session_link.session_key`, `record_model.model_id`, `record_token_count.token_count`, `record_reported_cost.amount`, `content_part_text.part_text`, `tool_definition.tool_name`, `tool_definition.schema_tokens`, `tool_definition_tokenizer.tokenizer`, `tool_definition_tokenizer.is_model_own`, `record_reported_context_window.context_window`, `record_reported_context_window.window_source` | `OpencodeAdapter` maps `opencode.span.kind`, `opencode.session.id`, `opencode.model.id`, `opencode.usage.*`, `opencode.cost`, `opencode.prompt.text`, `opencode.context.*`, and `opencode.tool.name`, then strips content keys and drops unmapped/PII keys. The `opencode.context.*` tools text parses into `tool_definition` rows whose measured `schema_tokens` carry the tokenizer that counted them; a harness-reported count stays unlabelled. `opencode.model.context_limit`, when present, is stored as the turn's reported context size with that key as its source; the plugin does not send it today. A model call from an LM Studio provider stores the size the model is loaded with instead, under another source, when the server gives one; otherwise it keeps what the tool sent ([architecture](architecture.md#context-size-per-turn)). |
| `RawSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name or `opencode.tool.name`. |
| `RawSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `RawSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | Optional ISO start timestamp. |

## copilot

Copilot ingests over OTLP through `CopilotAdapter` (`OtlpSpan`, `OtlpLog`, `OtlpMetric`, `RawSpan`), converting inclusive input counts into disjoint token classes and marking unexported `reasoning` or absent content buckets as unmeasurable.

For OTLP span mapping into static collector DTOs, `CopilotSpanMapper` maps `gen_ai.tool.name` spans to `tool.invoke` `CollectedRecord`s, `invoke_agent` operation or span-name spans to `agent.invoke` `CollectedRecord`s, and usage-bearing spans to `llm.invoke` `CollectedRecord`s with the cache-inclusive token convention, using the canonical session key order (`gen_ai.session.id`, `session.id`, then `copilot_chat.chat_session_id`), and drops unmapped attributes without storing `raw`. A counter-less Copilot `llm.invoke` span stores no token rows.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `OtlpSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace correlation identifier. |
| `OtlpSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span key (or quarantined span key). |
| `OtlpSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier. |
| `OtlpSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `OtlpSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `OtlpSpan` | `StartTimeUnixNano` | mapped | `record.started_at_utc` | Converted to ISO-8601 UTC `Timestamp`; raw nanosecond string is not persisted separately. |
| `OtlpSpan` | `EndTimeUnixNano` | mapped | `record_end.ended_at_utc` | End instant used for duration calculation and `record_end`. |
| `OtlpSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | ISO-8601 UTC start timestamp. |
| `OtlpSpan` | `DurationMs` | mapped | `record_reported_duration.duration_ms` | Rounded to non-negative integer milliseconds. |
| `OtlpSpan` | `Status` | mapped | nested: OtlpStatus | Normalized span status and error message. |
| `OtlpSpan` | `Attributes` | mapped | nested: RawSpan | Routed to `RawSpan.Attributes` for `CopilotAdapter` extraction. |
| `OtlpSpan` | `Resource` | mapped | `source.locator`, `quarantined_span_source.source` | `service.name` populates `source.locator`; remaining resource attributes are dropped after attribution. |
| `OtlpSpan` | `Scope` | mapped | nested: OtlpScope | Decoded instrumentation scope; dropped from relational persistence. |
| `OtlpStatus` | `Code` | mapped | `record.status` | Normalized lowercase status (`unset`, `ok`, `error`). |
| `OtlpStatus` | `Message` | mapped | `record_error.message` | Persisted when status indicates an error. |
| `OtlpScope` | `Name` | dropped | — | Instrumentation scope name has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpScope` | `Version` | dropped | — | Instrumentation scope version has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpLog` | `LogId` | dropped | — | Legacy `pending_logs`/`quarantined_logs`/`enriched_logs` tables were removed per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `TraceId` | mapped | `record_trace.trace_id`, `ingest_problem_span.span_id` | Trace correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SpanId` | mapped | `record.span_id`, `ingest_problem_span.span_id` | Span correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SessionId` | mapped | `record_session_link.session_key`, `ingest_problem_session.session_id` | Session correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `Timestamp` | mapped | `record.started_at_utc`, `ingest_problem_timestamp.timestamp_utc` | Log event timestamp mapped on collector DTOs or diagnostics. |
| `OtlpLog` | `Body` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `ingest_problem.message` | Mapped on receipt into typed collector parts or `ingest_problem`; raw payload is discarded per DD-10. |
| `OtlpLog` | `Attributes` | dropped | — | Unstructured OTLP log `attributes_json` is dropped per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `Resource` | mapped | `source.locator` | `service.name` identifies source; remaining `resource_json` is dropped per DD-10. |
| `OtlpLog` | `Scope` | dropped | — | OTLP log instrumentation scope is not persisted in `RelationalSchemaCatalog` per DD-10. |
| `OtlpMetric` | `Name` | mapped | `metric_point.name` | Metric instrument name. |
| `OtlpMetric` | `Description` | dropped | — | Human-readable metric description has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `Unit` | mapped | `metric_point_unit.unit` | Metric unit string when present. |
| `OtlpMetric` | `Kind` | mapped | `metric_point.kind` | Metric kind (`gauge`, `sum`, `histogram`, etc.). |
| `OtlpMetric` | `AggregationTemporality` | mapped | `metric_point_temporality.aggregation_temporality` | OTLP temporality enum integer. |
| `OtlpMetric` | `IsMonotonic` | dropped | — | Sum monotonicity flag has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `DataPoints` | mapped | nested: OtlpMetricDataPoint | Normalized data points persisted under `metric_point.*`. |
| `OtlpMetric` | `Resource` | mapped | `metric_point_source.source` | `service.name` populates `metric_point_source.source`; `resource_json` was removed per `LegacyTableReplacementMap`. |
| `OtlpMetric` | `Scope` | dropped | — | `scope_json` on `metric_point` was removed per `LegacyTableReplacementMap` because it was written and never read. |
| `OtlpMetricDataPoint` | `Attributes` | dropped | — | `attributes_json` on `metric_point` was removed per `LegacyTableReplacementMap`; attributes fold into `metric_point.point_key`. |
| `OtlpMetricDataPoint` | `TimeUnixNano` | mapped | `metric_point_time.time_unix_nano`, `metric_point_timestamp.timestamp_utc` | Observation timestamp in nanoseconds and UTC ISO string. |
| `OtlpMetricDataPoint` | `StartTimeUnixNano` | mapped | `metric_point_start_time.start_time_unix_nano` | Cumulative window start timestamp in nanoseconds. |
| `OtlpMetricDataPoint` | `Value` | mapped | `metric_point_value.value` | Gauge/sum scalar value. |
| `OtlpMetricDataPoint` | `Count` | mapped | `metric_point_count.point_count` | Histogram observation count. |
| `OtlpMetricDataPoint` | `Sum` | mapped | `metric_point_sum.point_sum` | Histogram observation sum. |
| `RawSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span identifier. |
| `RawSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace identifier when present. |
| `RawSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier when present. |
| `RawSpan` | `Source` | mapped | `source.locator`, `quarantined_span_source.source` | Emitting `service.name` (or `otlp` fallback). |
| `RawSpan` | `Attributes` | mapped | `record_model.model_id`, `record_session_link.session_key`, `record_token_count.token_count`, `content_part_text.part_text`, `content_part_server.server_name`, `content_part_reported_tokens.token_count`, `record_reported_context_window.context_window`, `record_reported_context_window.window_source` | `CopilotAdapter` extracts inclusive `gen_ai.*`/`copilot_chat.*` usage, messages, system instructions, rules, skills, and tool definitions; unmapped/PII keys are dropped. `copilot_chat.request.max_prompt_tokens`, when positive, is stored as the turn's reported context size with that key as its source. |
| `RawSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `RawSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `RawSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | Optional ISO start timestamp. |

## copilot-cli

Copilot CLI ingests local `~/.copilot/session-state/<id>/events.jsonl` session journals via `CopilotCliJournalReader` and `CopilotCliMapper` into `CollectedBatch` (`CopilotCliJournalDocument`, `CopilotCliJournalEvent`, `CopilotCliContextInfo`, `CopilotCliToolRequest`, `CopilotCliJournalProblem`). Draft `pending-session:*` journals are skipped, and every `assistant.message` emits an `llm.invoke` record even when `outputTokens` is absent (omitting the `TokenClass.Output` row rather than synthesizing zero).

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `CopilotCliJournalDocument` | `SessionId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key` | Native session id from `session.start` or parent directory name. |
| `CopilotCliJournalDocument` | `IsPendingSession` | dropped | — | Draft-session filter flag causing `pending-session:*` journals to be skipped without persistence. |
| `CopilotCliJournalDocument` | `InitialModel` | mapped | `record_model.model_id` | Initial model from `session.start` (`selectedModel`/`model`), active until `session.model_change`. |
| `CopilotCliJournalDocument` | `CopilotVersion` | dropped | — | Copilot CLI version string from `session.start` has no column on `session` or `record` in `RelationalSchemaCatalog`. |
| `CopilotCliJournalDocument` | `Title` | mapped | `session_title.title` | Optional session title extracted from session events. |
| `CopilotCliJournalDocument` | `InitialContext` | mapped | nested: CopilotCliContextInfo | Initial workspace snapshot from `session.start`. |
| `CopilotCliJournalDocument` | `Events` | mapped | nested: CopilotCliJournalEvent | Ordered journal events processed by `CopilotCliMapper`. |
| `CopilotCliJournalDocument` | `ParseProblems` | mapped | nested: CopilotCliJournalProblem | Non-fatal line-level JSONL parse diagnostics emitted as `ingest_problem` rows. |
| `CopilotCliJournalEvent` | `LineNumber` | mapped | `record.span_id`, `ingest_problem_location.location` | 1-based JSONL line number used for deterministic span disambiguation and diagnostic locators. |
| `CopilotCliJournalEvent` | `EventType` | mapped | `record.op`, `record.name`, `tool_call_outcome.succeeded`, `record_end.ended_at_utc`, `record_skill_invocation.skill_name`, `agent_invocation.agent_name`, `agent_invocation_spawn.spawning_record_id`, `agent_invocation_outcome.succeeded`, `agent_invocation_error.message`, `record_parent.parent_span_id` | Discriminates `session.start`, `system.message`, `user.message`, `assistant.reasoning`, `assistant.message` (`llm.invoke`), `tool.execution_start`, `tool.execution_complete` (`tool.invoke` with optional `record_end` and `tool_call_outcome`), `skill.invoked` (`record_skill_invocation`), `subagent.started`/`subagent.completed`/`subagent.failed` (`agent.invoke` parented to the `tool.invoke` named by `data.toolCallId` per DD-8; `subagent.selected` is dropped as a legacy sticky label with no spawning call), `session.model_change`, and context changes. |
| `CopilotCliJournalEvent` | `EventId` | mapped | `record.span_id` | Fallback native event identifier when `MessageId` is absent. |
| `CopilotCliJournalEvent` | `ParentId` | dropped | — | Journal event parent UUID links raw JSONL events rather than normalized `record_parent` span relationships. |
| `CopilotCliJournalEvent` | `Timestamp` | mapped | `record.started_at_utc` | ISO-8601 UTC event timestamp. |
| `CopilotCliJournalEvent` | `AgentId` | mapped | `record_agent_instance.agent_instance_id` | Subagent identifier isolating subagent prompts, reasoning, and messages from the root agent. |
| `CopilotCliJournalEvent` | `SessionId` | mapped | `session.native_session_id`, `record_session_link.session_key` | Native session identifier carried on `session.start` or journal events. |
| `CopilotCliJournalEvent` | `MessageId` | mapped | `record.span_id` | Primary native anchor for deterministic `synth:copilot-cli:<session>:<messageId>` record identity. |
| `CopilotCliJournalEvent` | `Content` | mapped | `content_part.bucket`, `content_part.position`, `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `content_part_truncation.original_utf8_bytes` | Measured via `ToolContentMeasurer` into `system_prompt`, `user_message`, `reasoning`, or `conversation_history` parts (JSON documents withheld). |
| `CopilotCliJournalEvent` | `ReasoningText` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes` | Inline reasoning payload mapped to `reasoning` bucket (`role = assistant`). |
| `CopilotCliJournalEvent` | `Model` | mapped | `record_model.model_id` | Model identifier updated on `session.start`/`session.model_change` or overridden per `assistant.message`. |
| `CopilotCliJournalEvent` | `PreviousModel` | dropped | — | Transition metadata on `session.model_change`; only the active `Model` is stored on `record_model`. |
| `CopilotCliJournalEvent` | `InputTokens` | mapped | `record_token_count.token_count` | Fresh input token count when reported (`token_class = input`). |
| `CopilotCliJournalEvent` | `OutputTokens` | mapped | `record_token_count.token_count` | Output token count when present (`token_class = output`); omitted on Copilot CLI 1.0.81+ leaving no `output` token row. |
| `CopilotCliJournalEvent` | `CacheReadTokens` | mapped | `record_token_count.token_count` | Cache-read token count when reported (`token_class = cache_read`). |
| `CopilotCliJournalEvent` | `CacheWriteTokens` | mapped | `record_token_count.token_count` | Cache-write token count when reported (`token_class = cache_write`). |
| `CopilotCliJournalEvent` | `ReasoningTokens` | mapped | `record_token_count.token_count` | Reasoning token count when reported (`token_class = reasoning`). |
| `CopilotCliJournalEvent` | `DurationMs` | mapped | `record_reported_duration.duration_ms`, `record_end.ended_at_utc` | Non-negative duration in milliseconds when reported; derives `record_end`. |
| `CopilotCliJournalEvent` | `DeclaredContextWindow` | mapped | `record_declared_context_window.declared_context_window` | Explicit context window limit declared on session/context events. |
| `CopilotCliJournalEvent` | `PromptSize` | mapped | `record_reported_context_window.context_window`, `record_reported_context_window.window_source` | `session.usage_record` `data.usage.maxPromptTokens`, stored on the replies of the same agent and model that follow it. |
| `CopilotCliJournalEvent` | `Title` | mapped | `session_title.title` | Session title update carried on session/info events. |
| `CopilotCliJournalEvent` | `Context` | mapped | nested: CopilotCliContextInfo | Workspace context snapshot carried on `session.start` or context-change events. |
| `CopilotCliJournalEvent` | `ToolRequests` | mapped | nested: CopilotCliToolRequest | Correlates `toolRequests[]` with `tool.execution_start` and `tool.execution_complete` into child `tool.invoke` spans parented to the requesting `llm.invoke` (with JSON-document results retaining `tool_call_result_size` only, incomplete tools omitting `record_end` and `tool_call_outcome`, and MCP metadata populating `tool_call_mcp`) and extracts invoked skills into `record_skill_invocation`. |
| `CopilotCliJournalEvent` | `ModelMetrics` | mapped | nested: CopilotCliModelUsage | Per-model token snapshots from `session.shutdown` `modelMetrics` (array, single-object, or model-keyed object forms) emitted as ordered `session_model_usage` snapshots. |
| `CopilotCliModelUsage` | `Model` | mapped | `session_model_usage.model_id` | Model identifier for the usage snapshot, falling back to the session model when the entry omits it; entries without any resolvable model are skipped. |
| `CopilotCliModelUsage` | `InputTokens` | mapped | `session_model_usage.token_count` | Shutdown input stored as fresh, cache-exclusive input (`token_class = input`); absent counts emit no row. Each shutdown leg restates cumulative per-model counters, and `ReportedSessionUsage.Resolve` reads the latest per model and class (a counter that goes down is a reset and the totals are not measured). |
| `CopilotCliModelUsage` | `OutputTokens` | mapped | `session_model_usage.token_count` | Generated output token count (`token_class = output`); absent counts emit no row. |
| `CopilotCliModelUsage` | `CacheReadTokens` | mapped | `session_model_usage.token_count` | Prompt-cache read token count (`token_class = cache_read`); absent counts emit no row. |
| `CopilotCliModelUsage` | `CacheWriteTokens` | mapped | `session_model_usage.token_count` | Prompt-cache creation/write token count (`token_class = cache_write`, accepting `cacheCreationTokens`); absent counts emit no row. |
| `CopilotCliModelUsage` | `ReasoningTokens` | mapped | `session_model_usage.token_count` | Reasoning token count (`token_class = reasoning`); absent counts emit no row. |
| `CopilotCliContextInfo` | `WorkingDirectory` | mapped | `session_workspace.working_directory` | Active working directory (`cwd`) merged across context-change events. |
| `CopilotCliContextInfo` | `Repository` | mapped | `session_repository.repo_name` | Active repository name (`repository`, falling back to `GitRoot` folder name). |
| `CopilotCliContextInfo` | `Branch` | mapped | `session_branch.branch_name` | Active git branch merged across context-change events. |
| `CopilotCliContextInfo` | `GitRoot` | mapped | `session_repository.repo_name` | Supplies repository folder name fallback when `Repository` is absent. |
| `CopilotCliToolRequest` | `ToolCallId` | mapped | `tool_call.call_id`, `record_parent.parent_span_id` | Correlates `toolRequests[]` with `tool.execution_start` and `tool.execution_complete` into child `tool.invoke` spans linked to the requesting `assistant.message`. |
| `CopilotCliToolRequest` | `Name` | mapped | `tool_call.tool_name`, `record.name`, `tool_call_mcp.server_name`, `tool_call_mcp.server_tool_name` | Invoked tool name on `tool_call` and `tool.invoke` record (with `mcp__<server>__<tool>` or explicit MCP metadata populating `tool_call_mcp`; `skill` requests also populate `record_skill_invocation`). |
| `CopilotCliToolRequest` | `SkillName` | mapped | `record_skill_invocation.skill_name` | Invoked skill identifier extracted from `skill` tool requests and `skill.invoked` events (deduplicated per `llm.invoke` record). |
| `CopilotCliJournalProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | 1-based line number appended to problem key and locator. |
| `CopilotCliJournalProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code (`COPILOT_CLI_MALFORMED_LINE`). |
| `CopilotCliJournalProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message. |

## copilot-vscode

Copilot VS Code ingests local VS Code `chatSessions` append/edit journals (`kind: 0/1/2`) and JSON session snapshots via `CopilotVscodeMapper` into `CollectedBatch` (`CopilotVscodeJournalDocument`, `CopilotVscodeRequest`, `CopilotVscodeToolCall`, `CopilotVscodeJournalProblem`). Each request emits an `llm.invoke` record carrying cumulative prior user messages and assistant responses plus the current user message and `modeInstructions` (excluding the current request's own response), along with child `tool.invoke` records from `result.metadata.toolCallRounds`.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `CopilotVscodeJournalDocument` | `SessionId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key` | Native session id from `sessionId`, falling back to journal file stem or source digest. |
| `CopilotVscodeJournalDocument` | `CreationDate` | mapped | `record.started_at_utc` | Session creation timestamp used as fallback when a request omits `timestamp`. |
| `CopilotVscodeJournalDocument` | `JournalVersion` | dropped | — | Journal format version integer (`version`) has no column on `session` or `record` in `RelationalSchemaCatalog`. |
| `CopilotVscodeJournalDocument` | `Requests` | mapped | nested: CopilotVscodeRequest | Reconstructed ordered requests from `requests[]`. |
| `CopilotVscodeJournalDocument` | `ParseProblems` | mapped | nested: CopilotVscodeJournalProblem | Non-fatal line-level JSONL parse diagnostics emitted as `ingest_problem` rows. |
| `CopilotVscodeRequest` | `RequestIndex` | mapped | `record.span_id` | Zero-based index used for fallback `request-<index>` identity and duplicate `RequestId` disambiguation. |
| `CopilotVscodeRequest` | `RequestId` | mapped | `record.span_id` | Primary native anchor for deterministic `synth:copilot-vscode:<session>:<requestId>` record identity. |
| `CopilotVscodeRequest` | `Timestamp` | mapped | `record.started_at_utc` | ISO-8601 UTC request start timestamp (epoch numbers and ISO strings normalized). |
| `CopilotVscodeRequest` | `ModelId` | mapped | `record_model.model_id` | Fallback model identifier after stripping leading `copilot/` prefix when `ResolvedModel` is absent. |
| `CopilotVscodeRequest` | `ResolvedModel` | mapped | `record_model.model_id` | Primary resolved model identifier from `result.metadata.resolvedModel`. |
| `CopilotVscodeRequest` | `AgentId` | mapped | `record_agent_instance.agent_instance_id` | Agent identifier from `result.metadata.agentId`. |
| `CopilotVscodeRequest` | `UserMessage` | mapped | `content_part.bucket`, `content_part.position`, `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `content_part_truncation.original_utf8_bytes`, `record_correction.span_id`, `record_correction_rule.correction_rule` | Measured via `ToolContentMeasurer` into `conversation_history` (`role = user`) and scanned for user-correction rules. |
| `CopilotVscodeRequest` | `ResponseText` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name` | Assistant reply emitted into subsequent requests' `conversation_history` (`role = assistant`) and excluded from its own request. |
| `CopilotVscodeRequest` | `ModeInstructions` | mapped | `content_part.bucket`, `content_part.position`, `content_part_text.part_text`, `content_part_withheld.utf8_bytes` | Deduplicated `modeInstructions` measured via `ToolContentMeasurer` into `instruction_context`. |
| `CopilotVscodeRequest` | `PromptTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Input prompt token count (`token_class = input`, `direction = input`) from `result.metadata.promptTokens`. |
| `CopilotVscodeRequest` | `MetadataOutputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Primary output token count (`token_class = output`, `direction = output`) from `result.metadata.outputTokens`. |
| `CopilotVscodeRequest` | `CompletionTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Fallback output token count (`token_class = output`, `direction = output`) when `MetadataOutputTokens` is absent or zero. |
| `CopilotVscodeRequest` | `ContextWindow` | mapped | `record_reported_context_window.context_window`, `record_reported_context_window.window_source` | `modelConfiguration.contextSize` of the request, else `maxInputTokens` of the selected model when it is the request's own model, and never for the automatic choice. |
| `CopilotVscodeRequest` | `ToolCalls` | mapped | nested: CopilotVscodeToolCall | Tool invocations extracted from `result.metadata.toolCallRounds` into child `tool.invoke` spans and `record_skill_invocation.skill_name`. |
| `CopilotVscodeToolCall` | `CallId` | mapped | `tool_call.call_id` | Native tool call correlation identifier (or `tool-<index>` fallback). |
| `CopilotVscodeToolCall` | `ToolName` | mapped | `tool_call.tool_name`, `record.name` | Invoked tool name on child `tool.invoke` span. |
| `CopilotVscodeToolCall` | `RawArgumentsText` | mapped | `tool_call_input_size.utf8_bytes`, `tool_call_input_size.characters`, `tool_call_input_fingerprint.sha256`, `tool_call_input_text.text`, `tool_call_input_truncation.original_utf8_bytes` | Measured via `ToolContentMeasurer` with JSON payloads withheld to size + SHA-256 fingerprint. |
| `CopilotVscodeJournalProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | 1-based line number appended to problem key and locator. |
| `CopilotVscodeJournalProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code (`COPILOT_VSCODE_MALFORMED_LINE`). |
| `CopilotVscodeJournalProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message. |

## antigravity

Antigravity ingests over OTLP through `AntigravityAdapter` (`OtlpSpan`, `OtlpLog`, `OtlpMetric`, `RawSpan`), claiming spans carrying `gen_ai.agent.name = "antigravity"` ahead of `GeminiAdapter`, converting inclusive counts, and mapping `gemini.usage.thoughts_tokens` to reasoning tokens while leaving `cache_creation` unexported. Local `.gemini/antigravity/brain/<conversationId>/.system_generated/logs/transcript.jsonl` transcripts are mapped by `AntigravityTranscriptMapper` (`PLANNER_RESPONSE.tool_calls` to child `tool.invoke` spans and `view_file` `SKILL.md` reads to `record_skill_invocation.skill_name`; native transcript DTOs are documented under `## antigravity-cli`).

For OTLP span mapping into static collector DTOs, `AntigravitySpanMapper` parses `OtlpSpan` attributes via `OtlpSpanNative` with no allowlist filter: usage-bearing spans map to `llm.invoke` `CollectedRecord`s with the cache-inclusive token convention (`cache_creation` forced to `0` and unexported, mirroring `AntigravityAdapter`), a present `gen_ai.usage.reasoning_tokens` value, including an explicit zero, wins over `gemini.usage.thoughts_tokens`, `gen_ai.tool.name` spans map to `tool.invoke`, and `invoke_agent` operation/name spans map to `agent.invoke`, mirroring `CanonAdapters.CanonicalOp`. Canonical session (`gen_ai.session.id`, `session.id`), model (`gen_ai.response.model`, `gen_ai.request.model`, `model`), cost (`gen_ai.usage.cost`), status, tool, agent, and part keys flow through `OtlpSpanNative`; unmapped attributes never reach DTOs structurally. A counter-less Antigravity model span stores no token rows. Negative token decompositions surface as `ingest_problem` rows; malformed OTLP payloads surface as `MALFORMED_OTLP_PAYLOAD` problems.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `OtlpSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace correlation identifier. |
| `OtlpSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span key (or quarantined span key). |
| `OtlpSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier. |
| `OtlpSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `OtlpSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `OtlpSpan` | `StartTimeUnixNano` | mapped | `record.started_at_utc` | Converted to ISO-8601 UTC `Timestamp`; raw nanosecond string is not persisted separately. |
| `OtlpSpan` | `EndTimeUnixNano` | mapped | `record_end.ended_at_utc` | End instant used for duration calculation and `record_end`. |
| `OtlpSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | ISO-8601 UTC start timestamp. |
| `OtlpSpan` | `DurationMs` | mapped | `record_reported_duration.duration_ms` | Rounded to non-negative integer milliseconds. |
| `OtlpSpan` | `Status` | mapped | nested: OtlpStatus | Normalized span status and error message. |
| `OtlpSpan` | `Attributes` | mapped | nested: RawSpan | Routed to `RawSpan.Attributes` for `AntigravityAdapter` extraction. |
| `OtlpSpan` | `Resource` | mapped | `source.locator`, `quarantined_span_source.source` | `service.name` populates `source.locator`; remaining resource attributes are dropped after attribution. |
| `OtlpSpan` | `Scope` | mapped | nested: OtlpScope | Decoded instrumentation scope; dropped from relational persistence. |
| `OtlpStatus` | `Code` | mapped | `record.status` | Normalized lowercase status (`unset`, `ok`, `error`). |
| `OtlpStatus` | `Message` | mapped | `record_error.message` | Persisted when status indicates an error. |
| `OtlpScope` | `Name` | dropped | — | Instrumentation scope name has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpScope` | `Version` | dropped | — | Instrumentation scope version has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpLog` | `LogId` | dropped | — | Legacy `pending_logs`/`quarantined_logs`/`enriched_logs` tables were removed per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `TraceId` | mapped | `record_trace.trace_id`, `ingest_problem_span.span_id` | Trace correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SpanId` | mapped | `record.span_id`, `ingest_problem_span.span_id` | Span correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SessionId` | mapped | `record_session_link.session_key`, `ingest_problem_session.session_id` | Session correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `Timestamp` | mapped | `record.started_at_utc`, `ingest_problem_timestamp.timestamp_utc` | Log event timestamp mapped on collector DTOs or diagnostics. |
| `OtlpLog` | `Body` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `ingest_problem.message` | Mapped on receipt into typed collector parts or `ingest_problem`; raw payload is discarded per DD-10. |
| `OtlpLog` | `Attributes` | dropped | — | Unstructured OTLP log `attributes_json` is dropped per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `Resource` | mapped | `source.locator` | `service.name` identifies source; remaining `resource_json` is dropped per DD-10. |
| `OtlpLog` | `Scope` | dropped | — | OTLP log instrumentation scope is not persisted in `RelationalSchemaCatalog` per DD-10. |
| `OtlpMetric` | `Name` | mapped | `metric_point.name` | Metric instrument name. |
| `OtlpMetric` | `Description` | dropped | — | Human-readable metric description has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `Unit` | mapped | `metric_point_unit.unit` | Metric unit string when present. |
| `OtlpMetric` | `Kind` | mapped | `metric_point.kind` | Metric kind (`gauge`, `sum`, `histogram`, etc.). |
| `OtlpMetric` | `AggregationTemporality` | mapped | `metric_point_temporality.aggregation_temporality` | OTLP temporality enum integer. |
| `OtlpMetric` | `IsMonotonic` | dropped | — | Sum monotonicity flag has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `DataPoints` | mapped | nested: OtlpMetricDataPoint | Normalized data points persisted under `metric_point.*`. |
| `OtlpMetric` | `Resource` | mapped | `metric_point_source.source` | `service.name` populates `metric_point_source.source`; `resource_json` was removed per `LegacyTableReplacementMap`. |
| `OtlpMetric` | `Scope` | dropped | — | `scope_json` on `metric_point` was removed per `LegacyTableReplacementMap` because it was written and never read. |
| `OtlpMetricDataPoint` | `Attributes` | dropped | — | `attributes_json` on `metric_point` was removed per `LegacyTableReplacementMap`; attributes fold into `metric_point.point_key`. |
| `OtlpMetricDataPoint` | `TimeUnixNano` | mapped | `metric_point_time.time_unix_nano`, `metric_point_timestamp.timestamp_utc` | Observation timestamp in nanoseconds and UTC ISO string. |
| `OtlpMetricDataPoint` | `StartTimeUnixNano` | mapped | `metric_point_start_time.start_time_unix_nano` | Cumulative window start timestamp in nanoseconds. |
| `OtlpMetricDataPoint` | `Value` | mapped | `metric_point_value.value` | Gauge/sum scalar value. |
| `OtlpMetricDataPoint` | `Count` | mapped | `metric_point_count.point_count` | Histogram observation count. |
| `OtlpMetricDataPoint` | `Sum` | mapped | `metric_point_sum.point_sum` | Histogram observation sum. |
| `RawSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span identifier. |
| `RawSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace identifier when present. |
| `RawSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier when present. |
| `RawSpan` | `Source` | mapped | `source.locator`, `quarantined_span_source.source` | Emitting `service.name` (or `otlp` fallback). |
| `RawSpan` | `Attributes` | mapped | `record_model.model_id`, `record_session_link.session_key`, `record_token_count.token_count`, `content_part_text.part_text` | `AntigravityAdapter` extracts inclusive `gen_ai.*` usage, `gemini.usage.thoughts_tokens`, and canonical parts while dropping unmapped/PII keys. |
| `RawSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `RawSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `RawSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | Optional ISO start timestamp. |

## antigravity-cli

Antigravity CLI ingests local `.gemini/antigravity-cli/brain/<conversationId>/.system_generated/logs/transcript.jsonl` transcripts (`AntigravityTranscriptStep`, `AntigravityTranscriptToolCall`, `AntigravityTranscriptSegment`) and `cache/antigravity-statusline.jsonl` snapshots (`AntigravityStatusLineEntry`) via `AntigravityTranscriptMapper` (`AntigravityParseProblem` diagnostics). `PLANNER_RESPONSE` steps emit `llm.invoke` records with child `tool.invoke` spans for `tool_calls`, inferring `SKILL.md` reads from `view_file` only and withholding JSON object/array payloads; statusline snapshots collapse consecutive duplicate usage runs, skip non-final singletons, delta monotonic cumulative counters, reset on non-monotonic snapshots, and drop unmapped `cwd`, `session_id`, `display_name`, and `context_window_size` fields.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `AntigravityTranscriptStep` | `StepIndex` | mapped | `record.span_id` | Transcript `step_index` anchoring deterministic `synth:<harness>:<session>:step-<stepIndex>` record identity and `agy-step:` segmentation bounds. |
| `AntigravityTranscriptStep` | `StepType` | mapped | `record.op`, `record.name` | Discriminates `USER_INPUT`, `PLANNER_RESPONSE` (`llm.invoke`), and `GENERIC` tool result steps. |
| `AntigravityTranscriptStep` | `Source` | dropped | — | Native step source label (`USER_EXPLICIT`, `MODEL`, `SYSTEM`) has no column in `RelationalSchemaCatalog`; role is normalized onto `content_part_role.role_name`. |
| `AntigravityTranscriptStep` | `Status` | mapped | `record.status` | Maps `DONE`/`OK` to `ok`, `ERROR`/`FAILED` to `error`, and other states to `unspecified`. |
| `AntigravityTranscriptStep` | `CreatedAt` | mapped | `record.started_at_utc`, `record_end.ended_at_utc`, `record_reported_duration.duration_ms` | ISO-8601 UTC step timestamp used for parent start and paired single-call `GENERIC` end/duration. |
| `AntigravityTranscriptStep` | `Content` | mapped | `content_part.bucket`, `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `tool_call_result_text.text`, `tool_call_result_size.utf8_bytes`, `tool_call_result_truncation.original_utf8_bytes` | Measured via `ToolContentMeasurer` into `user_message`, `conversation_history`, or paired single-call `tool_result_content` (JSON documents withheld). |
| `AntigravityTranscriptStep` | `ToolCalls` | mapped | nested: AntigravityTranscriptToolCall | Tool invocations emitted as child `tool.invoke` records under the `PLANNER_RESPONSE` parent. |
| `AntigravityTranscriptToolCall` | `CallId` | mapped | `tool_call.call_id` | Explicit `call_id`/`id` or deterministic `step-<index>-call-<ordinal>` correlation identifier. |
| `AntigravityTranscriptToolCall` | `ToolName` | mapped | `tool_call.tool_name`, `tool_call_mcp.server_name`, `tool_call_mcp.server_tool_name` | Invoked tool name (`mcp__<server>__<tool>` splits into `tool_call_mcp`). |
| `AntigravityTranscriptToolCall` | `RawArgumentsJson` | mapped | `tool_call_input_size.utf8_bytes`, `tool_call_input_size.characters`, `tool_call_input_fingerprint.sha256` | Decoded arguments JSON object measured via `ToolContentMeasurer` with raw JSON withheld from `tool_call_input_text`. |
| `AntigravityTranscriptToolCall` | `InferredSkillName` | mapped | `record_skill_invocation.skill_name` | Parent directory skill name inferred exclusively from `view_file` targeting `SKILL.md`. |
| `AntigravityTranscriptSegment` | `Steps` | mapped | nested: AntigravityTranscriptStep | Transcript steps owned by one `agy-step:<last_step_index>` call segment. |
| `AntigravityTranscriptSegment` | `Covered` | dropped | — | Transient segment-coverage boolean gating whether transcript activity is attributed (`SegmentTranscript`) rather than stored in SQLite. |
| `AntigravityTranscriptSegment` | `Result` | mapped | `tool_call_result_text.text`, `tool_call_outcome.succeeded` | Paired `GENERIC` output attached when a segment holds exactly one tool call. |
| `AntigravityStatusLineEntry` | `Timestamp` | mapped | `record.started_at_utc` | Snapshot timestamp (`at` or `timestamp`, falling back to file mtime or import UTC). |
| `AntigravityStatusLineEntry` | `ConversationId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key`, `record.span_id` | Primary session and deterministic `synth:antigravity-statusline:<conversationId>:...` record anchor (JSON objects withheld). |
| `AntigravityStatusLineEntry` | `SessionId` | dropped | — | Optional secondary `session_id` / `sessionId` is redundant with `ConversationId` and has no separate column in `RelationalSchemaCatalog`. |
| `AntigravityStatusLineEntry` | `Model` | mapped | `record_model.model_id`, `record.name` | Resolved model identifier from scalar `model` or `model.id`/`model.display_name` (rejecting `"unknown"` and JSON objects). |
| `AntigravityStatusLineEntry` | `ModelDisplayName` | dropped | — | Human-readable `model.display_name` is used only as fallback when `model.id` is absent and is not persisted separately. |
| `AntigravityStatusLineEntry` | `InputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Billable or delta input token count (`token_class = input`). |
| `AntigravityStatusLineEntry` | `OutputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Aggregate billable or delta output token count (`token_class = output`). |
| `AntigravityStatusLineEntry` | `CacheCreationInputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Billable or delta cache-write token count (`token_class = cache_write`). |
| `AntigravityStatusLineEntry` | `CacheReadInputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Billable or delta cache-read token count (`token_class = cache_read`). |
| `AntigravityStatusLineEntry` | `ContextWindowSize` | mapped | `record_declared_context_window.declared_context_window` | Statusline `context_window.context_window_size`; ranked as declared. |
| `AntigravityStatusLineEntry` | `Cwd` | dropped | — | Unmapped workspace path `cwd` on raw statusline payloads is intentionally withheld and never persisted. |
| `AntigravityParseProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | 1-based JSONL line number recorded in non-fatal parse diagnostics. |
| `AntigravityParseProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code (`ANTIGRAVITY_MALFORMED_LINE`). |
| `AntigravityParseProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message containing no raw JSON payload. |

## gemini

`GeminiAdapter` decodes `OtlpSpan` / `RawSpan` payloads carrying `gen_ai.system = "gemini"` (without Antigravity or Copilot markers) and maps `gemini.usage.thoughts_tokens`, though `CanonSynth.ExcludedHarnessIds` and `CanonPricing.IsExcludedHarnessIdentity` exclude `gemini` from persisted coding-harness storage.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `OtlpSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace correlation identifier on decoded spans. |
| `OtlpSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span key (or quarantined when excluded as `excluded_harness`). |
| `OtlpSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier. |
| `OtlpSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `OtlpSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `OtlpSpan` | `StartTimeUnixNano` | mapped | `record.started_at_utc` | Converted to ISO-8601 UTC `Timestamp`; raw nanosecond string is not persisted separately. |
| `OtlpSpan` | `EndTimeUnixNano` | mapped | `record_end.ended_at_utc` | End instant used for duration calculation and `record_end`. |
| `OtlpSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | ISO-8601 UTC start timestamp. |
| `OtlpSpan` | `DurationMs` | mapped | `record_reported_duration.duration_ms` | Rounded to non-negative integer milliseconds. |
| `OtlpSpan` | `Status` | mapped | nested: OtlpStatus | Normalized span status and error message. |
| `OtlpSpan` | `Attributes` | mapped | nested: RawSpan | Routed to `RawSpan.Attributes` for `GeminiAdapter` extraction. |
| `OtlpSpan` | `Resource` | mapped | `source.locator`, `quarantined_span_source.source` | `service.name` populates `source.locator`; remaining resource attributes are dropped after attribution. |
| `OtlpSpan` | `Scope` | mapped | nested: OtlpScope | Decoded instrumentation scope; dropped from relational persistence. |
| `OtlpStatus` | `Code` | mapped | `record.status` | Normalized lowercase status (`unset`, `ok`, `error`). |
| `OtlpStatus` | `Message` | mapped | `record_error.message` | Persisted when status indicates an error. |
| `OtlpScope` | `Name` | dropped | — | Instrumentation scope name has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpScope` | `Version` | dropped | — | Instrumentation scope version has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpLog` | `LogId` | dropped | — | Legacy `pending_logs`/`quarantined_logs`/`enriched_logs` tables were removed per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `TraceId` | mapped | `record_trace.trace_id`, `ingest_problem_span.span_id` | Trace correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SpanId` | mapped | `record.span_id`, `ingest_problem_span.span_id` | Span correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SessionId` | mapped | `record_session_link.session_key`, `ingest_problem_session.session_id` | Session correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `Timestamp` | mapped | `record.started_at_utc`, `ingest_problem_timestamp.timestamp_utc` | Log event timestamp mapped on collector DTOs or diagnostics. |
| `OtlpLog` | `Body` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `ingest_problem.message` | Mapped on receipt into typed collector parts or `ingest_problem`; raw payload is discarded per DD-10. |
| `OtlpLog` | `Attributes` | dropped | — | Unstructured OTLP log `attributes_json` is dropped per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `Resource` | mapped | `source.locator` | `service.name` identifies source; remaining `resource_json` is dropped per DD-10. |
| `OtlpLog` | `Scope` | dropped | — | OTLP log instrumentation scope is not persisted in `RelationalSchemaCatalog` per DD-10. |
| `OtlpMetric` | `Name` | mapped | `metric_point.name` | Metric instrument name. |
| `OtlpMetric` | `Description` | dropped | — | Human-readable metric description has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `Unit` | mapped | `metric_point_unit.unit` | Metric unit string when present. |
| `OtlpMetric` | `Kind` | mapped | `metric_point.kind` | Metric kind (`gauge`, `sum`, `histogram`, etc.). |
| `OtlpMetric` | `AggregationTemporality` | mapped | `metric_point_temporality.aggregation_temporality` | OTLP temporality enum integer. |
| `OtlpMetric` | `IsMonotonic` | dropped | — | Sum monotonicity flag has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `DataPoints` | mapped | nested: OtlpMetricDataPoint | Normalized data points persisted under `metric_point.*`. |
| `OtlpMetric` | `Resource` | mapped | `metric_point_source.source` | `service.name` populates `metric_point_source.source`; `resource_json` was removed per `LegacyTableReplacementMap`. |
| `OtlpMetric` | `Scope` | dropped | — | `scope_json` on `metric_point` was removed per `LegacyTableReplacementMap` because it was written and never read. |
| `OtlpMetricDataPoint` | `Attributes` | dropped | — | `attributes_json` on `metric_point` was removed per `LegacyTableReplacementMap`; attributes fold into `metric_point.point_key`. |
| `OtlpMetricDataPoint` | `TimeUnixNano` | mapped | `metric_point_time.time_unix_nano`, `metric_point_timestamp.timestamp_utc` | Observation timestamp in nanoseconds and UTC ISO string. |
| `OtlpMetricDataPoint` | `StartTimeUnixNano` | mapped | `metric_point_start_time.start_time_unix_nano` | Cumulative window start timestamp in nanoseconds. |
| `OtlpMetricDataPoint` | `Value` | mapped | `metric_point_value.value` | Gauge/sum scalar value. |
| `OtlpMetricDataPoint` | `Count` | mapped | `metric_point_count.point_count` | Histogram observation count. |
| `OtlpMetricDataPoint` | `Sum` | mapped | `metric_point_sum.point_sum` | Histogram observation sum. |
| `RawSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span identifier. |
| `RawSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace identifier when present. |
| `RawSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier when present. |
| `RawSpan` | `Source` | mapped | `source.locator`, `quarantined_span_source.source` | Emitting `service.name` (or `otlp` fallback). |
| `RawSpan` | `Attributes` | mapped | `record_model.model_id`, `record_session_link.session_key`, `record_token_count.token_count`, `content_part_text.part_text` | `GeminiAdapter` extracts inclusive `gen_ai.*` usage, `gemini.usage.thoughts_tokens`, and canonical parts; `gemini` records are excluded from coding-harness storage. |
| `RawSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `RawSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `RawSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | Optional ISO start timestamp. |

## pi

Pi ingests from two paths: local Pi (`.pi/agent/sessions`) and Oh My Pi (`.omp/agent/sessions`) JSONL session transcripts via `PiMapper` (mapping `PiDocument`, `PiEntry`, `PiMessage`, `PiUsage`, `PiContentBlock`, `PiToolCall`, and `PiParseProblem` into `CollectedBatch`) and over OTLP through `PiAdapter` (`OtlpSpan`, `OtlpLog`, `OtlpMetric`, `RawSpan`), extracting `pi.tools.selected`, `pi.tools.snippets`, `pi.skills`, and `pi.context_files` into content buckets alongside exclusive usage counters. Pi OTLP spans are mapped to collector DTOs by `PiSpanMapper` (`dash/server/KyberDash.Data/Harnesses/Otlp/PiSpanMapper.cs`): usage-bearing spans map to `llm.invoke` with the cache-exclusive convention, a counter-less Pi `llm.invoke` span stores no token rows, `gen_ai.tool.name` spans map to `tool.invoke`, and `invoke_agent` spans map to `agent.invoke`; `pi.tools.selected`/`pi.tools.snippets` map to `tool_definitions` parts and `pi.skills`/`pi.context_files` map to `instruction_context` parts; and Gemini-attributed spans (`gen_ai.system == "gemini"` or any `gemini.*` attribute) are excluded so they yield zero stored records.

In `PiMapper`, each JSONL line maps to `CollectedSession`, `CollectedRecord` (`llm.invoke` parent turns and child `tool.invoke` spans), `CollectedContentPart`, `CollectedToolCall`, `CollectedCost`, `CollectedRecordSignals`, and `CollectedProblem`:

- `PiDocument` / `PiEntry`: `SessionId` (`session.id`, falling back to transcript file stem) maps to `session.session_id`, `session.native_session_id`, and `record_session_link.session_key`; `WorkingDirectory` (`session.cwd`) maps to `session_workspace.working_directory`; `Title` (OMP `title` entry) maps to `session_title.title`; `Timestamp` (`entry.timestamp`, falling back to pending user `entry.timestamp` / `attribution.timestamp`, then `session.timestamp`) maps to `record.started_at_utc` (assistant turns without any timestamp are dropped); `Id` and `EntryType` govern anchor identity (`record.span_id`) and dispatch (`session`, `title`, `model_change`, `message`), while unrecognized JSONL entry types are ignored per the Pi/OMP JSONL format.
- `PiMessage`: `ResponseId` (with `PiEntry.Id`, `PiEntry.Timestamp`, and line number fallbacks) seeds deterministic `record.span_id` (`synth:<harness>:<session>:<anchor>`) and per-file deduplication; `Role` maps to `content_part_role.role_name` (`user` / `assistant`) and gates `CanonFindings.DetectUserCorrection` (`record_correction_rule.correction_rule`); `Model` resolves against `model_change` (`gpt-5` fallback) into `record_model.model_id` and `record.name`; `AttributionTimestampMs` supplies Unix-millisecond timestamp fallback on `user` messages.
- `PiUsage`: `InputTokens` (`usage.input`), `OutputTokens` (`usage.output`), `CacheReadTokens` (`usage.cacheRead`), and `CacheWriteTokens` (`usage.cacheWrite`) map conditionally to `record_token_count.token_count` (`input`, `output`, `cache_read`, `cache_write`) and `record_reported_total.token_count` (`input` sum and `output`), skipping zero-token turns (`input == 0 && output == 0`); `ReportedCostUsd` (`usage.cost.total`) maps to `record_reported_cost.amount` (`currency = "USD"`) when strictly positive and finite, treating zero/absent costs as unreported so published-rate calculation applies.
- `PiContentBlock` / `PiToolCall`: `text` blocks (and string `content`) map through `ToolContentMeasurer` to `content_part_text.part_text` or `content_part_withheld` (`user_message` and `conversation_history` buckets); `toolCall` blocks normalize tool names (`bash -> Bash`, `read -> Read`, `edit -> Edit`, `write -> Write`, `glob -> Glob`, `grep -> Grep`, `task`/`dispatch_agent -> Agent`, `fetch -> WebFetch`, `search -> WebSearch`, `todo -> TodoWrite`, `patch -> Patch`), reclassify `read` calls whose `Path` or `FilePath` targets `SKILL.md` or `skill://<name>` into `record_skill_invocation.skill_name` and `tool_call.tool_name = "Skill"`, and measure `RawInputText` via `ToolContentMeasurer` into child `tool.invoke` spans (`tool_call.call_id`, `tool_call_input_*`); `Command` is parsed on `PiToolCall` DTOs and measured inside `RawInputText` without a separate column.
- `PiParseProblem`: `LineNumber`, `Code` (`PI_MALFORMED_LINE`), and `Message` map to `ingest_problem.problem_key`, `ingest_problem_location.location`, `ingest_problem.code`, and `ingest_problem.message` (`warning`).

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `OtlpSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace correlation identifier. |
| `OtlpSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span key (or quarantined span key). |
| `OtlpSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier. |
| `OtlpSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `OtlpSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `OtlpSpan` | `StartTimeUnixNano` | mapped | `record.started_at_utc` | Converted to ISO-8601 UTC `Timestamp`; raw nanosecond string is not persisted separately. |
| `OtlpSpan` | `EndTimeUnixNano` | mapped | `record_end.ended_at_utc` | End instant used for duration calculation and `record_end`. |
| `OtlpSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | ISO-8601 UTC start timestamp. |
| `OtlpSpan` | `DurationMs` | mapped | `record_reported_duration.duration_ms` | Rounded to non-negative integer milliseconds. |
| `OtlpSpan` | `Status` | mapped | nested: OtlpStatus | Normalized span status and error message. |
| `OtlpSpan` | `Attributes` | mapped | nested: RawSpan | Routed to `RawSpan.Attributes` for `PiAdapter` extraction. |
| `OtlpSpan` | `Resource` | mapped | `source.locator`, `quarantined_span_source.source` | `service.name` populates `source.locator`; remaining resource attributes are dropped after attribution. |
| `OtlpSpan` | `Scope` | mapped | nested: OtlpScope | Decoded instrumentation scope; dropped from relational persistence. |
| `OtlpStatus` | `Code` | mapped | `record.status` | Normalized lowercase status (`unset`, `ok`, `error`). |
| `OtlpStatus` | `Message` | mapped | `record_error.message` | Persisted when status indicates an error. |
| `OtlpScope` | `Name` | dropped | — | Instrumentation scope name has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpScope` | `Version` | dropped | — | Instrumentation scope version has no normalized column in `RelationalSchemaCatalog`. |
| `OtlpLog` | `LogId` | dropped | — | Legacy `pending_logs`/`quarantined_logs`/`enriched_logs` tables were removed per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `TraceId` | mapped | `record_trace.trace_id`, `ingest_problem_span.span_id` | Trace correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SpanId` | mapped | `record.span_id`, `ingest_problem_span.span_id` | Span correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `SessionId` | mapped | `record_session_link.session_key`, `ingest_problem_session.session_id` | Session correlation when mapped to collector DTOs or diagnostics. |
| `OtlpLog` | `Timestamp` | mapped | `record.started_at_utc`, `ingest_problem_timestamp.timestamp_utc` | Log event timestamp mapped on collector DTOs or diagnostics. |
| `OtlpLog` | `Body` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `ingest_problem.message` | Mapped on receipt into typed collector parts or `ingest_problem`; raw payload is discarded per DD-10. |
| `OtlpLog` | `Attributes` | dropped | — | Unstructured OTLP log `attributes_json` is dropped per DD-10 (`LegacyTableReplacementMap`). |
| `OtlpLog` | `Resource` | mapped | `source.locator` | `service.name` identifies source; remaining `resource_json` is dropped per DD-10. |
| `OtlpLog` | `Scope` | dropped | — | OTLP log instrumentation scope is not persisted in `RelationalSchemaCatalog` per DD-10. |
| `OtlpMetric` | `Name` | mapped | `metric_point.name` | Metric instrument name. |
| `OtlpMetric` | `Description` | dropped | — | Human-readable metric description has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `Unit` | mapped | `metric_point_unit.unit` | Metric unit string when present. |
| `OtlpMetric` | `Kind` | mapped | `metric_point.kind` | Metric kind (`gauge`, `sum`, `histogram`, etc.). |
| `OtlpMetric` | `AggregationTemporality` | mapped | `metric_point_temporality.aggregation_temporality` | OTLP temporality enum integer. |
| `OtlpMetric` | `IsMonotonic` | dropped | — | Sum monotonicity flag has no column in `metric_point` or its child tables. |
| `OtlpMetric` | `DataPoints` | mapped | nested: OtlpMetricDataPoint | Normalized data points persisted under `metric_point.*`. |
| `OtlpMetric` | `Resource` | mapped | `metric_point_source.source` | `service.name` populates `metric_point_source.source`; `resource_json` was removed per `LegacyTableReplacementMap`. |
| `OtlpMetric` | `Scope` | dropped | — | `scope_json` on `metric_point` was removed per `LegacyTableReplacementMap` because it was written and never read. |
| `OtlpMetricDataPoint` | `Attributes` | dropped | — | `attributes_json` on `metric_point` was removed per `LegacyTableReplacementMap`; attributes fold into `metric_point.point_key`. |
| `OtlpMetricDataPoint` | `TimeUnixNano` | mapped | `metric_point_time.time_unix_nano`, `metric_point_timestamp.timestamp_utc` | Observation timestamp in nanoseconds and UTC ISO string. |
| `OtlpMetricDataPoint` | `StartTimeUnixNano` | mapped | `metric_point_start_time.start_time_unix_nano` | Cumulative window start timestamp in nanoseconds. |
| `OtlpMetricDataPoint` | `Value` | mapped | `metric_point_value.value` | Gauge/sum scalar value. |
| `OtlpMetricDataPoint` | `Count` | mapped | `metric_point_count.point_count` | Histogram observation count. |
| `OtlpMetricDataPoint` | `Sum` | mapped | `metric_point_sum.point_sum` | Histogram observation sum. |
| `RawSpan` | `SpanId` | mapped | `record.span_id`, `quarantined_span.span_id` | Primary span identifier. |
| `RawSpan` | `TraceId` | mapped | `record_trace.trace_id` | Trace identifier when present. |
| `RawSpan` | `ParentSpanId` | mapped | `record_parent.parent_span_id` | Parent span identifier when present. |
| `RawSpan` | `Source` | mapped | `source.locator`, `quarantined_span_source.source` | Emitting `service.name` (or `otlp` fallback). |
| `RawSpan` | `Attributes` | mapped | `record_model.model_id`, `record_session_link.session_key`, `record_token_count.token_count`, `content_part_text.part_text` | `PiAdapter` extracts `pi.tools.selected`, `pi.tools.snippets`, `pi.skills`, `pi.context_files`, and exclusive `gen_ai.usage.*` counters; unmapped/PII keys are dropped. |
| `RawSpan` | `Name` | mapped | `record.name`, `quarantined_span_name.name` | Original span name. |
| `RawSpan` | `Kind` | mapped | `record.kind` | Normalized OTLP span kind. |
| `RawSpan` | `Timestamp` | mapped | `record.started_at_utc`, `quarantined_span_timestamp.timestamp_utc` | Optional ISO start timestamp. |

## cursor

Cursor ingests from two offline surfaces via `CursorMapper` into `CollectedBatch`: a JSON export of `cursorDiskKV` bubble rows (`CursorBubbleDocument` over `CursorBubbleRow`, mirroring the `BUBBLE_QUERY_BASE` projection in `cursor.ts`) and `cursor-agent` transcripts (`CursorTranscriptDocument` over `CursorTranscriptTurn`, covering both the JSONL and legacy text grammars). Every bubble turn (a user bubble with its following assistant bubbles) and every transcript turn emits one `llm.invoke` record (`RecordKind.Internal`); units attributed to the `cursor-agent` alias normalize to `cursor` via `NormalizeHarnessName`. The SQLite source attributes each composer to its workspace (D14): discovery reads every `workspaceStorage/<hash>/state.vscdb` `ItemTable` row `composer.composerData`, sets the unit's `CompanionKey` to that folder's `workspace.json`, and `CursorMapper` sets the session `Workspace.WorkingDirectory` from its `folder` `file:` URI. Live-SQLite-only derivations from `cursor.ts` (stream input, agent-stream tool attachment, results cache, paged scans, and cost calculation) have no offline input and are not persisted. Neither surface reports cost, and the published rate table does not cover Cursor, so a Cursor session shows no cost.

In `CursorMapper`, each turn maps to one `CollectedRecord`: a turn is a user bubble together with the assistant bubbles that follow it in the same composer (assistant bubbles before any user bubble form one leading turn). The record carries composer session linkage, usage summed over the turn's bubbles (harness-reported counts only; a side that reports none is not measured, and no count is derived from text length), the user text as a `user_message` part, and each assistant bubble's text as a `conversation_history` part; rows with no usage, no text and no length, timestamp-less rows, and multiline tool-call sub-composer keys are skipped. Each transcript turn maps to a `CollectedRecord` with measured content parts and no token counts, because a transcript turn reports none and tokens are not measured; transcripts with no recognizable turns emit an `ingest_problem` row instead of records.

Bubbles are read in time order (`createdAt`, then rowid), because Cursor writes a message again under a new rowid. Cursor
keeps a turn's model and its context size in different places:

- **Model.** Cursor names it on the user's message (`modelInfo.modelName`). A message Cursor sent itself
  (`isSimulatedMsg`, such as the end of a background task) and names no model keeps the model in use. The first message of
  a subagent conversation that names none takes the model the subagent was started with (`modelConfig.modelName` of
  `composerData:<composerId>`, read only when `subagentInfo` is present). After any other message without a model, or with
  `default`, the turn takes the first model one of its answers names, which the real store checked never has, and
  otherwise its model is unknown (`cursor-auto`).
- **Context size.** Cursor has one context meter per conversation: a size and the tokens in use. It copies the meter onto the
  next message when that message is sent (`contextWindowStatusAtCreation`), and keeps the latest reading on the
  conversation (`contextTokenLimit`, `contextTokensUsed`). The reading on a message is therefore that of the turns
  *before* it. The turns from one message the user sent to the next share one model, and the reading that ends them
  gives each its size. The size stays unknown when the model is unknown or comes only from an answer, when there is no reading, or when the meter did
  not move since those turns began, because it then still shows the model before.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `CursorBubbleRow` | `BubbleKey` | mapped | `record.span_id` | Row key seeds deterministic `synth` record identity under the composer session. |
| `CursorBubbleRow` | `InputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported input tokens summed over the turn's bubbles; absent or zero is not measured for `record_token_count`, never derived from text length. |
| `CursorBubbleRow` | `OutputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported output tokens summed over the turn's bubbles; absent or zero is not measured for `record_token_count`, never derived from text length. |
| `CursorBubbleRow` | `Model` | mapped | `record_model.model_id` | Raw model name on the user's message, with a `cursor-auto` display fallback when the turn's model is unknown; cost-model resolution is read-time. An answer's own model is used only when the message gives none, and gives no size. |
| `CursorBubbleRow` | `CreatedAt` | mapped | `record.started_at_utc` | ISO-8601 UTC bubble timestamp; rows without a parseable timestamp are skipped. |
| `CursorBubbleRow` | `RequestId` | mapped | `record.span_id` | Request anchor for deterministic record identity. |
| `CursorBubbleRow` | `UserText` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `record_correction.span_id`, `record_correction_rule.correction_rule` | Leading text excerpt measured through `ToolContentMeasurer` and scanned for user-correction rules. |
| `CursorBubbleRow` | `TextLength` | mapped | `record_token_count.token_count` | Full text length of the bubble. It is never converted into a token count, because KyberDash never shows a count the harness did not report; zero-length rows emit no record. |
| `CursorBubbleRow` | `BubbleType` | mapped | `content_part.bucket` | Value `1` starts a new turn with the row's text as the user message; any other value joins the open turn of the same composer as an assistant bubble. |
| `CursorBubbleRow` | `Simulated` | dropped | — | Tells a message Cursor sent itself from one the user sent, which decides whether the model in use is kept. |
| `CursorBubbleRow` | `OpeningContextLimit` | mapped | `record_reported_context_window.context_window`, `record_reported_context_window.window_source` | Size of the turns before this message. |
| `CursorBubbleRow` | `OpeningContextUsed` | dropped | — | Compared only, to tell whether the meter moved; the tokens in use are not stored. |
| `CursorBubbleRow` | `SubagentModel` | mapped | `record_model.model_id` | Model of a subagent's first turn when its message names none. |
| `CursorBubbleRow` | `ConversationContextLimit` | mapped | `record_reported_context_window.context_window`, `record_reported_context_window.window_source` | Size of the conversation's last turns. |
| `CursorBubbleRow` | `ConversationContextUsed` | dropped | — | Compared only, to tell whether the meter moved; the tokens in use are not stored. |
| `CursorBubbleDocument` | `Rows` | mapped | nested: CursorBubbleRow | Bubble rows in export order. |
| `CursorBubbleDocument` | `ParseProblems` | mapped | nested: CursorParseProblem | Non-fatal row-level parse diagnostics emitted as `ingest_problem` rows. |
| `CursorParseProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | 1-based row number, or 0 for document-level failures, appended to problem key and locator. |
| `CursorParseProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code for the failure. |
| `CursorParseProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message. |
| `CursorTranscriptTurn` | `UserMessage` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `record_correction.span_id`, `record_correction_rule.correction_rule` | User prompt measured through `ToolContentMeasurer` and scanned for user-correction rules. |
| `CursorTranscriptTurn` | `Body` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name` | Assistant reply measured through `ToolContentMeasurer`. |
| `CursorTranscriptTurn` | `Reasoning` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name` | Thinking lines measured through `ToolContentMeasurer` into the reasoning bucket. |
| `CursorTranscriptTurn` | `Tools` | dropped | — | Unstructured per-turn tool names carry no call ids, inputs, or results, so no `tool_call` rows are emitted. |
| `CursorTranscriptDocument` | `ConversationId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key` | UUID transcript stem, or a 16-character digest of the transcript path. |
| `CursorTranscriptDocument` | `Turns` | mapped | nested: CursorTranscriptTurn | Parsed user and assistant turns in transcript order. |
| `CursorTranscriptDocument` | `Recognized` | dropped | — | Transient parse-success flag; unrecognized transcripts emit an `ingest_problem` row instead of records. |
| `CursorTranscriptDocument` | `ParseProblems` | mapped | nested: CursorParseProblem | Non-fatal line-level parse diagnostics emitted as `ingest_problem` rows. |

## commandcode

CommandCode ingests local `~/.commandcode/projects/<slug>/<session-id>.jsonl` session transcripts via `CommandCodeMapper` into `CollectedBatch` (`CommandCodeDocument`, `CommandCodeEntry`, `CommandCodeMessage`, `CommandCodeUsage`, `CommandCodeContentBlock`, `CommandCodeToolCall`, and `CommandCodeParseProblem`). The format shares Pi's tree shape: a `session` header plus `model_change` and `message` entries, with usage carried on the assistant `message` entry (not the message object) following the AI SDK `totalUsage` convention where `inputTokens` includes both cache classes. Every assistant `message` entry carrying `usage` with a non-zero token class emits one usage-bearing `llm.invoke` record (`RecordKind.Internal`) with fresh input recovered as `inputTokens - cacheReadTokens - cacheWriteTokens`; each `tool_use` block emits a child `tool.invoke` span. Zero-token, usage-less, and timestampless assistant messages are skipped; a zero `costUsd` is treated as absent so published rates apply at read time.

In `CommandCodeMapper`, each assistant message maps to a `CollectedRecord` (`llm.invoke` parent plus child `tool.invoke` spans), `CollectedContentPart`, `CollectedToolCall`, and `CollectedRecordSignals`:

- `CommandCodeDocument` / `CommandCodeEntry`: `SessionId` (`session.id`, falling back to transcript file stem) maps to `session.session_id`, `session.native_session_id`, and `record_session_link.session_key`; `WorkingDirectory` (`session.cwd`) maps to `session_workspace.working_directory`; `Timestamp` (`entry.timestamp`, falling back to `session.timestamp`) maps to `record.started_at_utc` (assistant messages without any timestamp are dropped); `Id` seeds deterministic `record.span_id` (`synth:commandcode:<session>:<anchor>` with per-file deduplication); `EntryType` dispatches `session`, `model_change`, and `message` entries while unrecognized entry types are ignored.
- `CommandCodeMessage`: `Role` maps to `content_part_role.role_name` (`user` / `assistant`) and gates `CanonFindings.DetectUserCorrection` (`record_correction_rule.correction_rule`); `Model` (entry-level `model` or message-level `model`) resolves against `model_change` (`unknown` fallback) into `record_model.model_id` and `record.name`; string `content` becomes a single `text` block via the `normalizeContentBlocks` rule.
- `CommandCodeUsage`: `InputTokens` (`usage.inputTokens`, including cache classes) maps to fresh `input` plus `record_reported_total.token_count`; `OutputTokens`, `CacheReadTokens`, and `CacheWriteTokens` map conditionally to `record_token_count.token_count` (`output`, `cache_read`, `cache_write`); `ReportedCostUsd` (`usage.costUsd`) maps to `record_reported_cost.amount` (`currency = "USD"`) when strictly positive and finite, treating zero/absent costs as unreported so published-rate calculation applies.
- `CommandCodeContentBlock` / `CommandCodeToolCall`: `text` blocks map through `ToolContentMeasurer` to `content_part_text.part_text` or `content_part_withheld` (`user_message` and `conversation_history` buckets); `tool_use` blocks normalize tool names (`read_file -> Read`, `shell_command -> Bash`, `agent -> Agent`, and the remaining `commandcode.ts` `toolNameMap` entries, otherwise the raw name) and measure `RawInputText` via `ToolContentMeasurer` into child `tool.invoke` spans (`tool_call.call_id` falls back to `call-<index>` since `tool_use` blocks carry no native call id, plus `tool_call_input_*`); `SkillName` (`input.name` on `activate_skill` calls) populates `record_skill_invocation.skill_name`.
- `CommandCodeParseProblem`: `LineNumber`, `Code` (`COMMANDCODE_MALFORMED_LINE`), and `Message` map to `ingest_problem.problem_key`, `ingest_problem_location.location`, `ingest_problem.code`, and `ingest_problem.message` (`warning`).

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `CommandCodeDocument` | `SessionId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key` | Native session id from `session.id`, falling back to transcript file stem or a source digest. |
| `CommandCodeDocument` | `WorkingDirectory` | mapped | `session_workspace.working_directory` | Workspace directory from `session.cwd`, updated by later `session` entries. |
| `CommandCodeDocument` | `Entries` | mapped | nested: CommandCodeEntry | Ordered parsed entries processed by `CommandCodeMapper`. |
| `CommandCodeDocument` | `ParseProblems` | mapped | nested: CommandCodeParseProblem | Non-fatal line-level JSONL parse diagnostics emitted as `ingest_problem` rows. |
| `CommandCodeEntry` | `LineNumber` | mapped | `record.span_id`, `ingest_problem_location.location` | 1-based JSONL line number used for deterministic span disambiguation and diagnostic locators. |
| `CommandCodeEntry` | `EntryType` | mapped | `record.op`, `record.name`, `record.span_id` | Discriminates `session`, `model_change`, and `message` entries; unrecognized JSONL entry types are ignored. |
| `CommandCodeEntry` | `Id` | mapped | `record.span_id` | Primary native anchor for deterministic `synth:commandcode:<session>:<anchor>` record identity. |
| `CommandCodeEntry` | `Timestamp` | mapped | `record.started_at_utc` | ISO-8601 UTC entry timestamp with `session.timestamp` fallback; assistant messages without any timestamp are dropped. |
| `CommandCodeEntry` | `WorkingDirectory` | mapped | `session_workspace.working_directory` | Workspace directory carried on `session` entries. |
| `CommandCodeEntry` | `Model` | mapped | `record_model.model_id` | Entry-level model identifier overriding the `model_change` session model for that message. |
| `CommandCodeEntry` | `Message` | mapped | nested: CommandCodeMessage | Parsed message payload on `message` entries. |
| `CommandCodeEntry` | `Usage` | mapped | nested: CommandCodeUsage | Token and cost counters on assistant `message` entries; messages without `usage` emit no record. |
| `CommandCodeMessage` | `Role` | mapped | `content_part_role.role_name`, `record_correction.span_id`, `record_correction_rule.correction_rule` | `user` messages seed the pending prompt (replacing, not appending) and gate user-correction detection; `assistant` messages emit the `llm.invoke` record. |
| `CommandCodeMessage` | `Model` | mapped | `record_model.model_id` | Per-message model override taking precedence over the entry-level `Model` and the `model_change` session model. |
| `CommandCodeMessage` | `Blocks` | mapped | nested: CommandCodeContentBlock | Normalized content blocks extracted from `message.content` (arrays pass through, strings become one `text` block). |
| `CommandCodeUsage` | `InputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Total input tokens including cache classes (`token_class = input` carries fresh input after cache subtraction; `direction = input` carries the raw total). |
| `CommandCodeUsage` | `OutputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Output token count (`token_class = output`, `direction = output`) when present. |
| `CommandCodeUsage` | `CacheReadTokens` | mapped | `record_token_count.token_count` | Cache-read token count (`token_class = cache_read`) when present. |
| `CommandCodeUsage` | `CacheWriteTokens` | mapped | `record_token_count.token_count` | Cache-write token count (`token_class = cache_write`) when present. |
| `CommandCodeUsage` | `ReportedCostUsd` | mapped | `record_reported_cost.amount` | Harness-reported USD cost when strictly positive and finite; zero or absent costs stay unreported so published rates apply. |
| `CommandCodeContentBlock` | `BlockType` | mapped | `content_part.bucket`, `tool_call.tool_name` | Discriminates `text` blocks (content parts) from `tool_use` blocks (child `tool.invoke` spans); unknown block types are dropped. |
| `CommandCodeContentBlock` | `Text` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `content_part_truncation.original_utf8_bytes` | Measured via `ToolContentMeasurer` into `user_message` or `conversation_history` (`role = user` or `assistant`); JSON documents withheld. |
| `CommandCodeContentBlock` | `ToolCall` | mapped | nested: CommandCodeToolCall | Tool call payload on `tool_use` blocks. |
| `CommandCodeToolCall` | `Name` | mapped | `tool_call.tool_name`, `record.name` | Invoked tool name normalized through the `commandcode.ts` `toolNameMap` (raw name preserved when unmapped). |
| `CommandCodeToolCall` | `RawInputText` | mapped | `tool_call_input_size.utf8_bytes`, `tool_call_input_size.characters`, `tool_call_input_fingerprint.sha256`, `tool_call_input_text.text`, `tool_call_input_truncation.original_utf8_bytes` | Measured via `ToolContentMeasurer` with JSON payloads withheld to size + SHA-256 fingerprint. |
| `CommandCodeToolCall` | `SkillName` | mapped | `record_skill_invocation.skill_name` | Invoked skill identifier extracted from `input.name` on `activate_skill` calls (deduplicated per `llm.invoke` record). |
| `CommandCodeToolCall` | `SubagentType` | dropped | — | Per-call subagent-type label with no spawning call id, so no `agent.invoke` row is emitted per DD-8. |
| `CommandCodeToolCall` | `CommandText` | dropped | — | Shell command segments stay preserved inside the measured `tool_call_input` payload rather than a separate column. |
| `CommandCodeParseProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | 1-based line number appended to problem key and locator. |
| `CommandCodeParseProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code (`COMMANDCODE_MALFORMED_LINE`). |
| `CommandCodeParseProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message. |
## cline

Cline (VS Code extension) ingests local `tasks/<id>/ui_messages.json` task files via `ClineMapper` into `CollectedBatch` (`ClineTaskDocument`, `ClineUsageEntry`, `ClineParseProblem`). The first `user_feedback`/`text` message seeds the session user message (truncated to 500 characters); every `api_req_started` entry carrying input or output tokens emits one `llm.invoke` record (`RecordKind.Internal`) with harness-reported token rows and cost. The `api_conversation_history.json` sidecar is not supplied to the mapper, so the model always falls back to `cline-auto`, no workspace is recorded, and negative or non-finite costs are dropped rather than persisted.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `ClineTaskDocument` | `TaskId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key` | Task directory name from the `ui_messages.json` parent folder. |
| `ClineTaskDocument` | `UserMessage` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `record_correction.span_id`, `record_correction_rule.correction_rule` | First user message measured through `ToolContentMeasurer` onto the first record and scanned for user-correction rules. |
| `ClineTaskDocument` | `Entries` | mapped | nested: ClineUsageEntry | Usage-bearing `api_req_started` entries in file order. |
| `ClineTaskDocument` | `ParseProblems` | mapped | nested: ClineParseProblem | Non-fatal element-level parse diagnostics emitted as `ingest_problem` rows. |
| `ClineUsageEntry` | `Index` | mapped | `record.span_id` | Zero-based entry position seeding deterministic `synth:cline:<task>:req-<index>` record identity. |
| `ClineUsageEntry` | `Timestamp` | mapped | `record.started_at_utc` | Entry `ts` milliseconds (ISO strings accepted); invalid or absent values fall back to the unit timestamp. |
| `ClineUsageEntry` | `InputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported input tokens (`token_class = input`); entries with zero input and output tokens are skipped. |
| `ClineUsageEntry` | `OutputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported output tokens (`token_class = output`). |
| `ClineUsageEntry` | `CacheReadTokens` | mapped | `record_token_count.token_count` | Harness-reported cache-read tokens (`token_class = cache_read`). |
| `ClineUsageEntry` | `CacheWriteTokens` | mapped | `record_token_count.token_count` | Harness-reported cache-write tokens (`token_class = cache_write`). |
| `ClineUsageEntry` | `Cost` | mapped | `record_reported_cost.amount` | Harness-reported cost in USD; absent, negative, or non-finite costs emit no `record_reported_cost` row and read-time pricing applies. |
| `ClineParseProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | 1-based element ordinal, or 0 for document-level failures, appended to problem key and locator. |
| `ClineParseProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code (`CLINE_MALFORMED_LINE`). |
| `ClineParseProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message. |

## cline-cli

Cline CLI ingests local `sessions/<id>/<id>.messages.json` session files via `ClineMapper` into `CollectedBatch` (`ClineCliDocument`, `ClineCliMessage`, `ClineCliToolCall`, `ClineParseProblem`). The first user-role message seeds the session user message; every assistant message carrying usage metrics emits one `llm.invoke` record (`RecordKind.Internal`) with harness-reported token rows, cost only when metered, invoked skills, and child `tool.invoke` spans for `tool_use` blocks. The `<id>.json` metadata sidecar is not supplied to the mapper, so the model falls back to `unknown`, no workspace is recorded, and the session-usage rollup fallback cannot apply.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `ClineCliDocument` | `SessionId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key` | Messages file stem (minus `.messages.json`), falling back to the parent directory name. |
| `ClineCliDocument` | `UserMessage` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `record_correction.span_id`, `record_correction_rule.correction_rule` | First user-role message text measured through `ToolContentMeasurer` onto the first record and scanned for user-correction rules. |
| `ClineCliDocument` | `Messages` | mapped | nested: ClineCliMessage | Usage-bearing assistant messages in file order. |
| `ClineCliDocument` | `ParseProblems` | mapped | nested: ClineParseProblem | Non-fatal message-level parse diagnostics emitted as `ingest_problem` rows. |
| `ClineCliMessage` | `MessageId` | mapped | `record.span_id` | Native message identifier seeding deterministic `synth:cline-cli:<session>:<messageId>` record identity. |
| `ClineCliMessage` | `Timestamp` | mapped | `record.started_at_utc` | Message `ts` epoch milliseconds (seconds-resolution values promoted, ISO strings accepted); invalid or absent values fall back to the unit timestamp. |
| `ClineCliMessage` | `Model` | mapped | `record_model.model_id` | Model identifier from `modelInfo.id` (`unknown` fallback); cost-model resolution is read-time. |
| `ClineCliMessage` | `InputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported input tokens (`token_class = input`). |
| `ClineCliMessage` | `OutputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported output tokens (`token_class = output`). |
| `ClineCliMessage` | `CacheReadTokens` | mapped | `record_token_count.token_count` | Harness-reported cache-read tokens (`token_class = cache_read`). |
| `ClineCliMessage` | `CacheWriteTokens` | mapped | `record_token_count.token_count` | Harness-reported cache-write tokens (`token_class = cache_write`). |
| `ClineCliMessage` | `Cost` | mapped | `record_reported_cost.amount` | Harness-reported cost in USD, persisted only when `CostReported` is true; otherwise read-time pricing applies. |
| `ClineCliMessage` | `CostReported` | dropped | — | Presence flag gating `record_reported_cost` insertion; absence of a `record_reported_cost` row represents un-reported cost. |
| `ClineCliMessage` | `Tools` | mapped | nested: ClineCliToolCall | Tool invocations extracted from `tool_use` blocks into child `tool.invoke` spans. |
| `ClineCliMessage` | `Skills` | mapped | `record_skill_invocation.skill_name` | Skill names invoked via the `Skill` tool on the parent `llm.invoke` record. |
| `ClineCliMessage` | `SubagentTypes` | dropped | — | Agent type names carry no spawning call ids in the messages file, so no `agent.invoke` linkage can be built. |
| `ClineCliMessage` | `WebSearchRequests` | dropped | — | Per-message `WebFetch` counter with no normalized column; web fetch invocations are persisted as `tool_call` spans. |
| `ClineCliToolCall` | `CallId` | mapped | `tool_call.call_id` | Native tool call correlation identifier (or positional fallback) and child span disambiguator. |
| `ClineCliToolCall` | `ToolName` | mapped | `tool_call.tool_name`, `record.name` | Canonical tool name after `toolNameMap` mapping (unknown tools pass through). |
| `ClineCliToolCall` | `InputJson` | mapped | `tool_call_input_size.utf8_bytes`, `tool_call_input_size.characters`, `tool_call_input_fingerprint.sha256`, `tool_call_input_text.text`, `tool_call_input_truncation.original_utf8_bytes` | Raw tool input measured via `ToolContentMeasurer` with JSON payloads withheld to size and SHA-256 fingerprint; per-tool file and command derivations fold into the measured input. |
| `ClineParseProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | 1-based message ordinal, or 0 for document-level failures, appended to problem key and locator. |
| `ClineParseProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code (`CLINE_MALFORMED_LINE`). |
| `ClineParseProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message. |
## kimi-code

Kimi Code ingests from local `wire.jsonl` session streams via `KimiCodeMapper` (mapping `KimiCodeWireDocument` over `KimiCodeCall`, `KimiCodeToolCall`, `KimiCodeSessionState`, and `KimiCodeParseProblem` into `CollectedBatch`), with the sibling `state.json` session companion arriving as companion text when the caller supplies it. Only the offline-derivable semantics of `kimicode.ts` are ported: per-turn prompts and tool calls, alias-resolved models, harness-reported exclusive token usage, and composer session attribution. The wire format carries no reported cost, so published rates apply at read time; provider-recorded agent lineage is exposed through `KimiCodeMapper.ResolveLineage` (mirroring `kimicodeLineageForSource`) for discovery-time attribution.

In `KimiCodeMapper`, each billed `usage.record` line maps to a `CollectedRecord` (`llm.invoke`) with a deterministic span (`synth:kimi-code:<session>:<agent>:<line>:<ordinal>`), model resolution through the `llm.request` alias map, timestamp resolution from usage, request, then session state (timestamp-less usage lines are skipped), and one child `tool.invoke` span per observed tool call. Sessions emit when the wire holds any non-blank line, even with zero billed calls.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `KimiCodeLineage` | `ParentSessionId` | dropped | — | Provider-recorded parent agent has no session-parent column; shared session keys preserve attribution. |
| `KimiCodeLineage` | `Role` | dropped | — | Lineage role (`root`/`child`) is a discovery-time annotation with no relational column. |
| `KimiCodeLineage` | `Evidence` | dropped | — | Attribution evidence (`provider-recorded`) is a discovery-time annotation with no relational column. |
| `KimiCodeAgentDescriptor` | `ParentAgentId` | dropped | — | Transient lineage input resolved via `ResolveLineage`; only the shared session key is persisted. |
| `KimiCodeSessionState` | `CreatedAt` | mapped | `record.started_at_utc` | Fallback UTC timestamp when usage and request lines carry none. |
| `KimiCodeSessionState` | `UpdatedAt` | mapped | `record.started_at_utc` | Preferred fallback UTC timestamp when usage and request lines carry none. |
| `KimiCodeSessionState` | `WorkDir` | mapped | `session_workspace.working_directory` | Session working directory recorded on the workspace row. |
| `KimiCodeSessionState` | `Agents` | mapped | nested: KimiCodeAgentDescriptor | Agent name to descriptor map feeding `ResolveLineage`. |
| `KimiCodeToolCall` | `Name` | mapped | `tool_call.tool_name` | Canonical tool name through the provider tool-name map. |
| `KimiCodeToolCall` | `RawArgsText` | mapped | `tool_call_input_text.text`, `tool_call_input_size.utf8_bytes`, `tool_call_input_size.characters`, `tool_call_input_fingerprint.sha256`, `tool_call_input_truncation.original_utf8_bytes` | Raw JSON arguments measured through `ToolContentMeasurer` into child `tool.invoke` spans. |
| `KimiCodeToolCall` | `BashCommand` | dropped | — | Raw shell command folds into the measured `RawArgsText` input; no separate command column exists. |
| `KimiCodeCall` | `LineNumber` | mapped | `record.span_id` | Wire line seeds deterministic `synth` record identity with the session, agent, and ordinal. |
| `KimiCodeCall` | `UsageOrdinal` | mapped | `record.span_id` | Per-wire billed-event ordinal disambiguating repeated usage lines. |
| `KimiCodeCall` | `Model` | mapped | `record_model.model_id` | Alias-resolved real model identifier (`kimicode-unknown` fallback). |
| `KimiCodeCall` | `ModelAlias` | dropped | — | Transient usage alias resolved into `Model` during mapping. |
| `KimiCodeCall` | `TurnId` | dropped | — | Turn correlation is preserved by pairing each usage line with its turn prompt; no turn column exists. |
| `KimiCodeCall` | `UserMessage` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `record_correction.span_id`, `record_correction_rule.correction_rule` | Paired turn prompt measured through `ToolContentMeasurer` and scanned for user-correction rules. |
| `KimiCodeCall` | `Timestamp` | mapped | `record.started_at_utc` | Resolved ISO-8601 UTC event timestamp; timestamp-less usage lines are skipped. |
| `KimiCodeCall` | `InputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported exclusive input tokens (`inputOther`). |
| `KimiCodeCall` | `OutputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported output tokens (`output`). |
| `KimiCodeCall` | `CacheReadTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported cache-read tokens (`inputCacheRead`). |
| `KimiCodeCall` | `CacheWriteTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported cache-creation tokens (`inputCacheCreation`). |
| `KimiCodeCall` | `Tools` | mapped | nested: KimiCodeToolCall | Tool invocations observed since the previous billed event. |
| `KimiCodeParseProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | 1-based wire line number, or 0 for document-level failures. |
| `KimiCodeParseProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code for the failure. |
| `KimiCodeParseProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message. |
| `KimiCodeWireDocument` | `Calls` | mapped | nested: KimiCodeCall | Billed usage events in wire order. |
| `KimiCodeWireDocument` | `TotalLines` | dropped | — | Transient non-blank line count gating session emission; not persisted per line. |
| `KimiCodeWireDocument` | `State` | mapped | nested: KimiCodeSessionState | Parsed `state.json` companion, or null when absent or malformed. |
| `KimiCodeWireDocument` | `ParseProblems` | mapped | nested: KimiCodeParseProblem | Non-fatal line-level parse diagnostics emitted as `ingest_problem` rows. |

## roo-code

Roo Code ingests from local cline-style task directories via `RooCodeMapper` (mapping `RooCodeTaskDocument` over `RooCodeApiRequest`, `RooCodeHistoryMeta`, and `RooCodeParseProblem` into `CollectedBatch`), with the task's `api_conversation_history.json` arriving as companion text when the caller supplies it. Only the offline-derivable semantics of `roo-code.ts` (via the shared `vscode-cline-parser.ts` grammar) are ported: per-request harness-reported usage and cost, the first user prompt, and history-derived model and workspace attribution. Cost calculation from published rates in the model table is a read-time concern, so requests without a harness-reported cost carry no `ReportedCost`.

In `RooCodeMapper`, each `api_req_started` entry with non-zero tokens maps to a `CollectedRecord` (`llm.invoke`) with a deterministic span (`synth:roo-code:<task>:<index>`); zero-token entries are skipped, user text attaches only to the first record, invalid timestamps fall back to the unit write time, and tasks with messages but no billable entries still emit their session.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `RooCodeHistoryMeta` | `Model` | mapped | `record_model.model_id` | Bare model name from the history `<model>` tag (`cline-auto` fallback). |
| `RooCodeHistoryMeta` | `Workspace` | mapped | `session_workspace.working_directory` | Workspace directory from `Current Workspace Directory (...)`, when present. |
| `RooCodeApiRequest` | `Index` | mapped | `record.span_id` | Position among `api_req_started` entries seeding deterministic `synth` record identity. |
| `RooCodeApiRequest` | `InputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported input tokens (`tokensIn`), when present. |
| `RooCodeApiRequest` | `OutputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported output tokens (`tokensOut`), when present. |
| `RooCodeApiRequest` | `CacheReadTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported cache-read tokens (`cacheReads`), when present. |
| `RooCodeApiRequest` | `CacheWriteTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Harness-reported cache-write tokens (`cacheWrites`), when present. |
| `RooCodeApiRequest` | `ReportedCostUsd` | mapped | `record_reported_cost.amount` | Harness-reported USD cost (`currency = "USD"`) when strictly positive and finite. |
| `RooCodeApiRequest` | `Timestamp` | mapped | `record.started_at_utc` | ISO-8601 UTC entry timestamp (`ts`); invalid values fall back to the unit write time. |
| `RooCodeParseProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | Entry index within `ui_messages.json` (0 for document-level failures). |
| `RooCodeParseProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code for the failure. |
| `RooCodeParseProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message. |
| `RooCodeTaskDocument` | `TaskId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key` | Native task directory name. |
| `RooCodeTaskDocument` | `UserMessage` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `record_correction.span_id`, `record_correction_rule.correction_rule` | First user prompt (500 characters) attached to the first record and scanned for user-correction rules. |
| `RooCodeTaskDocument` | `Model` | mapped | `record_model.model_id` | Resolved model identifier for every record in the task. |
| `RooCodeTaskDocument` | `Workspace` | mapped | `session_workspace.working_directory` | Workspace directory recorded on the session workspace row. |
| `RooCodeTaskDocument` | `MessageCount` | dropped | — | Transient entry count gating session emission when no billable entries exist. |
| `RooCodeTaskDocument` | `Requests` | mapped | nested: RooCodeApiRequest | Billing entries in task order. |
| `RooCodeTaskDocument` | `ParseProblems` | mapped | nested: RooCodeParseProblem | Non-fatal document-level parse diagnostics emitted as `ingest_problem` rows. |
## devin

Devin ingests from two surfaces via `DevinMapper`: Devin CLI agent-trajectory transcript JSON and a per-session export of the Devin CLI `sessions.db` `message_nodes` rows (one unit per session, produced by `SqliteHarnessSourceReader` through `DevinSqliteConversationSource`, which also performs discovery and schema validation) (mapping `DevinTranscriptDocument` over `DevinStep`, `DevinStepMetadata`, `DevinStepExtra`, `DevinStepMetrics`, `DevinToolCall`, and `DevinParseProblem` into `CollectedBatch`). Each usage-bearing non-user step maps to one `llm.invoke` record with harness-reported tokens and ACU-derived cost, each step tool call maps to a child `tool.invoke` span, and the nearest preceding user message maps to the `user_message` content part.

In `DevinMapper`, transcript steps gate on any positive usage (committed ACUs or any token field) while `is_user_input` steps never emit records; step-level `metrics` win over legacy `metadata.metrics` only when actually carrying token fields. Model names resolve locally (`MODEL_*` placeholders fall back, `gpt-*` ids normalize dash versions and surface effort tiers, all other ids resolve through the offline short-name table); user aliases and provider-namespace stripping resolve at read time. The configured `acuUsdRate` prices committed ACUs into `record_reported_cost`; without a rate, costs stay unreported (never `$0`) so published-rate calculation applies. Assistant message text and observations carry no call-level fields in the deleted provider and are dropped, as are the live-only surfaces that still have no input: `sessions.db` project enrichment, hidden-session filtering (the `sessions.db` reader ingests hidden sessions), and the unpriced-rate stderr warning. Session title, working directory, model and timestamps from `sessions.db` are read through the export described below.

A root holding a `message_nodes` array is the `sessions.db` export (D8, D10): `user` nodes become user-input steps, `assistant` nodes become steps (model from `metadata.generation_model`, else the export's `model`; tokens from `metadata.metrics`; `tool_calls[]` `id`, `name` and raw `arguments`), and `tool` and `system` nodes emit no step. `metadata.metrics.total_time_ms` is mapped to the record's reported duration (`DevinStepMetadata.TotalTimeMs`, D18); when absent the record has no duration and none is estimated. No cost is set and no value is estimated (D9). A node whose `chat_message` is not an object, or whose `role` is unknown, is one `DEVIN_MALFORMED_DOCUMENT` problem. These `chat_message` keys are dropped because no normalized column holds them, and KyberDash never shows a value the harness did not report in a column it owns: `thinking` (model reasoning text), `metadata.num_tokens` (a count the harness estimated, not the per-class counts in `metadata.metrics`), `metrics.ttft_ms` (time to first token has no per-record column), `metadata.request_id` and `metadata.finish_reason` (no column), and `extensions` and `telemetry` (client-side extras with no consumer). A null `RawText` is one warning problem naming the source key.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `DevinTranscriptDocument` | `IsValid` | dropped | — | Transient parse-success flag; malformed roots emit an `ingest_problem` row instead of records. |
| `DevinTranscriptDocument` | `SessionId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key` | Falls back to the transcript file stem when absent. |
| `DevinTranscriptDocument` | `AgentModelName` | mapped | `record_model.model_id` | Model fallback after step `model_name` when no generation model resolves. |
| `DevinTranscriptDocument` | `Steps` | mapped | nested: DevinStep | Transcript steps in order; user-input and usage-less steps emit no records. |
| `DevinTranscriptDocument` | `ParseProblems` | mapped | nested: DevinParseProblem | Non-object steps recorded as row-level diagnostics. |
| `DevinTranscriptDocument` | `Title` | mapped | `session_title.title` | `title` of a `message_nodes` export; absent for transcripts. |
| `DevinTranscriptDocument` | `WorkingDirectory` | mapped | `session_workspace.working_directory` | `working_directory` of a `message_nodes` export; absent for transcripts. |
| `DevinTranscriptDocument` | `FromMessageNodes` | dropped | — | Transient flag: an assistant node without `metadata.metrics` still maps to a record with no token rows (D9), where a transcript step without usage maps to none. |
| `DevinStep` | `StepId` | mapped | `record.span_id` | Seeds deterministic `record.span_id` (`synth:devin:<session>:<stepId>`) with per-file dedup. |
| `DevinStep` | `Source` | dropped | — | Step source has no normalized column in `RelationalSchemaCatalog`. |
| `DevinStep` | `ModelName` | mapped | `record_model.model_id` | Step model fallback in display-name resolution. |
| `DevinStep` | `MessageText` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `record_correction_rule.correction_rule` | Nearest preceding user-input message measured through `ToolContentMeasurer` and scanned for user-correction rules. |
| `DevinStep` | `ToolCalls` | mapped | nested: DevinToolCall | Tool invocations emitted as child `tool.invoke` spans. |
| `DevinStep` | `Extra` | mapped | nested: DevinStepExtra | ATIF v1.7 cost/model overrides. |
| `DevinStep` | `Metrics` | mapped | nested: DevinStepMetrics | Preferred token location when carrying token fields. |
| `DevinStep` | `Metadata` | mapped | nested: DevinStepMetadata | Step timestamp, cost, model, and legacy token location. |
| `DevinStepMetadata` | `CreatedAt` | mapped | `record.started_at_utc` | ISO-8601 UTC step timestamp, falling back to the unit write time. |
| `DevinStepMetadata` | `CommittedAcuCost` | mapped | `record_reported_cost.amount` | Priced by the configured ACU rate; unpriced ACUs stay unreported. |
| `DevinStepMetadata` | `GenerationModel` | mapped | `record_model.model_id` | Backend model preferred in display-name resolution. |
| `DevinStepMetadata` | `IsUserInput` | mapped | `content_part_role.role_name` | Gates user-message attribution; user steps emit no records. |
| `DevinStepMetadata` | `InputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Legacy input tokens (`token_class = input`). |
| `DevinStepMetadata` | `OutputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Legacy output tokens (`token_class = output`). |
| `DevinStepMetadata` | `CacheCreationTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Legacy cache-creation tokens (`token_class = cache_write`). |
| `DevinStepMetadata` | `CacheReadTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Legacy cache-read tokens (`token_class = cache_read`). |
| `DevinStepMetadata` | `TotalTimeMs` | mapped | `record_reported_duration.duration_ms` | `metadata.metrics.total_time_ms` of a `message_nodes` assistant node (D18); absent stays unreported, never estimated. |
| `DevinStepExtra` | `CommittedAcuCost` | mapped | `record_reported_cost.amount` | ATIF v1.7 override, losing to `metadata.committed_acu_cost`. |
| `DevinStepExtra` | `GenerationModel` | mapped | `record_model.model_id` | ATIF v1.7 override, losing to `metadata.generation_model`. |
| `DevinStepMetrics` | `PromptTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Step input tokens (`token_class = input`). |
| `DevinStepMetrics` | `CompletionTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Step output tokens (`token_class = output`). |
| `DevinStepMetrics` | `CachedTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Step cache-read tokens (`token_class = cache_read`). |
| `DevinStepMetrics` | `CacheCreationInputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Step cache-creation tokens (`token_class = cache_write`). |
| `DevinToolCall` | `CallId` | mapped | `tool_call.call_id` | Upstream tool call id, defaulting to a positional fallback. |
| `DevinToolCall` | `FunctionName` | mapped | `tool_call.tool_name` | Raw tool function name (no display normalization in the deleted provider). |
| `DevinToolCall` | `ArgumentsJson` | mapped | `tool_call_input_*` | Raw arguments measured through `ToolContentMeasurer` into the child span input. |
| `DevinParseProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | 1-based step index, or 0 for document-level failures. |
| `DevinParseProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code for the failure. |
| `DevinParseProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message. |

## warp

Warp ingests offline from a per-conversation JSON export of the Warp SQLite store via `WarpMapper` (mapping `WarpExportDocument` over `WarpConversationRow`, `WarpQueryRow`, `WarpBlockRow`, and `WarpParseProblem` into `CollectedBatch`), mirroring the `agent_conversations`, `ai_queries`, and `blocks` projections in `warp.ts`. Each completed exchange maps to one `llm.invoke` record with no token count (the conversation-level figure is a session total, never split across exchanges), and each attributed command block maps to a child `tool.invoke` span named `Bash` carrying the full command text.

In `WarpMapper`, pending exchanges and exchanges without a parseable start timestamp are skipped; model ids resolve through the static alias table with exchange `model_id` winning over coding/planning ids and the conversation-dominant model replacing `auto` placeholders; user prompts truncate to 500 characters into `user_message` parts. Costs stay unreported (`calculateCost` pricing and the published-rate bit are read-time concerns), and the derived per-exchange tool-name/`bashCommands` arrays fold into the child `tool_call` rows. Discovery and schema validation are performed by `SqliteHarnessSourceReader` through `WarpSqliteConversationSource`: it lists each existing `warp.sqlite` at the known home-relative paths, emits one export per conversation that has at least one `ai_queries` row (unit key `<database path>#<conversation id>`), and refuses a database missing a required table or column with `SQLITE_SOURCE_SCHEMA_MISSING`. An unreadable database is refused with `SQLITE_SOURCE_UNREADABLE`; access-denial draining and workspace maps have no input and are not persisted.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `WarpExportDocument` | `IsValid` | dropped | — | Transient parse-success flag; malformed envelopes emit an `ingest_problem` row instead of records. |
| `WarpExportDocument` | `Conversation` | mapped | nested: WarpConversationRow | Exported conversation row scoping the batch. |
| `WarpExportDocument` | `Queries` | mapped | nested: WarpQueryRow | Exported query rows in start order. |
| `WarpExportDocument` | `Blocks` | mapped | nested: WarpBlockRow | Exported block rows attributed to the nearest preceding exchange. |
| `WarpExportDocument` | `ParseProblems` | mapped | nested: WarpParseProblem | Skipped row-level diagnostics. |
| `WarpConversationRow` | `ConversationId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key` | Decoded from the `dbPath:conversationId` source key and matched against the export. |
| `WarpConversationRow` | `ConversationData` | mapped | `session_model_usage.token_count` (`token_class = total`) | Conversation usage JSON driving the dominant model and the session figure: Warp reports one total per model with no input/output split, stored once at snapshot position 0 as the `total` class (schema 26). No per-exchange token count is split from it. |
| `WarpConversationRow` | `LastModifiedAt` | dropped | — | Discovery ordering only; the live reader owns session listing. |
| `WarpQueryRow` | `ExchangeId` | mapped | `record.span_id` | Seeds deterministic `record.span_id` (`synth:warp:<conversation>:<exchange>`) with per-file dedup. |
| `WarpQueryRow` | `ConversationId` | mapped | `record_session_link.session_key` | Export scoping; SQL-side filtering lives in the reader. |
| `WarpQueryRow` | `StartTs` | mapped | `record.started_at_utc` | Warp space-separated timestamp parsed as UTC; unparseable rows are skipped. |
| `WarpQueryRow` | `Input` | mapped | `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `record_correction_rule.correction_rule` | First `Query.text` measured through `ToolContentMeasurer` and scanned for user-correction rules; also drives fallback token weights. |
| `WarpQueryRow` | `WorkingDirectory` | mapped | `session_workspace.working_directory` | Latest non-empty working directory across the conversation. |
| `WarpQueryRow` | `OutputStatus` | mapped | `record.status` | Only `Completed`/`Cancelled`/`Failed` exchanges emit records. |
| `WarpQueryRow` | `ModelId` | mapped | `record_model.model_id` | Preferred model id in exchange resolution. |
| `WarpQueryRow` | `PlanningModelId` | mapped | `record_model.model_id` | Model fallback after `model_id` and `coding_model_id`. |
| `WarpQueryRow` | `CodingModelId` | mapped | `record_model.model_id` | Model fallback after `model_id`. |
| `WarpBlockRow` | `BlockId` | mapped | `tool_call.call_id` | Native block id on the child `Bash` span. |
| `WarpBlockRow` | `StartTs` | mapped | `record.started_at_utc` | Block start timestamp attributing the block and stamping the child span. |
| `WarpBlockRow` | `StylizedCommand` | mapped | `tool_call_input_*` | Full command text measured through `ToolContentMeasurer`; derived base-name lists stay derivable at read time. |
| `WarpParseProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | 1-based row index within its section, or 0 for document-level failures. |
| `WarpParseProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code for the failure. |
| `WarpParseProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message. |
## kilo

Kilo ingests two native surfaces via `KiloMapper` into `CollectedBatch`: `kilo-shared-runtime` (a per-conversation JSON export of the `kilo.db` `message`/`part` rows, parsed into `KiloSharedRuntimeDocument` over `KiloMessageRow`/`KiloPartRow`; read in production by `SqliteHarnessSourceReader` through `KiloSqliteConversationSource`, which discovers `kilo.db` at the known home-relative paths, refuses a database missing a required table or column with `SQLITE_SOURCE_SCHEMA_MISSING`, and exports one root session with its non-archived descendants per unit, keyed `<database path>#<session id>`; opening SQLite files in unit tests is forbidden under OD-9, so the mapper parses the exported rows directly) and `kilo-vscode-legacy` (the legacy `tasks/<id>/ui_messages.json` tree read by `createClineParser`, parsed into `KiloLegacyDocument` over `KiloLegacyRequest`). Units attributed to `kilo` or `kilo-code` normalize to `kilo-shared-runtime`. Each token-bearing assistant/model message emits one `llm.invoke` record keyed on the Kilo message id (zero-token router messages yield no record), with child `tool.invoke` spans for `callID`-bearing tool parts and child `agent.invoke` spans for `task` tool parts carrying `subagent_type`; `skill` tool parts feed `record_skill_invocation`. The last tool output stays the session's tool-result evidence until a newer one lands. kilo.db stores neither the runtime system prompt nor tool-definition schemas and the offline seam has no capture store, so those buckets stay absent; session-row token rollups and table-cost calculation are discovery/projection concerns with no offline input.

| Native type | Property | Disposition | Target mapping | Reason |
|---|---|---|---|---|
| `KiloSharedRuntimeDocument` | `SessionId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key` | Root session id the export was lifted for; falls back to the source locator when absent. |
| `KiloSharedRuntimeDocument` | `Title` | mapped | `session_title.title` | Session title from the `session` row carried on the export. |
| `KiloSharedRuntimeDocument` | `Messages` | mapped | nested: KiloMessageRow | Message rows in export order, re-sorted by `time_created, id` at map time. |
| `KiloSharedRuntimeDocument` | `Parts` | mapped | nested: KiloPartRow | Part rows grouped by message at map time. |
| `KiloSharedRuntimeDocument` | `ParseProblems` | mapped | nested: KiloParseProblem | Document-level parse diagnostics emitted as `ingest_problem` rows. |
| `KiloMessageRow` | `Id` | mapped | `record.span_id` | Native message id seeding deterministic `synth:kilo-shared-runtime:<session>:<messageId>` record identity (id pairing). |
| `KiloMessageRow` | `SessionId` | mapped | `record_session_link.session_key` | Owning session (possibly a child session) linking the turn under the root session key. |
| `KiloMessageRow` | `TimeCreatedMs` | mapped | `record.started_at_utc` | Row creation instant converted to ISO-8601 UTC; null or non-positive values fall back to the source timestamp. |
| `KiloMessageRow` | `Data` | mapped | nested: KiloMessageData | Parsed message payload. |
| `KiloPartRow` | `Id` | dropped | — | Part row key orders parts within a message only; tool identity persists via `CallId` on `tool_call.call_id`. |
| `KiloPartRow` | `MessageId` | dropped | — | Transient message-to-part grouping key consumed during mapping; session linkage persists via `record_session_link.session_key`. |
| `KiloPartRow` | `TimeCreatedMs` | mapped | `record.started_at_utc`, `record_end.ended_at_utc`, `record_reported_duration.duration_ms` | Part instant anchoring the child tool span start and, with `EndTimeMs`, the reported duration. |
| `KiloPartRow` | `Data` | mapped | nested: KiloPartData | Parsed part payload. |
| `KiloMessageData` | `Role` | dropped | — | Role selects the user-accumulation versus turn-emission path; persisted role names live per part on `content_part_role.role_name`. |
| `KiloMessageData` | `ModelId` | mapped | `record_model.model_id` | Raw `modelID` qualified by `ProviderId` into `ModelText`. |
| `KiloMessageData` | `ProviderId` | mapped | `record_model.model_id` | Raw `providerID` qualifying `ModelId` (exact-prefix rule, never a substring test). |
| `KiloMessageData` | `ModelText` | mapped | `record_model.model_id`, `record.name` | Resolved model (`modelID`, `model` string, or `{id, providerID}` pair; `unknown` fallback) naming the record `kilo:<model>`. |
| `KiloMessageData` | `Cost` | mapped | `record_reported_cost.amount`, `record_reported_cost.currency` | Harness-reported `cost` persisted with `USD` currency only when positive and finite. |
| `KiloMessageData` | `InputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Exclusive input tokens (`token_class = input`, `direction = input`) across the `tokens`, `usage`, and flat spellings. |
| `KiloMessageData` | `OutputTokens` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Output tokens (`token_class = output`, `direction = output`) across the `tokens`, `usage`, and flat spellings. |
| `KiloMessageData` | `ReasoningTokens` | mapped | `record_token_count.token_count` | Reasoning tokens (`token_class = reasoning`); reported totals carry input/output directions only. |
| `KiloMessageData` | `CacheReadTokens` | mapped | `record_token_count.token_count` | Cache-read tokens (`token_class = cache_read`); reported totals carry input/output directions only. The record's reported input total is fresh input plus cache read plus cache write. |
| `KiloMessageData` | `CacheWriteTokens` | mapped | `record_token_count.token_count` | Cache-write tokens (`token_class = cache_write`); reported totals carry input/output directions only. |
| `KiloMessageData` | `ParentId` | dropped | — | Capture-store join key (`parentID`); with no offline capture store the `system_prompt` and `tool_definitions` buckets stay absent. |
| `KiloPartData` | `PartType` | mapped | `content_part.bucket` | Selects `conversation_history` (`text`/`markdown`), `tool_result_content` (`tool`), or no bucket. |
| `KiloPartData` | `Text` | mapped | `content_part.bucket`, `content_part.position`, `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `content_part_truncation.original_utf8_bytes` | Non-blank `text`/`markdown` payloads measured through `ToolContentMeasurer` into `conversation_history`. |
| `KiloPartData` | `Tool` | mapped | `tool_call.tool_name`, `record.name` | Raw store tool spelling on the child `tool.invoke` span (`unknown` fallback when absent). |
| `KiloPartData` | `CallId` | mapped | `tool_call.call_id`, `record.span_id` | Durable tool call identity; parts without one contribute output as content but emit no `tool.invoke` record. |
| `KiloPartData` | `InputJson` | mapped | `tool_call_input_size.utf8_bytes`, `tool_call_input_size.characters`, `tool_call_input_fingerprint.sha256`, `tool_call_input_text.text`, `tool_call_input_truncation.original_utf8_bytes` | Raw `state.input` JSON measured through `ToolContentMeasurer` with SHA-256 fingerprint. |
| `KiloPartData` | `OutputText` | mapped | `tool_call_result_size.utf8_bytes`, `tool_call_result_size.characters`, `tool_call_result_text.text`, `tool_call_result_truncation.original_utf8_bytes`, `content_part.bucket`, `content_part.position`, `content_part_text.part_text` | Recorded output (or error fallback) measured into the tool result and the turn's `tool_result_content` evidence. |
| `KiloPartData` | `ErrorText` | mapped | `tool_call_error.message` | String `state.error` persisted on errored tool calls alongside the carried output text. |
| `KiloPartData` | `Status` | mapped | `tool_call_outcome.succeeded`, `record.status` | `error` maps to `succeeded = 0` and `error`; any other status maps to `ok` with `succeeded = 1` when output is present. |
| `KiloPartData` | `StartTimeMs` | mapped | `record.started_at_utc` | Tool start instant anchoring the child span when the part timestamp is absent. |
| `KiloPartData` | `EndTimeMs` | mapped | `record_end.ended_at_utc`, `record_reported_duration.duration_ms` | Tool end instant; with `StartTimeMs` it derives the reported duration (`end >= start` only). |
| `KiloPartData` | `SkillName` | mapped | `record_skill_invocation.skill_name` | Invoked skill name from `state.input.name` on `skill` tool parts. |
| `KiloPartData` | `SubagentType` | mapped | `agent_invocation.agent_name`, `agent_invocation_spawn.spawning_record_id` | Subagent type from `state.input.subagent_type` on `task` tool parts, emitted as a child `agent.invoke` record. |
| `KiloLegacyDocument` | `TaskId` | mapped | `session.session_id`, `session.native_session_id`, `record_session_link.session_key` | Task directory name owning `ui_messages.json`, falling back to the file stem. |
| `KiloLegacyDocument` | `UserMessage` | mapped | `content_part.bucket`, `content_part.position`, `content_part_text.part_text`, `content_part_withheld.utf8_bytes`, `content_part_role.role_name`, `content_part_truncation.original_utf8_bytes` | Leading user prompt (500 chars) attached to the first record's `conversation_history` (`role = user`). |
| `KiloLegacyDocument` | `Model` | mapped | `record_model.model_id` | Companion-history `<model>` tag (last `/` segment) or the shared cline-family fallback. |
| `KiloLegacyDocument` | `Workspace` | mapped | `session_workspace.working_directory` | Workspace directory from the companion-history `Current Workspace Directory` marker. |
| `KiloLegacyDocument` | `Requests` | mapped | nested: KiloLegacyRequest | Usage-bearing `api_req_started` entries in file order. |
| `KiloLegacyDocument` | `ParseProblems` | mapped | nested: KiloParseProblem | Document-level parse diagnostics emitted as `ingest_problem` rows. |
| `KiloLegacyRequest` | `Index` | mapped | `record.span_id` | Filtered entry position seeding `synth:kilo-vscode-legacy:<task>:req-<index>` record identity. |
| `KiloLegacyRequest` | `TokensIn` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Input tokens (`token_class = input`, `direction = input`). |
| `KiloLegacyRequest` | `TokensOut` | mapped | `record_token_count.token_count`, `record_reported_total.token_count` | Output tokens (`token_class = output`, `direction = output`). |
| `KiloLegacyRequest` | `CacheReads` | mapped | `record_token_count.token_count` | Cache-read tokens (`token_class = cache_read`); reported totals carry input/output directions only. |
| `KiloLegacyRequest` | `CacheWrites` | mapped | `record_token_count.token_count` | Cache-write tokens (`token_class = cache_write`); reported totals carry input/output directions only. |
| `KiloLegacyRequest` | `Cost` | mapped | `record_reported_cost.amount`, `record_reported_cost.currency` | Reported `cost` persisted with `USD` currency only when positive and finite. |
| `KiloLegacyRequest` | `Timestamp` | mapped | `record.started_at_utc` | Entry `ts` normalized to ISO-8601 UTC, falling back to the source timestamp. |
| `KiloParseProblem` | `LineNumber` | mapped | `ingest_problem_location.location`, `ingest_problem.problem_key` | Always 0 for document-level failures, appended to problem key and locator when positive. |
| `KiloParseProblem` | `Code` | mapped | `ingest_problem.code` | Diagnostic code (`KILO_MALFORMED_LINE`). |
| `KiloParseProblem` | `Message` | mapped | `ingest_problem.message` | Sanitized parse failure message. |

## zcode

`zcode` is **unevidenced** in the C# KyberDash codebase: no native reader type, `TranscriptReaderRepository` parser, OTLP `IHarnessAdapter`, or hook wire mapper exists for ZCode (only the `"zcode"` string appears in `CanonSynth.BuildProviderConventions`, and ZCode collection remains deferred in [Telemetry inventory](telemetry-inventory.md) under issue #214). There are no native reader properties to map or drop until a native ZCode collector is implemented.
