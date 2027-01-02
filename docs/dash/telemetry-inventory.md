---
id: dash/telemetry-inventory
title: Telemetry inventory — harness signal and content availability
doc-type: reference
status: current
component: KyberDash
owner: dpalfery
last-reviewed: 2027-01-02
decided-by:
  - adr/0048-opencode-capture-is-a-v2-only-plugin-pipeline
  - adr/0055-factory-capture-is-a-hooks-plugin-pipeline
---

# Telemetry inventory — verified harness signal and content availability

Collection follows the [harness collection standard](../rules/kyberdash-harness-collection.md):
PRIMARY mechanisms are OpenTelemetry (OTel), plugin hooks, and direct database reads;
file ingest is backup and fallback only, never billed as primary. Completeness is decided
there — measured where the source supplies it, otherwise `not_measurable`/dash with reason.

This inventory records implemented collection behavior and the remaining runtime gates.
It does not treat an absent source as a zero: unavailable dimensions are
serialized as `not_measurable` with a source-specific reason.

Local-history ingest is the scheduled folder refresh, when it is on, and `kyber import-history` ([ADR 0016](../adr/0016-kyberdash-harness-source-refresh.md)):
schema **20** (`source_checkpoint`, `record_provenance`, `refresh_run` with
`history_weeks`), a UTC window of 2 weeks for a scheduled refresh and 1 to 52 for an import (default 1; a conversation with no stored activity time, such as every chat in Cursor's chat database, is read whatever its age),
split client identities, Gemini never a stored harness id. `SURVEYED_HARNESSES` still names
`gemini` as an E4 **survey family** for cache-counter vocabulary; that is not a coding-harness
filter. A Gemini selector **label** may remain in the UI.

## Collector and canonical-record contract

**[VERIFIED]** The local receiver accepts JSON and protobuf across `POST /v1/traces`, `POST /v1/logs`, and `POST /v1/metrics`. All three answer `403` to another machine and to a browser page ([the check](architecture.md#telemetry-has-its-own-check)). Non-model spans are quarantined at ingest and cannot create derived
sessions. In the C# engine a log is decoded, given a deterministic `OtlpCollector.DeriveLogId`, and mapped by
`OtlpLogMapper`; there is no `pending_logs` staging table. A Claude Code request-body log writes no
record of its own: its content is attached to the model call it was sent for, as described in
[Claude request-body correlation](#claude-request-body-correlation). The retired TypeScript engine
correlated every log by `(trace_id, span_id)`, then by session and bounded timestamp window, enriched
one existing span-shaped record, and quarantined an unmatched log; that general matcher is not part of
the C# engine. Claude Code request-body logs followed a stricter rule in that engine, also described
in the section above. These are the durable decisions in [ADR 0009](../adr/0009-multi-signal-ingestion-span-shaped-record.md).
The Context **view** contract — ASAD only, payload from `canon.db`, harnesses in scope with
reasons rather than zeros — is [ADR 0011](../adr/0011-asad-only-context-view-and-payload-contract.md).
That view is reached from the **Sessions** rail, not a Context tab.

**[VERIFIED]** The `canon.db` session projection emits the ASAD payload directly and is
rebuilt from canonical records. For a turn present in both OTLP and a dot-folder source,
counters come from OTLP; file-derived parts are used only when the OTLP record has no parts.
Values are never summed across the two sources. `KyberBridgeEngine` reads `canon.db` only;
no setting points it at a legacy Python `sessions.db`.

## Token figures, the per-turn chart and their labels

A token figure on the dashboard is one of three things, and the web never blurs them:

- **Reported**: the harness's own counter, per call or per turn.
- **Reported for the session only**: Droid and Warp report one session snapshot, and Copilot CLI restates cumulative
  per-model counters at each `session.shutdown`. The session tiles show these totals, resolved per harness by
  `ReportedSessionUsage.Resolve` ([session totals](architecture.md#session-totals-come-from-reported-session-usage));
  per-call and per-turn figures are **not measured**, and the Droid, Cursor and Warp mappers no longer split or guess them.
  Warp's session figure is a `total` class with no input/output split (schema 26); Copilot CLI's shutdown input is stored as
  fresh (cache-exclusive); a Copilot CLI counter that resets between legs makes the totals not measured.
- **Counted locally from text**: tool definitions, skills and context buckets, produced by the local tokenizer and shown
  with its label (`tokenizer`, `tokenizerIsModelOwn`, a session `tokenizers` list, "mixed" for a figure combining several).
  The label is the model's own tokenizer, or the labelled `o200k_base` stand-in when the model publishes none.

**Per-turn spend chart.** When no turn of a session carries a measured per-turn counter, the "Token Spend per Turn" chart
shows a not-measurable state (`turn-spend-not-measurable`) in place of empty bars, for every harness. The tool-schema section
shows the same not-measurable state when the session recorded no tool definitions, rather than an empty ranking. Cost is shown
as "calculated from published rates" (`costIsCalculated`) when a published rate priced it, and never as an estimate.

## Where each tool gets its context size

A size a tool reports is stored per turn with the name of its field, and a size from a status line is stored as
declared ([ADR 0101](../adr/0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md)). How the analysis
uses it is in the [architecture](architecture.md#context-size-per-turn); the stored columns are in the
[field register](field-register.md).

| Tool | Where the size is | Stored as |
|---|---|---|
| VS Code Copilot, telemetry | `copilot_chat.request.max_prompt_tokens` on the chat span | reported |
| VS Code Copilot, session files | `modelConfiguration.contextSize` of the request, else `maxInputTokens` of the selected model when it is the request's own model and not the automatic choice | reported |
| Copilot CLI, session files | `data.usage.maxPromptTokens` of the latest `session.usage_record` of the same agent, when its model matches the reply's | reported |
| Codex, rollout files | `model_context_window` in `token_count` and `task_started` | reported |
| Cursor, chat database | The reading of Cursor's context meter that ends the turn: `contextWindowStatusAtCreation.tokenLimit` of the next message, or `contextTokenLimit` of the conversation for its last turns. Only when the turn's model is known ([rules](field-register.md#cursor)) | reported |
| Antigravity CLI, status line | `context_window.context_window_size` | declared |
| OpenCode, telemetry | `opencode.model.context_limit`, stored if it arrives; the plugin does not send it today | reported |
| OpenCode on LM Studio, telemetry | The size the model is loaded with, read from the LM Studio server at ingest for a turn dated at most five minutes from now; it replaces `opencode.model.context_limit` | reported |

**LM Studio read.** It applies only to a model call whose `opencode.model.provider` is `lmstudio` or `lm-studio`, in any
letter case ([ADR 0102](../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md)). The server is asked at
`/api/v1/models`, and at `/api/v0/models` only when the first answers 404. The turn's model must equal a loaded
instance id, or a model key whose loaded instances all have one size.

| Endpoint | Fields read | Stored source |
|---|---|---|
| `/api/v1/models` | `models[].key`, `models[].loaded_instances[].id`, `.config.context_length` | `lm-studio:loaded_instances.config.context_length` |
| `/api/v0/models` | `data[].id`, `.state`, `.loaded_context_length` | `lm-studio:loaded_context_length` |

A model that is not loaded, two sizes, no match, or any failure of the call gives no size, and the turn keeps what the
tool sent. The address is set in the [runbook](runbook.md#lm-studio-address). How the read fits ingest is in the
[architecture](architecture.md#context-size-per-turn).

Tools with no size:

- **Claude Code and Droid** report none in transcripts or telemetry.
- **Pi** keeps its size in a separate settings file, which the importer does not read.
- **Copilot CLI** reports its size only in the session file, not in its telemetry.
- **Cursor agent transcripts** name neither a model nor a size. Cursor's chat database does, for most turns.

A size that exists only in a tool's files reaches a run only when those files are imported. The merge that hands a
file copy's size to a telemetry copy does not apply to Copilot CLI, VS Code Copilot, Codex or Antigravity
([why](architecture.md#sessions-seen-under-two-names)). The importer does not search VS Code Insiders session
files; its telemetry is unaffected.

## Verified harness outcomes

| Harness/source | Verified collection outcome | Availability or gate |
|---|---|---|
| Gemini statusline / Antigravity | Gemini **model** attribution recognizes `gen_ai.system = "gemini"`; non-model trace noise is quarantined. Antigravity roots (`antigravity` / `antigravity-cli` / `antigravity-ide`) are distinct harness jobs. The `kyberdash kyber antigravity-statusline` recorder appends `agy` payloads to `antigravity-statusline.jsonl`, which refresh resolves to harness **`antigravity-cli`** — the recorder path attributes there, not to `gemini`. OTLP spans asserting `gen_ai.agent.name = "antigravity"` are claimed by `antigravityAdapter` as harness **`antigravity`**, with `geminiAdapter` yielding. Canonical records must not use harness `gemini`. Legacy `gemini`-attributed records from source `agy` are not migrated, and no command re-attributes them (the repair command belonged to the retired TypeScript engine). Genuine agent-name-less spans remain quarantined as `excluded_harness`. | Tool calls and inferred skill reads come from the conversation transcript; MCP tool schemas come from the `mcp/` catalogue. See [Antigravity transcript pairing](#antigravity-transcript-pairing) and [Antigravity tool definitions and system prompt](#antigravity-tool-definitions-and-system-prompt). |
| Copilot Chat | Content-enabled OTLP capture maps observed system instructions, messages, rules, skills, tool definitions, tool results, and session identity into canonical buckets. Input-message normalization separates input text from response envelopes without negative residuals. | Observed per-server schema availability remains source-dependent. |
| Copilot CLI | SQLite ingest preserves its reported ASAD taxonomy, including `context_*_tokens` and `context_tier`. Persisted harness id is `copilot-cli`, not collapsed into `copilot`. | Omitted reported buckets remain unavailable rather than zero. The `events.jsonl` journal supplies the system prompt per agent; tool definitions are not measurable. |
| Copilot VS Code | Native journal request replay into input-side `ReaderTurn` snapshots keyed by native request id via `copilotVscodeReader`. Reconstructs instructions and user message while excluding current model output from input context. | Window and pressure measured; unobserved buckets explicit `null` with reason. |
| Claude Code (`claude-cli`, `claude-desktop`, `claude-code`) | Enhanced-telemetry counters; live OTLP content from the interaction span's `user_prompt` and the `api_request_body` log (see [Claude Code OTLP content (live)](#claude-code-otlp-content-live)); plus JSONL conversation, tool-result parts, and `tool_definitions` (from `api-request-shape` entries when present) mapped by `ClaudeTranscriptMapper` (`dash/server/KyberDash.Data/Harnesses/Claude/ClaudeTranscriptMapper.cs`) onto file-synth (`synth:`) records ([issue #216](https://github.com/dpalfery/kyber-weave/issues/216)). | `instruction_context` and `schema_cost` stay not measurable. All transcripts remain unmeasured for `system_prompt`, and older transcripts without `api-request-shape` entries remain unmeasured for `tool_definitions`; the OTLP request body supplies `system_prompt` and supplies `tool_definitions` when the sender exported a `tools` array. See [Claude Code OTLP content (live)](#claude-code-otlp-content-live) and [Claude Desktop and CLI file-synth parts](#claude-desktop-and-cli-file-synth-parts-issue-216). |
| Codex | Dot-folder ingestion supplies the system prompt, instructions, conversation, tool results, and context window contained in rollout data. | Availability is limited to fields the source actually supplies. |
| Codex OTLP (collector path) | Codex exports logs and spans only when the owner points its exporters at the collector. `codexAdapter` claims spans by fingerprint (`codex.*` namespace plus `gen_ai.usage.*`), never by `service.name` (`codex_cli_rs`, `codex_exec`, `codex-app-server`), so records are harness `codex` without a CLI/exec/app-server split. Sessions correlate on `conversation.id`. Only an allowlist (`model`, `slug`, `conversation.id`, `event.timestamp`, `gen_ai.usage.*`, `codex.usage.*`) is persisted; prompts, tool arguments/output, `user.email` and account ids are dropped. The adapter assumes cache-inclusive input when input is present; cache greater than reported input fails validation with a negative fresh input instead of being reinterpreted. Cache-only Codex, with input absent, keeps the cache row and invents no input row. `model` is absent on the `handle_responses` span, so such a record has no model until log enrichment is built. | Owner-capture gates before production use of this path: (1) the exported span name of `handle_responses`, (2) whether log records carry `trace_id`/`span_id`, (3) the token convention. |
| pi | Reader support is implemented and respects OTLP/file source precedence. | No current live collection claim is made. |
| Command Code (`commandcode`) | JSONL counter ingest from `~/.commandcode/projects/<slugified-cwd>/<session-id>.jsonl` (`dash/src/providers/commandcode.ts`), with the format verified against the published `command-code` 1.84.0 package. Each assistant entry whose `usage` carries any non-zero counter becomes one call. The AI SDK's `inputTokens` includes both cache classes, so the provider subtracts `cacheReadTokens` and `cacheWriteTokens` to recover fresh input. Cost is the transcript's `costUsd` when it is positive (reported); otherwise it is calculated from published rates in the model pricing table and marked `costIsCalculated` (the flag marks a published-rate calculation, not an estimate). The content reader (`commandcodeReader`, `dash/src/synth/readers/commandcode.ts`) yields one turn per assistant message, keyed by the message id as `nativeRecordId`, which the counter call carries as `pairingId`, so the two join by id; `turnId` stays unset, so record identity keeps its digest (envelopes carry no `nativeRecordId`). Assistant text becomes `conversation_history`, tool calls come from `tool_use` blocks, and tool results from the following user message attach to their turn. An assistant message without a `usage` object produces no counter call, so its text is dropped. The user prompt rides on the counter call as `userMessage`, not as a content part. The hyphenated `command-code` filter spelling folds to the stored id `commandcode` (`normalizeHarnessName`, `dash/src/canon/measurability.ts`), so `?harness=command-code` matches the stored rows. Provider and reader behaviour is pinned by unit tests on synthetic transcripts. | No OTLP adapter claims Command Code, so collection is file-source only, through a folder import. Content is limited to what the transcript stores. The reader declares `schema_cost`, `system_prompt`, `instruction_context`, and `tool_definitions` not measurable (`READER_UNMEASURABLE`). `tool_result_content` is measured: it is not listed in `READER_UNMEASURABLE`, and paired tool-result text is written to its tool record without a not-measurable declaration. Tool records report `status: ok` for any paired result; a call with no following result reads `status: unset`. The reader sets `isError` only from an `is_error` flag on the tool-result block, and the `command-code` 1.84.0 writer persists no error flag, so an error call is indistinguishable from a successful one. Parser contract `2` (`COMMANDCODE_PARSER_CONTRACT_VERSION` in `dash/src/refresh/registry.ts`): advancing it makes existing checkpoints stale. No live owner session is recorded. |
| Cursor | The C# SQLite source reader exports each `cursorDiskKV` composer's bubbles as one unit (a turn is a user bubble plus its following assistant bubbles) and attributes the workspace from `workspaceStorage` `ItemTable`. `cursorReader` extracts available user prompt, instructions, and tool context from SQLite storage without claiming an unobserved complete historical prefix. The hook command that sent OTLP traces is not in the current program ([issue 701](https://github.com/dpalfery/kyber-weave/issues/701)). | The model is the one on the user's message, and the window is Cursor's own context meter; both are unknown where Cursor names none ([rules](field-register.md#cursor)). Pressure needs input token counts too. Unobserved historical buckets explicit `null` with reason. Token counters are the counts the bubble reports; a bubble that reports none is not measured, and no count is derived from text length. |
| OpenCode (V2 plugin only, `kyberdash-opencode`) | Usage, reported cost, duration, request and turn structure, model, agent, tool-call names, status and sizes, and invoked skill ids flow with or without consent. The plugin posts contract-3 request, step and tool spans to the loopback receiver, and the OpenCode adapter claims only contract 3. Each step carries OpenCode's own usage integers and cost, carried verbatim. The system prompt, tool definitions, skills listing, prompt text and session title are content, and they flow only under consent. Detail: [OpenCode V2 capture plugin pipeline](architecture.md#opencode-v2-capture-plugin-pipeline-kyberdash-opencode). | Tool inputs and results are not captured. OpenCode 1.x is not supported. Native OpenCode OpenTelemetry is not ingested (it carried no usage at 2.2.x), and the V1 table import is removed ([ADR 0048](../adr/0048-opencode-capture-is-a-v2-only-plugin-pipeline.md)). The OpenCode live gate (runbook §1b) is the proof of live capture; a run passed on 2026-10-31 (OpenCode 2.2.3), with the session title waived as a known limitation. |
| OpenCode plugin (`kyberdash-opencode`) | Loads through the OpenCode 2.x `{ id, setup }` export. It subscribes to the bus (`ctx.event.subscribe()`) and registers the `prompt`, `context`, `model.request` and tool hooks. A request starts at `session.execution.started` and closes at `succeeded`, `failed` or `interrupted`. Steps and tools use OpenCode's own `created` timestamps. The outbox holds at most 500 events, sends 50 per POST, backs off 250 ms to 5 s with jitter, and times out each POST at 10 s. Delivery never blocks OpenCode. Duplicates are prevented by ownership, deterministic span ids and cleanup of superseded generations. An execution with no terminal event is emitted once as `unknown` after 30 minutes without events, or at cleanup. | Content flows only when `~/.kyberdash/opencode-plugin.json` holds `"version": 1` and `"content": true`. The owner sets it in the file: the Settings switch and the command that set it are not in the current program ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696)). The `KYBERDASH_OPENCODE_CONTEXT` override takes precedence. Install never turns content on. The endpoint is the loopback receiver, and `OTEL_EXPORTER_OTLP_ENDPOINT` is not read. Versions below 2.2.1 are unverified. |
| Factory (Droid) plugin (`kyberdash-factory`) | Session, turn and tool spans from Factory's hook events, posted to the loopback receiver as contract-1 OTLP/JSON spans (missing or empty `KYBER_OTLP_PORT` uses 4318; an invalid value spools with no network route); the `droid` adapter claims only the `factory.*` envelope. Model, tool name, tool status and byte sizes flow with or without consent; the prompt text is content and flows only under consent. Detail: [Factory (Droid) capture](#factory-droid-capture-the-plugin-path-and-the-file-path). | The hook payload carries no counter, so every token class reads `not_measurable` with a reason naming the file-source pairing — never zero. The counters arrive beside the turns through the **live counter pass**, which reads the session's own companion file while the session runs ([where the file rows come from](architecture.md#where-the-factory-file-rows-come-from)). The prompt text is content and flows only under the consent. `kyberdash kyber capture plugin install --harness factory` publishes the plugin and asks Droid to install it. The Settings switch still does not set that consent. Where the file source observed the same session, the two are split rather than summed: the plugin rows are the session's turns and the file rows are its counters and its cost. |
| Factory (Droid) file source | The Factory transcripts under `~/.factory/sessions`, with the counters read from the companion `<session-id>.settings.json` (`tokenUsage`: input, output, cache creation, cache read, thinking) and the session's `model`. The same transcript adds the session's tool calls, its active duration and its title. The session total is stored once as session usage; per-call and per-turn tokens are not measured. Cost is calculated from published rates in the bundled rate table. Read by the refresh, and — for the sessions the plugin captured — by the **live counter pass** on every job-host tick. | Factory records usage at session level, not per message, and documents no per-request token source for built-in models, so no per-call figure is shown. A child session's counters come from the child's **own** companion file; the parent's `childInclusiveTokenUsageBySessionId` map is the parent's aggregate view of its children and is never a token source. |
| Kilo Code | Local shared-runtime SQLite store (`~/.local/share/kilo/kilo.db`) and legacy store (`.../globalStorage/kilocode.kilo-code`) ingested by the C# SQLite source reader (one unit per conversation, parser contract `4`) under harnesses `kilo-shared-runtime` and `kilo-vscode-legacy` (`KILO_PARSER_CONTRACT_VERSION` 4). `kiloReader` (`dash/src/synth/readers/kilo.ts`) is the content half of the same store: one turn per token-bearing assistant message, `nativeRecordId` equal to the Kilo `message.id`, paired to the parser's calls by `pairingId` rather than by position. Flat token fallbacks (`tokens_input`, `tokens_output`, `tokens_reasoning`, `tokens_cache_read`, `tokens_cache_write`) validated via `finiteOrUndefined`; `type: 'markdown'` parts recognized as substantive output. Zero-record checkpoints re-parsed on contract invalidation. When stored `parserContractVersion` differs from the descriptor, `recordCount` is rebuilt from live records attributed to that source plus records created in the pass; revision-token and `lastStatus` changes accumulate `(previous?.recordCount ?? 0) + created`. | Parsed from native SQLite tables (`session`, `message`, `part`); flat token counters and markdown part types supported, and the content buckets in [Kilo Code OTLP surface](#kilo-code-capture-plugin-and-why-not-otlp) come from `message` and `part` rows. Its OTel surface is now documented and is **not ingested**: Kilo emits no model spans, usage or content. In the design the Settings drawer row installs and removes the capture plugin (Enable and Disable); today nothing does ([issue 700](https://github.com/dpalfery/kyber-weave/issues/700)). Usage collection is gated on folder import, which is scheduled off by default. |
| Devin | File-source ingest reads CLI transcripts under `~/.local/share/devin/cli/transcripts/` and the Devin CLI `sessions.db` `message_nodes` conversations, one unit per session, read by the C# SQLite source reader. Discovery and parse do not require `devin.acuUsdRate`; a missing or non-finite rate still yields token/tool calls with `costIsCalculated: true` (cost not measured; `costUSD: 0` is never a measured zero). Doctor names the missing rate when sessions exist. | Set `devin.acuUsdRate` in `~/.kyberdash/config.json` to price ACU usage; until then cost is unpriced, not absent. |
| Warp | SQLite history under the Group Containers path is read by the C# SQLite source reader: a read-only open, with immutable and cache-copy fallbacks under `<state>/sqlite-ro`, one unit per conversation. Warp exports one token total per model, so there is no input/output split. Readable source bytes produce records even when copyfile(2) returns EPERM/EACCES; a source that cannot be read, and a cache copy that cannot be written, are each recorded by the import as `SQLITE_SOURCE_UNREADABLE` with the reason, instead of empty sessions. | Owner grants Full Disk Access (macOS) when the source path is TCC-denied; no fabricated rows. Token counters are shown only where the exchange reports them, otherwise not measured; cost is calculated from published rates at read time. |

## Per-harness OTel collection matrix

"Collected" is three stages, and an owner's "no data" complaint is usually a stage-1 or
stage-2 fact, not a receiver defect. The receiver and adapter vote are generic: no harness is
filtered out by name. The matrix below states, per OTLP adapter, whether spans are emitted,
where a missing stage sits, and whether a record becomes a dashboard-visible session.

- **Ingested** — a canonical `records` row exists for the span.
- **Projected** — the record feeds a `session` row the ASAD payload reads.
- **Visible** — the session appears in the Sessions rail with `not_measurable` markers for
  absent dimensions.

| Harness (OTLP adapter) | Emits today? | Gap layer | Ingested | Projected | Visible |
|---|---|---|---|---|---|
| `claude-code` | yes — counters and content (opt-in env) | none (reference) | yes | yes | yes, measured |
| opencode — native (`service.name=opencode`) | no. Native spans carry no contract-3 marker and no adapter claims them; they quarantine as unclaimed. (In the 2026-10-30 measurement, 0 of 55,261 native spans carried usage at 2.2.x.) | none by design ([ADR 0048](../adr/0048-opencode-capture-is-a-v2-only-plugin-pipeline.md)) | no | no | no |
| opencode — plugin (`kyberdash-opencode`) | Contract-3 request, step and tool spans with OpenCode's usage and cost; system prompt, tools and skills under consent | none; the OpenCode live gate passed on 2026-10-31 (OpenCode 2.2.3, [runbook §1b](runbook.md#1b-opencode-capture-enable-and-verify)) | yes | yes | yes, measured for usage and cost; content `not_measurable` with a reason while consent is off |
| droid — plugin (`kyberdash-factory`) | Contract-1 session, turn and tool spans with the model, the tool name and the byte sizes; the prompt text under consent | none by design: the hook payload carries no counter, so the token classes read `not_measurable` with a reason naming the file-source pairing | yes | yes | yes, measured for the turn and tool structure; the token classes `not_measurable` with a reason |
| droid — native (`gen_ai.agent.name=droid`) | no. No adapter claims a native span: the `droid` adapter recognises only the plugin envelope, and the native `genai` fingerprint sits on the trace root alone, so a real turn's group scores 0.5 against the registry's 0.6 threshold. A native span quarantines as `unclaimed`, its decoded packet kept as the audit evidence. (Measured against real captured spans: accepted 0, quarantined 2.) | none by design for spans ([ADR 0055](../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md)); the native **metrics** path stays a capture / owner gate | no | no | no |
| pi | stopped (last emitted Oct 22–25) | capture / environment | when emitting: yes | yes | yes, while emitting |
| copilot (chat) | stopped (last emitted Oct 22–25) | capture / environment | when emitting: yes | yes | yes, while emitting |
| antigravity | stopped (last emitted Oct 22–25) | capture / environment | when emitting: yes | yes | yes, while emitting |
| codex OTLP | only when the owner points its exporters at the collector | capture / owner gate | when emitting: yes (allowlist-persisted) | yes | yes, while emitting |
| gemini | attribution-only survey family; never a stored harness; yields to antigravity | n/a | n/a | n/a | n/a |

The OpenCode plugin's missing-usage gap was the one code defect this matrix exposed. The V2 plugin now
carries usage, and the [shared canonical projection](architecture.md#the-shared-canonical-projection)
builds those sessions. The e2e conformance spec replays recorded OpenCode 2.2.1 events through the
production plugin, receiver, adapter and projection (`dash/e2e/harness-collection.spec.ts`). That
proves what the dashboard renders from the replay. It is not proof of live capture. The live proof is
the OpenCode live gate, the procedure in runbook §1b, which compares the dashboard's figures with
OpenCode's own totals. Every other "no" is quarantine-by-design or a capture-side exporter stop. A
per-source "last emitted" signal that would
make a stopped exporter distinguishable from one never configured remains the
[capture follow-up](../todo/opencode-plugin-token-usage-capture.md).

## In-app collection enablement

> **Mostly not in the current program.** The C# engine switches no harness on or off from the
> drawer. `kyberdash kyber capture plugin install --harness factory` installs the Factory plugin;
> OpenCode install is still missing ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696)).
> The Factory consent verb only writes the consent file. The
> [runbook](runbook.md#harness-opentelemetry-capture) lists what is missing and the issues that track
> it. The Settings-switch path in this section describes the design.

The Settings drawer in the web dashboard (and `kyberdash kyber capture`) can switch OTLP
collection on or off for two of the eight registered harnesses by editing their config keys:
Copilot and Claude Code. OpenCode, Kilo Code and Factory install or remove their capture plugin
instead of editing a key, and that never turns the OTLP receiver on. OpenCode's switch also sets
content consent, and so does Factory's: the confirmed switch is the consent, and the confirm
states what it does to the owner's text before it is applied. The explicit consent verb and the
owner's own edit of `~/.kyberdash/factory-plugin.json` turn the Factory prompt recording off
again without disabling the capture. OpenCode and Factory
write no config key. Codex, pi and Antigravity
are reported read-only. Enabling a key writer edits the harness's own config and, on a real
enable, turns the OTLP receiver on; it is not evidence of collection. The inventory rows above
stay gated on an owner capture: a green enable proves keys were written, not that the harness
exported a turn. See the
[runbook](runbook.md#harness-opentelemetry-capture) and
[ADR 0031](../adr/0031-kyberdash-capture-command-owns-harness-telemetry-keys.md).

## Kilo Code capture plugin and why not OTLP

**[VERIFIED]** Kilo Code's OTLP export is switched on **only** by `OTEL_EXPORTER_OTLP_ENDPOINT`
in the process environment (`packages/core/src/observability/otlp.ts` in
`Kilo-Org/kilocode` at `42530c80`, read 2026-10-21). No config key sets the endpoint. Traces go
to `/v1/traces` and logs to `/v1/logs`, with `service.name` `opencode` and resource attributes
`opencode.client` (`cli` by default, `vscode` from the extension), `opencode.run` and
`deployment.environment.name`. AI SDK span recording is explicitly off upstream
(`experimental_telemetry: { isEnabled: false }` in `packages/opencode/src/session/llm.ts`), so
the stream carries Effect application spans and logs only — no model call, no token usage and no
prompt or completion content. The one on/off key, `experimental.openTelemetry`, gates Kilo's
PostHog product analytics, defaults to `true`, and is not a local export switch.

KyberDash ingests no Kilo OTLP and claims nothing from it. A `Session.*` span is claimed by no adapter:
the OpenCode adapter claims only the contract-3 spans of its own plugin ([ADR 0048](../adr/0048-opencode-capture-is-a-v2-only-plugin-pipeline.md)),
so the span quarantines as unclaimed. `Tool.execute` carries `tool.name` rather than `gen_ai.tool.name`, so
`canonicalOp` returns `unspecified`; HTTP spans are structural. Resource attributes and
`service.name` are never attribution evidence
([ADR 0009](../adr/0009-multi-signal-ingestion-span-shaped-record.md)). Setting the endpoint by
hand therefore adds quarantine noise and produces no record. Kilo usage
comes from kilo.db through folder import. The Settings drawer has no Kilo Code row today, so nothing
there installs or removes the plugin ([issue 700](https://github.com/dpalfery/kyber-weave/issues/700)).

**What does carry the missing buckets: the capture plugin.** Kilo is an OpenCode fork and loads
any module in `~/.config/kilo/plugin/` whose default export is `{ id, server }`. Its plugin hooks
run while each model request is built, upstream of the layer that switches AI SDK spans off:
`experimental.chat.system.transform` sees the assembled system prompt (persona, agent prompt,
environment block, skills catalog and instruction files), `tool.definition` sees each offered
tool's description and schema, and `chat.params` sees the agent, model and provider
(`packages/plugin/src/index.ts` and `packages/opencode/src/session/llm/request.ts` in
`Kilo-Org/kilocode`, read 2026-10-21; verified live against Kilo 7.4.16: one run captured a
27 KB prompt containing the project's `AGENTS.md` text and the skills catalog, plus 18 tool
definitions). Nothing installs this plugin today ([issue 700](https://github.com/dpalfery/kyber-weave/issues/700)); this
paragraph describes the retired engine's one. Its `enable` command installed one plugin file,
`kyberdash-capture.js`, that appends to `~/.kyberdash/capture/kilo` (content-addressed `blobs/`
plus an `index.jsonl` with one line per model call); it has no network code. Process-lifetime
maps are bounded: at most 256 cached system-prompt sessions and 256 tool hashes, oldest
evicted FIFO (eviction loses nothing durable — the next hook recomputes the same content
hash and re-caches it while full bodies stay in blob files), and at most 512 tightened paths. `disable` removes
the file only while its digest still matches the receipt. The hooks are `experimental.*`
upstream, so `status` reports the call count and last-call time, and a Kilo that stops emitting
reads as "none yet", not as an error.

The content Kilo does supply is file content, read from `message` and `part` rows by
`kiloReader`, plus the plugin's store joined by the user message an assistant message answers
(`parentID`) and the nearest call in time
([ADR 0029](../adr/0029-kyberdash-per-bucket-otel-first-content-precedence.md)
leaves the file reader as the per-bucket baseline; with no Kilo OTel content, this reader is the
whole of Kilo's content):

| Content bucket | From kilo.db? | Notes |
|---|---|---|
| `conversation_history` | Yes | The preceding user text and the assistant `text` / `markdown` parts. |
| `tool_result_content` | Yes | The output a tool part's `state` recorded when it completed or errored. |
| `toolCalls` / `toolResults` | Yes | `callID`, `tool`, `state.input`, `state.output`; a `status: 'error'` state sets `isError`. |
| `system_prompt` | Plugin store only | From the capture plugin for turns it recorded, including the skills catalog and instruction files; otherwise honest `not_measurable` — kilo.db stores no runtime prompt. |
| `tool_definitions` | Plugin store only | From the capture plugin for turns it recorded; otherwise honest `not_measurable`. |
| `instruction_context` | No | Honest `not_measurable` — it is inside the captured system prompt and not separable from it. |
| `schema_cost` | No | No schema or cache-write charge data. |

`reasoning`, `patch`, `step-start`, `step-finish`, `file` and `compaction` parts are not content
buckets and are never promoted to one. An absent bucket stays absent, never zero
([honest unobservability](../rules/honest-unobservability.md)). The legacy
`kilo-vscode-legacy` task tree (`ui_messages.json` under the VS Code globalStorage directory)
carries no reader-compatible parts, so every content bucket stays `not_measurable` there — its
`READER_UNMEASURABLE` row lists all canonical content keys, and per-record measurability keys on
the harness id for that one id (see
[architecture](architecture.md#kilo-code-content-reader-and-id-based-pairing)).

## Factory (Droid) capture: the plugin path and the file path

**[VERIFIED]** Factory is **one** harness under one canonical id, `droid`, reached through two
capture sources ([ADR 0055](../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md)):

- the **plugin** source: the Kyber-owned `kyberdash-factory` plugin, whose hook events arrive over
  OTLP as contract-1 spans in the `factory.*` namespace;
- the **file** source: the Factory transcripts under the Factory root, whose counters come from the
  per-session companion file `<session-id>.settings.json` beside the transcript, and whose tool calls,
  active duration and session title come from the transcript itself, read by the transcript content
  reader (`dash/src/synth/readers/droid.ts`).

The two are never merged into one turn and never counted twice: they are split by what each can
measure. The plugin rows are the session's **turns**; the file rows are its **counters** and its
**cost**, and, where the transcript has tool calls, its **tool calls** and its **duration**. The web
dashboard renders these figures from the engine's payload, so it needs no change for them. The rule
that assigns each figure to its source, and the figures it assigns, are in
[the Factory source-precedence rule](architecture.md#the-factory-source-precedence-rule).

### What the plugin measures

| Dimension | From the plugin | Notes |
|---|---|---|
| Session boundary | `factory.session` spans at `SessionStart` and `SessionEnd`, carrying `factory.session.id` and `factory.cwd` | The cwd is a path only. |
| Turn boundary and timing | `factory.turn` spans — one at `UserPromptSubmit`, one at `Stop` — carrying `factory.session.id` and `factory.message.id` | The prompt and the completion of one turn are two spans sharing one trace id, so the completion cannot replace the prompt's row. |
| Model | `factory.model.id`, present only when the hook payload names a model | Absent stays absent: the model is never guessed or defaulted. |
| Tool invocations | `factory.tool` spans at `PreToolUse` and `PostToolUse`, carrying `factory.tool.name`, `factory.tool.status` and `factory.tool.error_type`, and `factory.tool.call_id` only when the payload carries one | Factory's documented hook payloads carry no call id, so the tool span anchors on the session id and every tool call of one session collapses onto one span: the plugin cannot count a session's tools. Where the transcript has the session's tool calls, they are the count, and the plugin's tool spans are not counted for that session ([ADR 0055](../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md), amended 2026-11-09). The tool's arguments and result **text** are not captured; only their sizes (`factory.tool.input_bytes`, `factory.tool.result_bytes`) travel. |
| Child sessions | **None.** The `SubagentStop` event produces no span: Factory's documented payload for that event carries `task_name`, `task_result`, `task_error` and `stop_hook_active`, and no child session id — the common `session_id` is the **parent's** session, so a span there would name the parent as the child. The event is **not registered** either, so no process is spent on it | The plugin path contributes no parent-child linkage of its own. A child session is discovered by the file source as its own session, and its counters are paired from its own companion file. |
| Prompt text | `factory.turn.prompt.text`, capped at 64 KiB and marked when it is cut | **Content**: it travels only under consent — and the store's gate strips it from a **claimed** envelope while the consent is off, so a span the plugin parked under consent-on and re-delivered after consent-off is not stored with the text. The text the consent allowed is filed as the session's own `conversation_history` part, so the session view shows what was asked; the **prompt turn** whose prompt the consent withheld declares it `not_measurable` with a reason that names the consent. The plugin's **completion turn** for the same turn carries no prompt by construction, so it says nothing about one. |
| Token counters | **None.** The hook payload carries no counter, and Factory exports no token or cost data as customer OTEL metrics | Every counter class is declared `not_measurable` with a reason — never zero. |
| Cost | **None.** No figure is fabricated and no rate table is applied to a plugin row | A plugin row's cost is absent, not zero. |

### What the file source measures

The Factory file provider (`dash/src/providers/droid.ts`) reads the transcript for the session
id, its title, the user message, the assistant turns, their tool calls and results, and the active
time between them, and reads the companion
`<session-id>.settings.json` for the counters and the session's model:

| Dimension | From the file source | Notes |
|---|---|---|
| Token counters | `tokenUsage` — `inputTokens`, `outputTokens`, `cacheCreationTokens`, `cacheReadTokens`, `thinkingTokens` — from the companion settings file | The companion file is the counter source; `~/.factory/settings.json` is not. |
| Counter attribution | Session totals are stored once as session usage; per-call and per-turn tokens are **not measured** | Factory records usage at session level, not per message, and documents no per-request token source for built-in models. A per-call figure would be one KyberDash does not measure, so it is never shown. |
| Model | The companion file's `model` key | The session's model, not the per-turn model. |
| Cost | Computed from the bundled rate table against that model. `MiniMax-M3.1-Flash`, the model the `minimax-m3.1-flash` sessions run, is bundled at $0.15 per million input tokens, $0.60 per million output and $0.015 per million cache read | Factory reports no cost figure, so this is KyberDash's own arithmetic and not a Factory-reported number. The rate is from MiniMax's pricing page (https://platform.minimax.io/docs/guides/pricing), retrieved 2026-11-09. MiniMax publishes no cache-write rate, so that class has no published rate and the table applies its default multiple of 1.25 times the input rate. That multiple is not a published rate; the cache-write cost of this model is therefore not measured, and the table default is open to removal under the no-estimate rule. |
| Tools | Each assistant `tool_use` block is one tool call (its id, name and arguments). The matching `tool_result` in the next user message gives its text and `is_error`. The content reader produces these records, and the provider still names the tools and the shell commands each call ran | In a paired session the transcript is the session's tool source wherever it has a tool record, and the plugin's tool spans are not counted for it: one source per session ([the Factory source-precedence rule](architecture.md#the-factory-source-precedence-rule)). |
| Duration | The **active duration** of each emitted assistant call (an llm record): its timestamp minus the **boundary**. The boundary is the last human prompt, meaning a user message with text other than `<system-reminder>` text and a parseable timestamp, or the last emitted call with a valid timestamp. An emitted call is an assistant message with a tool call or text. A user message that carries only tool results is not a boundary, so the tool execution time sits inside the active duration of the call that follows it, and think time between prompts does not count | Only string timestamps count. A missing, unparseable or negative interval is absent, never zero: a negative interval is rejected, and a call with no earlier boundary carries no duration but still becomes the boundary. An unparseable or missing user timestamp keeps the last valid boundary. A rejected (negative) or timestamp-less call does not move the boundary. A paired session's `duration_ms` is the sum of its file source's llm records' active durations. `tool.invoke` records are excluded, so tool time, which already lies inside those durations, is never counted twice. The plugin's spans are not summed, because they start and end at the same instant. |
| Session title | The `title` on the transcript's `session_start` entry, trimmed, carried on each call and stamped as `kyber.session.label`, trimmed again and capped at 200 characters, which the session label prefers | Droid's own title, not a summary. An untitled session falls back to `<harness> session` (`Droid session`): the naming rule rejects the machine labels `factory.session`, `factory.turn`, `factory.tool` and `droid:<token>`. |
| Pairing key and contract | Each provider call is paired with its transcript turn by `pairingId`, the assistant entry's `id`, not by position. An assistant entry with no `id` is keyed `msg-N` on both sides, where N counts the calls emitted before it, so the reader and the provider agree on the key. The `droid` parser contract is **2** | Contract 2 re-synthesises stored Droid sessions, so earlier sessions gain tools, durations, titles and the new rate. The CLI report cache version is `droid-completeness-v1`. |
| Content | The content reader files each assistant text block as a `conversation_history` part, so the session view shows what Droid said. The file source also carries the session's first user message as the call's `userMessage`, which the outcome analysis reads and the raw record keeps | **This content is not governed by the consent file.** The plugin path is where the prompt text comes from, and only under consent. The file source's text, like its first-message fragment, is read from the transcript whatever the consent says (see the consent section of this document). |

### Where the file rows come from

The file source is read twice over, and both reads write the **same** rows.

- The **refresh** reads every Factory session under the history window, and only when a run is
  allowed to read folder sources at all — `settings.folder_import.scheduled` is **off** by
  default, so an unattended run reads none.
- The **plugin-captured counter pass** (`JobSchedulerService.RefreshPluginCapturedCounters`), run
  on every refresh and every maintenance tick, reads the sessions the **plugin** captured, found
  through the `droid` reader's own discovery. A
  live Factory session therefore reaches the dashboard with its totals rather than waiting for a
  folder import that is off by default. A paused install runs it on neither.

Both reads go through the same provider and the same synthesizer, so the rows carry the same
identity and a later folder import **replaces** the live rows rather than adding a second copy
of the same counters. The pass reads only sessions the plugin captured, and it runs under the
caller's job guard. Detail: [where the Factory file rows come
from](architecture.md#where-the-factory-file-rows-come-from).

### The model a Factory session publishes

A Factory session's model comes from the source that **measured** it, and the two sources do not
measure it the same way.

- **The plugin's turn** names a model only when the hook payload carries one, as
  `factory.model.id`. Factory's own hook payload documents no model field, so a plugin-sourced
  turn **generally names none** — and an absent model stays absent all the way down: the
  adapter never defaults one.
- **The file source** reads the session's model from the per-session companion settings file
  beside the transcript (`<session-id>.settings.json`'s `model` key) and publishes it under its
  **wrapper-stripped** name: the `custom:` prefix, any bracketed proxy suffix and the trailing
  date suffix are removed (`custom:GLM-5.1-[Proxy]-0` → `GLM-5.1`). A companion file that names
  no model leaves the file source with its own long-standing placeholder, `unknown`; that
  placeholder is the file source's, not a measured model, and the plugin path never produces
  one.

The session then publishes **one** model: the model of its **turn records** when a turn record
names one, and where no turn record names a model, the **counter record's** model. A turn's own
model always wins, so a paired session publishes one model and never two, and a session whose
sources named no model at all publishes none — never a default, never a guess. The same split
that decides the counters decides the model.

`~/.factory/settings.json` is never a model source. It has no top-level `model` key: the model
lives in nested per-role blocks (`sessionDefaultSettings.model`, `missionModelSettings.workerModel`,
`subagentModelSettings.{light,medium,heavy}Model`, `compactionModel`), and reading one would
attribute a subagent's model to its parent.

### The honest token position

A **plugin-sourced row cannot measure a token counter**. It says so: the counter classes
(`token_usage`, `output`, `cache_read`, `cache_creation`) are declared `not_measurable`, and the
reason names the file source and the session-id pairing as where the number comes from — the
Factory session file's companion settings supply it when that session's id matches a file-sourced
session. The reason states the rule, never the outcome: it never claims the counter was
measured.

The plugin path's reason names **three** things: the harness, the metric that is missing, and
the file source and the session-id pairing where the number would come from. It is **static** —
the adapter cannot know whether a file row will pair — so it names the **rule**, not the
outcome. The **native** path's reasons are different, and stay different: a native Factory span
has no companion settings file of its own to pair with, so its reasons name the harness and the
metric alone. Naming the file source there would point at a pairing that can never happen.

The pairing is **exact session-id equality** — no fuzzy join, no time window, no
counter-equality join. A plugin row whose session id matches a file-sourced session is the same
Factory session, and the two sit in one `droid` harness bucket; one that differs is a different
session and keeps its own honest declaration.

**Tokens are never fabricated and never reported as zero.** A missing counter stays missing; a
session that no source measured reads `not_measurable` with a reason, not `0`. The plugin never
reads the transcript and never writes a zero. The **file source is the only source of Factory's
counters**: the plugin contributes no counter, so the numbers come from the companion settings
file and from nowhere else.

### A child session's tokens

A Factory child (subagent) session is a **first-class session on disk**: it has its own
transcript and its own companion settings file, so the file source discovers it as its own
session. Its counters come from **its own** companion file, `<child-id>.settings.json`, paired by
the same exact session-id equality as any other Factory session — the child's plugin rows and the
child's file row pair exactly as a parent's do.

The **parent's** companion file carries a `childInclusiveTokenUsageBySessionId` map, and that map
is the parent's **aggregate view of its children** — the parent's own total together with each
child's. It is **never a token source**:

- a child's usage is never folded into the parent's session totals, and
- a child is never given the parent's counters, nor another child's.

A child that measured nothing — no companion file of its own, or one carrying no `tokenUsage` —
reads `not_measurable` with a stated reason. It never borrows.

### The native export

Factory's own OpenTelemetry export is an **authorized complementary** path, never the primary
one, and **KyberDash claims no native span**: the `droid` adapter recognises only the plugin
envelope, so a native span leaves the corpus for quarantine as `unclaimed`, its decoded packet
kept as the audit evidence. What remains of the native path is its **metrics**, and those are
tokenless by Factory's own documentation. The export also carries no subagent lineage. See
[the architecture](architecture.md#factorys-native-opentelemetry-path-authorized-complementary)
for the vocabulary, the `POST /v1/metrics` route and the withdrawal of the native span claim.

**The export's effective shape is reported, and it is not the endpoint.** The endpoint says where
the export sends; the shape says what it sends, and the two are configured by different rules.
The **format** (`legacy` | `genai`) follows precedence — the organisation's `telemetry.format`
wins, and where it is set the machine's `OTEL_TELEMETRY_FORMAT` is not read at all, and anything
unrecognised resolves to `legacy`. The **granularity** (`user` | `aggregate`) follows
most-restrictive-wins rather than precedence, so `aggregate` beats `user` whichever level each
came from; a value that exists and cannot be read resolves to `aggregate`, the restrictive one,
while a granularity nothing pinned stays `user`, the documented default. The **message-content
switch** follows precedence for the organisation's `telemetry.logMessageContent`, and the
granularity overrides every content opt-in — `aggregate` carries no per-individual content. The
organisation's **`enabled` master switch** decides whether the export runs at all: `true` keeps it
on even where `OTEL_CUSTOMER_ENABLED=false`, `false` keeps it off even where
`OTEL_CUSTOMER_ENABLED=true`, and omitting it falls back to that machine variable. The status row
names each value and **which level pinned it**, so a reader sees an export that is switched off
rather than one that is merely pointed somewhere else.

**What the consent governs, and what it does not.** KyberDash's consent file governs **the
capture plugin's prompt text on the wire and at the store, and the content of Factory's native
OpenTelemetry route**. It does **not** govern the Factory **file source**, which stores the owner's
first message fragment (up to 500 characters) whatever the consent file says — that route is
outside the consent's reach. The two routes it does govern are governed differently: the plugin's
own hook runner reads the consent on every event and publishes the prompt text only when the
consent is on, while on the native route the **harness's own message-content switch** decides
whether the export carries content at all and KyberDash's consent decides whether that content may
be stored. The native gate runs at the ingest seam, before the normalization and before the
quarantine write, so the text reaches neither a record nor a quarantine packet; it has a
**fail-closed arm** — a span that belongs to **no** harness has an unknown origin, so its
content is stripped too, which covers a Factory child that arrives before its root across a
batch boundary — and a **claimed** span of another harness keeps its content, so another harness's
own content is untouched. **The plugin envelope is the one claimed span the gate does reach.**
The plugin gates its own prompt at emission, but the emission gate is not the last gate: a span
the plugin **parked** because the delivery failed is re-delivered from its spool without the
consent being read again, so the store's gate names the envelope's own `factory.turn.prompt.text`
among the attributes it strips and applies the verdict to a **claimed** Factory envelope. The
envelope's identity attributes — the span id, the session id, the model, the tool name — are
measurements, not content, and survive the gate; the plugin's tool attributes stay off the
content list, because the plugin publishes tool arguments and results as byte counts, never as
content.

**An organisation's hard controls can refuse the route or make it inert.** `strictKnownMarketplaces`
makes the higher-level list the ceiling for marketplace sources, `strictEnabledPlugins` makes the
`enabledPlugins` map the exhaustive plugin allowlist — so a user-scope install is rejected — and
`allowManagedHooksOnly` drops user- and project-level hooks, so the plugin can install, register
as enabled and **never fire a hook**. KyberDash works around **none** of them: the only way to
add a marketplace or an enablement without the harness's commands is to write the owner's
settings file, which KyberDash never does. The first two are **visible** — the harness's command
fails, and the refusal is reported with the harness's own stderr quoted. The third is **silent**,
so the surfaces must not read "installed" as "capturing".

**Native metric points are stored, not projected.** A decoded metric point becomes **one row per
distinct decoded point** in the canon store's own `metric_point` table — a point's identity is a
content digest **of everything the row carries, including the interval the point's measurement
covers**, so a re-delivered point lands on the row it already occupies instead of beside it, and
the same measurement over a different window is a different point rather than a second delivery of
the first — and nothing projects it: the canon projection and the dashboard have no metric
concept. A metric point is a stored fact, not a figure the dashboard shows, and no reader is told
a metric was measured and shown as one.

The row carries what the point measured: the metric's name, kind and unit, its aggregation
temporality, the point's timestamp, **the start of the interval the point's measurement covers**,
and its value or its count and sum, the point's attributes, the resource attributes, the scope,
and the exporter's `service.name` as the row's **source**. A point that carried no value of its
own keeps the value absent, never zero, and a point that declared no interval carries none —
absent, never a fabricated zero.

**The row stores the exporter's own content, verbatim.** `attributes_json` holds the point's own
attributes and `resource_json` the resource attributes, and the store writes both **verbatim** —
it redacts nothing. The receiver is what decides, at the decode seam and before anything is
stored: it strips account identity from the metric **resource** and from the metric **point's own
attributes**, exactly as it does for spans and logs. So `resource_json` carries the exporter's
resource attributes (`service.name`, `service.version`, `os.type`, …), `attributes_json` carries
the point's own attributes, and neither carries `user.id`, `user.email` or `organization.id` —
Factory's native export puts those identity keys on every data point, and the receiver is where
they are dropped, so they never reach the stored row. The keys that survive are the correlation
and usage evidence: `session.id`, `conversation.id`, the whole `gen_ai.*` namespace, and the
point's own measurement attributes such as `model.id` or `skill.name`. Those are not identity, so
they are kept.

A metric point has **no span**, so its row carries **no harness attribution** — there is no span
to fingerprint — and the exporter's `service.name` is a source, not an attribution. That is also
why a **scoped per-harness wipe cannot clear these rows**: it cannot claim a row it cannot
attribute. No clean removes them, a full one included. The table is created by the
store's own schema with `CREATE ... IF NOT EXISTS`, so the table's own creation needs no version
bump and no migration step: a store that predates the table opens unchanged and grows it on the
next open. A **column** added to the table afterwards is a different matter — the same
`IF NOT EXISTS` leaves an existing table without it — so the interval start landed with the
**schema 23** migration, presence-guarded like the other `ADD COLUMN` steps.

The writer's rule is unchanged: a sink that cannot persist metrics does not offer the port, and
the writer **refuses** the batch rather than accepting one it would drop. The arrival is recorded
as receiver activity under the single `otlp:metrics` key, carrying the number of points the
batch carried.

## Claude Desktop and CLI file-synth parts (issue #216)

**[VERIFIED]** `claude-desktop` and `claude-cli` enter the store through a folder import
as file-synthesized `synth:` spans (wire source `codeburn/claude-desktop` /
Claude CLI equivalents). `ClaudeTranscriptMapper` (`dash/server/KyberDash.Data/Harnesses/Claude/ClaudeTranscriptMapper.cs`, superseding the retired TypeScript `ClaudeContentReader`) maps JSONL entries into `CollectedBatch` records carrying the structured parts and tool schemas the transcript actually supplies — the turn inspector is not inherently empty for conversation content. Closeout of [#216](https://github.com/dpalfery/kyber-weave/issues/216)
is to keep that capture path durable and documented; content is never fabricated.

| Content bucket | From Claude session JSONL? | Notes |
|---|---|---|
| `conversation_history` | Yes | Message text and thinking blocks from the transcript. |
| `tool_result_content` | Yes | When `tool_result` blocks are present. |
| `system_prompt` | No | Honest `not_measurable` — session files omit the runtime system prompt. |
| `tool_definitions` | Conditional | Extracted by `ClaudeTranscriptMapper` from `api-request-shape` entries (`shape.tools`) on turns whose `api-request` names that `shapeHash`. Older transcripts without request-shape entries remain unmeasured (`not_measurable`). |

Prefix-byte reconstruction for `system_prompt` (and `tool_definitions` on older transcripts without `api-request-shape` entries) still requires
`OTEL_LOG_RAW_API_BODIES=1` (same gate as the Claude Code survey row above).
Success for Desktop/CLI file synth is non-empty conversation (and tool results
when present), not a full five-block inspector.

Mapping and coalescence in `ClaudeTranscriptMapper` (shipped after the #216 capture fix):

- `ClaudeTranscriptMapper` resolves `nativeRecordId` from Claude `message.id` (coalescing streamed assistant entries sharing the same non-empty `message.id` in `MergeClaudeGroups`, falling back to equal-usage 60 s merging when absent) and pairs `tool_result` blocks across turns by `tool_use_id`.
- `ClaudeTranscriptMapper` extracts `tool_definitions` from `api-request-shape` entries when present, leaving older transcripts without request shapes unmeasured for `tool_definitions` and all transcripts unmeasured for `system_prompt`.
- `ClaudeTranscriptMapper.Map` implements `IHarnessMapper` (`dash/server/KyberDash.Data/Collector/IHarnessMapper.cs`) and maps all lines in a discovered `NativeSourceUnit` (`unit.RawText`) into normalized `CollectedBatch` sessions and records in a single pass — there is no separate content reader, no per-line UTC `dateRange` filter inside `Map`, and no counter-only fallback pass that strips parts (refresh windowing applies when `IHarnessSourceReader` discovers source units).

Repair for rows ingested before part capture: advancing the Claude family
`parserContractVersion` in the harness-source registry makes prior
`source_checkpoint` rows stale. The next folder import re-reads
the transcripts last active inside the import's window and rewrites all their rows
([ADR 0016](../adr/0016-kyberdash-harness-source-refresh.md)).
Transcripts last active before that window keep theirs.
No command repairs file-synth rows from their stored `raw`, which is the
counter call, not the message body.

## Claude Code OTLP content (live)

**[VERIFIED]** When Claude Code exports text-bearing telemetry, the receiver stores it as
canonical content parts and the turn view renders it — no folder import required. The contract
is `harness === 'claude-code' && op === 'llm.invoke'`; the span name is never consulted (B1),
because Anthropic documents its emitted names as beta and a single rename would otherwise drop
content (R2). Two sources supply the text.

- **The interaction span's `user_prompt`.** A Claude Code interaction span carries no counters,
  so it is quarantined as `non-model span`; its prompt is harvested before the packet is filed
  and attached to every `llm.invoke` child of that interaction — records whose `parentSpanId`
  is the interaction span's id — as one `conversation_history` part per child (Q4). Every API
  call in the turn re-sends the prompt, so the turn's other context still shows as the
  unattributed residual. The span is recognised by `span.type === 'interaction'` **or** the
  name `claude_code.interaction` (B2). When the children arrive before the interaction, the
  prompt waits in `pending_logs`, keyed by trace and interaction span id, under the existing
  TTL; on expiry the prompt survives only in the quarantine packet (B8).
- **The `api_request_body` log event.** Recognised by
  `attributes['event.name'] === 'api_request_body'` **or**
  `LogRecord.body === 'claude_code.api_request_body'`; a Claude event in general is recognised
  by either of those or by the instrumentation scope `com.anthropic.claude_code.events`, and
  that recognition also stamps `harness: 'claude-code'` on the row for wipe scoping (B3). The
  JSON is read from the `body` attribute and parsed into parts (B5): user and assistant text →
  `conversation_history`, `tool_result` → `tool_result_content`, `tool_use` →
  `conversation_history` as JSON, image and document blocks → the placeholder `[<type> block]`
  (never base64), thinking blocks skipped. Message order is kept, and no heuristic
  `instruction_context` split is invented.

A redacted `user_prompt` (`<REDACTED>`) yields no part and a not-measurable reason naming
`OTEL_LOG_USER_PROMPTS=1`. A request-body log that arrives as a file reference (`body_ref`)
instead of an inline `body` yields no part and a reason naming that reference; the receiver
never opens the local path it names — telemetry is not a file-read surface (B3). A body cut at
the sender limit (`body_truncated`) or one that will not parse yields no part and a reason
naming `CLAUDE_CODE_OTEL_CONTENT_MAX_LENGTH`, which is also the knob that raises the ceiling.

Where a bucket gains parts, its per-record `not_measurable` declaration is cleared (B6), and the
turn view marks a block not measurable only when that turn's block has no parts — a turn with a
`conversation_history` part no longer inherits the session's "not measurable" banner. The
quarantine detail route and the turn-view raw-packet disclosure that expose the underlying
packets are in the [runbook](runbook.md#2f-seeing-a-turns-raw-packet).

**Live sender verification is owner gate 1 below.** The receiver contract is covered by a
synthetic-OTLP end-to-end regression through the real receiver and store; no live Claude Code
sender has exercised it on this checkout, so the sender side is
**[NOT LIVE-VERIFIED]**.

**Retention.** Assembled turn text is kept until the operator turns on text deletion, or cleans the
`claude-code` harness or the whole database
([retention policy](runbook.md#4-content-retention-policy)). The engine stores no raw packet.

### Claude request-body correlation

**As built in the C# engine.** An `api_request_body` log produces no record of its own, so a body adds no
zero-count phantom turn. `OtlpLogMapper` parses the body, and `ClaudeRequestBodyCorrelator` attaches
its content to the Claude model call it was sent for, whichever of the log and the call arrives
first. The rules, in order, are in the
[architecture](architecture.md#claude-request-body-log-correlation).

| A body supplies | Where it lands | Not measured |
|---|---|---|
| The system prompt | `system_prompt` content part on the model call | Nothing is split into `instruction_context`, which stays not measurable. |
| Messages, keeping the system, user or assistant role | `conversation_history` parts | Thinking blocks are skipped; an image or binary block is the placeholder `[<type> block]`, never its bytes. |
| Tool-result blocks | `tool_result_content` parts | Content over the size cap is withheld as for any other source. |
| The `tools` array | Tool definitions with the tool name, server and measured schema tokens | A body with no `tools` array (every main-thread body in the recorded export) leaves tool definitions absent. The C# store has no per-record field for a not-measurable reason, so none is recorded. |

The call keeps its own token counts, cost and unrelated parts; only a body's content parts and tool
definitions are replaced. A transcript record is never chosen, because that would replace the content
its transcript supplied. A body cut at the sender limit, sent as a `body_ref`, missing or not JSON
supplies nothing and produces a `CLAUDE_REQUEST_BODY_UNUSABLE` warning (see the
[runbook](runbook.md#1a-enabling-claude-code-content-on-the-sender)). Held bodies are in memory only,
so a restart loses the ones still waiting for their call. The recorded Claude Desktop export attaches
its five readable bodies to the five model calls of the first interaction; its truncated body warns
and leaves its call's counts unchanged. The sections below keep the retired engine's rules and its
snapshot measurements, which the C# matcher reproduces except where noted.


Claude Code logs its `api_request_body` event when a model request starts, but exports the
`llm_request` span only when the request ends. The body therefore usually arrives first. The
log also carries the parent span that was active when it was logged, not the call's own span:
`claude_code.interaction` for a main-thread call, or `claude_code.tool.execution` when the call
follows a tool call. Sub-agent `llm_request` records are children of `claude_code.tool.execution`
and start about 115 ms after it ends. Correlation therefore scopes by **trace** (or by session,
for a body with no trace id), not by parent span. Desktop model-call records are harness
`claude-code`, so the existing enrichment gate admits them.

The retired engine's rule, in order (the C# matcher keeps rules 1 to 3 and the 15-minute hold, and
replaces the quarantine in rule 4 with a warning):

1. **Exact span.** A body whose `(traceId, spanId)` names a record enriches that record. The
   Desktop capture never takes this path (0 of 3,413 trace-bearing bodies at the 2026-10-19
   snapshot); the CLI shape does.
2. **Trace-scoped nearest start.** Otherwise the candidates are the `claude-code` `llm.invoke`
   records in the body's trace. A candidate qualifies when its start is within **2 seconds** of
   the body's timestamp **and** the call had not ended when the body was logged (the body's
   timestamp is no later than the start plus `durationMs`). The **nearest start** wins. A tie, or
   no candidate, leaves the body pending. A call that ended before the body is never chosen, so
   a body waits for its own call instead of attaching to an earlier one.
3. **Session scope for context-free bodies.** A body with no trace id but with a `session.id`
   uses the same rule over the session's `llm.invoke` records. The receiver reads the session key
   from `session.id` as well as `session_id`, so both shapes populate it.
4. **Pending.** A pending body is retried after every span batch and on the service's reconcile
   timer. A Claude request-body log waits up to **15 minutes** (`CLAUDE_REQUEST_BODY_PENDING_TTL_MS`);
   every other log keeps the 5-second default. On expiry a body that never matched is quarantined as
   "identified log remained unmatched past pending expiry". A body with no trace id, no span id, and
   no session id quarantines at once, because nothing can ever scope a match for it. A context-free
   body that names a session always pends for the full window (rule 3), whatever records the session
   holds.
5. **One body per record: the later body wins.** A record that already holds a body stays a
   candidate. When a second body matches it, the body with the **later log timestamp** supplies
   the record's body-derived parts (the same per-bucket merge as before). The earlier body is
   marked enriched as superseded and applies no parts. Neither body waits or is quarantined.
   Arrival order does not matter; the comparison is by log timestamp. The claim (`logId`, the log
   timestamp, and `request_body_id` when present) is kept in the record's `raw` under
   `kyber.claude_request_body`.

**Measured at the 2026-10-19 snapshot** (3,413 trace-bearing body logs): 3,398 (99.56%) resolve to
a unique nearest candidate; no ties; 15 have no candidate; 0 resolve to a call that had already
ended. A body is logged 1 ms after its call's start at the median and 7 ms at p95 (maximum 717 ms),
never before it. Across all 3,456 body logs, including the 43 context-free ones, 98.32% resolve.

### Tool definitions and skill listings from request bodies

**Tool definitions.** Claude Code exports a `tools` array only in some bodies. In the snapshot,
265 of the parseable bodies (7.8% of all body logs) carry one, and they are sub-agent calls. The
rest, including every main-thread body, do not.

- A parseable body with a `tools` array yields `tool_definitions` parts, one per tool, with the
  `server` when the sender named it.
- In the C# engine a parseable body with no `tools` array leaves tool definitions absent (see the table above). The retired engine instead declared `tool_definitions` **not measurable**, with the
  reason "This Claude Code request body carried no tools array, so the sender did not export tool
  definitions for this call." The turn inspector shows that reason. It never shows an empty list,
  because an empty list would claim the call had no tools.
- A later body for the same record that does carry `tools` clears that declaration.
- A later body that wins over an earlier claimed body replaces the record's `tool_definitions`
  parts when the earlier body supplied them, even if the later body has no `tools` array, so the
  earlier body's tools cannot hide the reason. The claim records which buckets its body supplied
  (`suppliedBuckets`), so a `tool_definitions` part that came from the span is kept.
- A body that does not parse yields the body-failure reason instead (see accepted residuals).

**Skill listings.** Claude Code writes its skill listing into a `role: "system"` message: the line
"The following skills are available for use with the Skill tool:", a blank line, then `- name:
description` entries. The body parser keeps that text as a `conversation_history` part and records
the message role on the part ([message role on content parts](architecture.md#message-role-on-content-parts)).
The skills reader takes a listing from a body only when all of the following hold:

- The record has no transcript listing. A recorded `skills_listed` wins, then the Copilot,
  Antigravity, and system-prompt readers run before the body reader.
- The text is a `system_prompt` part, or a `conversation_history` part from a `system` message.
  Text a user or the assistant quoted is ignored, and so are parts from messages with no recorded
  role.
- The entries parse: they are read from the marker to the first non-entry line after them.

The listing is treated as initial, so it replaces the session's effective list. Claude Code sends a
listing when it is (re)issued, and the session-level merge carries it across that session's later
turns. A body cut at the sender's size limit does not parse, so it yields no listing. Stored parts
written before the role field existed carry no role and are ignored, so a record enriched before
this change shows no body listing until its body is enriched again. The startup relink does that
for quarantined bodies ([runbook §2i](runbook.md#2i-claude-request-body-relink-and-quarantined-count)).

### Accepted residuals

Counts from the 2026-10-19 store snapshot. They grow with use, so the owner check reports the
current figures on the day it runs.

- 3,456 body logs, all quarantined before the fix: 3,413 with a trace id and 43 without.
- 3,599 `claude-code` `llm.invoke` records.
- 265 parseable bodies with a `tools` array.
- 308 bodies with the skill listing: 269 parseable and 39 truncated.

| Residual | Size | Handling |
|---|---|---|
| A trace-bearing body with no call starting within 2 s | 15 of 3,413 (0.44%) | Waits the 15-minute TTL, then quarantines with the existing reason. The relink leaves it quarantined. The window is not widened: the nearest same-trace call is 3 to 53 s away, past the roughly 3-second call spacing, so a wider window would attach the body to the wrong call. The C# engine keeps no copy of the body. |
| A context-free body with a session id and no call within 2 s in its session | None of the 43 context-free bodies in the snapshot lacked a unique nearest call. | Pends the full 15-minute window, then quarantines with the existing reason. A tool invocation is never a candidate, so a tool record neither claims the body nor shortens the wait. A body with no trace, span, or session id quarantines at once. |
| A later body that replaces an earlier claimed body and has no `tools` array | Count not measured. | The buckets the earlier body supplied (recorded in the claim as `suppliedBuckets`) are replaced, so the turn shows the not-measurable reason rather than the earlier body's tools. Span-sourced parts in other buckets stay. A claim written before `suppliedBuckets` existed drops `system_prompt` and `tool_definitions` wholesale. |
| A body cut at the sender's size limit (near 1 MB) | 39 of the 308 listing-bearing bodies, the only truncated subset counted | Does not parse, so it yields no parts, no listing, and no tool definitions. The reason names `CLAUDE_CODE_OTEL_CONTENT_MAX_LENGTH`. No copy of the body is kept. |
| A later body that is a side request rather than a retry | 50 records are the nearest match for two bodies | The later body wins. This is one comparison, and it is cheap to reverse if the wrong body shows. |
| Quarantined rows left by the retired engine's one-time startup relink | Rows that were unmatched, tied, older than its 14-day window, or whose stored payload does not parse, at that pass | They stayed quarantined, and a later start did not retry them. The C# engine has no such table ([runbook §2i](runbook.md#2i-claude-request-body-relink-and-quarantined-count)). |

### Enabling Claude Code content on the sender (Q2)

KyberDash does not apply these settings automatically; they are the sender's opt-in, and the
sender's opt-in is the consent ([ADR 0014](../adr/0014-unclipped-turn-inspection-and-copy-out-protocol.md)).
No command writes them into the harness's own user-level config today, so the owner sets them
([issue 694](https://github.com/dpalfery/kyber-weave/issues/694), [ADR 0031](../adr/0031-kyberdash-capture-command-owns-harness-telemetry-keys.md)).

| Setting | Effect | Exposure |
|---|---|---|
| `OTEL_LOGS_EXPORTER=otlp` | Sends Claude Code event logs (including `api_request_body`) to the receiver. Without it, only traces arrive and no request body is sent. | Enables the two settings below; on its own it sends counters and metadata only. |
| `OTEL_LOG_USER_PROMPTS=1` | Exports the interaction span's `user_prompt` as text instead of `<REDACTED>`. | Exports the user's prompt text verbatim. |
| `OTEL_LOG_RAW_API_BODIES=1` | Inlines the raw API request body in the log event. `file:` would spill untruncated bodies onto disk instead. | Exports the full system prompt, tool definitions, and message history verbatim. |
| `CLAUDE_CODE_OTEL_CONTENT_MAX_LENGTH` | Raises Claude Code's 61,440 UTF-16-unit inline-body ceiling (the capture writer sets 1,048,576). | Larger bodies mean more prompt text stored; the ceiling is a size limit, not a privacy control. |

**Data-exposure warning.** With these enabled, the receiver stores the system prompt, tool
definitions, message history, and the user's prompt as plaintext content parts, served on the
loopback-only `/api/kyber/*` API. Assembled turn text is kept until you turn on text deletion
([retention policy](runbook.md#4-content-retention-policy)) or clean the `claude-code` harness or the
whole database. Set them only when you accept that exposure.

### The import-history alternative (issue #216)

A one-off owner run of `kyberdash kyber import-history` fills `conversation_history`,
`tool_result_content`, and (when `api-request-shape` entries are present) `tool_definitions` via
`ClaudeTranscriptMapper` (`dash/server/KyberDash.Data/Harnesses/Claude/ClaudeTranscriptMapper.cs`)
from the session's JSONL transcript. Transcripts never carry `system_prompt`, and older transcripts
without request shapes remain unmeasured for `tool_definitions`, so the OTLP request body above
remains the only route to `system_prompt` and to `tool_definitions` on shape-less sessions. Folder
import is off by default on a schedule since
[issue #319](https://github.com/dpalfery/kyber-weave/issues/319)
([ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md) decision 6); the OTLP
receiver path is the import-free route to live content. This plan neither runs nor changes the
import path.

## Tool extraction support by harness (issue #180)

| Harness | Tool Extraction Status | Implementation / Scope |
|---|---|---|
| Claude Code / Desktop | **Implemented** | Extracted by `ClaudeTranscriptMapper` (`dash/server/KyberDash.Data/Harnesses/Claude/ClaudeTranscriptMapper.cs`) into child `tool.invoke` spans (and `tool_definition` rows from `api-request-shape` entries when present, leaving older transcripts without request shapes unmeasured for `tool_definitions` and all transcripts unmeasured for `system_prompt`); non-document plain-text results bounded at 64 KiB with `content_part_truncation.original_utf8_bytes` and a `Withheld` continuation part. Structured error status preserved. |
| Codex | Deferred | Tracked in follow-up issue [#210](https://github.com/dpalfery/kyber-weave/issues/210). |
| Copilot CLI | **Implemented** (`CopilotCliMapper.BuildToolInvokeRecord`) | `CopilotCliMapper.BuildToolInvokeRecord` (`dash/server/KyberDash.Data/Harnesses/CopilotCli/CopilotCliMapper.cs`) joins journal `toolRequests`, `tool.execution_start`, and `tool.execution_complete` events into child `RecordOp.ToolInvoke` records (`ToolResultContent` parts, populating `Withheld` and setting `PlainText = null` when `ToolContentMeasurer` classifies a payload as `IsDocument`). See [Copilot CLI journal and system prompt](#copilot-cli-journal-and-system-prompt). |
| Copilot VS Code | Deferred | Tracked in follow-up issue [#211](https://github.com/dpalfery/kyber-weave/issues/211). |
| Cursor | Deferred | Tracked in follow-up issue [#212](https://github.com/dpalfery/kyber-weave/issues/212). |
| Antigravity | **Implemented** (`transcript.jsonl`, paired by `last_step_index`, `.db` sources) | Tool calls come from `PLANNER_RESPONSE.tool_calls` and results from `GENERIC` steps, paired to a model call by the lsi rule in [Antigravity transcript pairing](#antigravity-transcript-pairing). Covers file-based sessions only. The status-line source is a non-goal, and OTLP-only sessions get no transcript activity (residual). Tracked under [#213](https://github.com/dpalfery/kyber-weave/issues/213). |
| ZCode | Deferred | Tracked in follow-up issue [#214](https://github.com/dpalfery/kyber-weave/issues/214). |
| OpenCode | **Plugin only** | Listing and invocation come from the V2 plugin's contract-3 spans. File-ingest extraction is not planned: the V1 import was removed ([ADR 0048](../adr/0048-opencode-capture-is-a-v2-only-plugin-pipeline.md)). The earlier tracking reference, [#215](https://github.com/dpalfery/kyber-weave/issues/215), predates that decision. |

## Content collection and display matrix

`HarnessSourceRegistry` (`dash/server/KyberDash.Data/Collector/HarnessSourceRegistry.cs`) registers **`24`** canonical harness IDs across four `HarnessSourceSupport` tiers, and `CodexAdapter` (`dash/server/KyberDash.Domain/CanonAdapters.cs`) adds OTLP `codex` alongside file `codex-cli` for **`25`** canonical harness IDs total (plus `3` excluded IDs `windsurf`, `aider`, and `gemini`, and folded aliases `claude-desktop` → `claude-code`, `cursor-agent` → `cursor`, `copilot-chat` → `copilot-vscode`). In isolated Playwright parity testing (`dash/e2e/harness-content-parity.spec.ts`), **`22`** harnesses are HTTP-testable (`18` `LocalFiles` + `3` OTLP-distinct `copilot`, `opencode`, `codex` + `1` `Unevidenced` `zcode`).

| Support tier (`HarnessSourceSupport`) | Count | Harnesses | Notes |
|---|---|---|---|
| `LocalFiles` | `18` | `antigravity`, `antigravity-cli`, `claude-code`, `cline`, `cline-cli`, `codex-cli`, `commandcode`, `copilot-cli`, `copilot-vscode`, `cursor`, `devin`, `droid`, `kilo-shared-runtime`, `kilo-vscode-legacy`, `kimi-code`, `pi`, `roo-code`, `warp` | All `18` have evidenced local readers and file-harness E2E fixtures (`dash/e2e/file-harness-contracts.ts`). |
| `OtlpOnly` (+ OTLP `codex`) | `3` registry + `codex` | `copilot`, `opencode`, `copilot-agent` (registry); `codex` (mapped by `CodexAdapter`) | `CanonAdapters.DefaultAdapters` also persists OTLP spans for `claude-code`, `droid`, `pi`, and `antigravity` (`copilot-agent` has no separate OTLP adapter in `DefaultAdapters`). |
| `ClassifiedOnly` (`Reader == null`) | `2` | `claude-unclassified`, `codex-desktop` | Classified fallback IDs with no standalone local reader. |
| `Unevidenced` (`Reader == null`) | `1` | `zcode` | Emits `SOURCE_FORMAT_UNEVIDENCED` when `.zcode/cli/db/db.sqlite` is discovered on disk. |

Read-only inspection of `canon.db` (`schema_version = 30`, `detector_version = 8`) and cross-checks against `OtlpSpanMapperCore`, `KyberBridgeEngine`, and `HarnessSourceRegistry` establish the baseline collection and display gaps tracked by `HARNESS_PARITY_MATRIX` (`dash/e2e/copilot-parity-baseline.ts`):

- **`copilot` (OTLP baseline):** `100%` session/context/schema/token projection and `system_prompt` carry-forward, but `OtlpSpanMapperCore` (`BuildCollectedParts` / `BuildToolCall`) sets `PlainText = null` and populates `Withheld` whenever `ToolContentMeasurer` classifies JSON payloads as `IsDocument` (`content_part_withheld`, returning empty `text` from `KyberBridgeEngine.ToTurnContentEntry`), oversized `system_prompt` parts truncate at 65,536 bytes, and `tool_call_input_text` / `tool_call_result_text` are absent.
- **`claude-code`:** Transcripts lack a `system_prompt` bucket (`0` `system_prompt` rows; system text sits in `conversation_history` role `system`), `llm.invoke` spans project partially into `session_context_turn`, and `tool_call_input_text` is absent (`112/978` `tool.invoke` spans lacked `tool_call` rows in the snapshot).
- **`droid`:** Projected sessions have `0` `session_context` (`no_message_structure`), `0` `tool_definition` rows (`tool_definition_schema_absent`), and `0` `record_token_count` rows (`record_token_count_absent`; counters sit at session usage level), causing per-turn charts to render unmeasurable (`unreachable-drawer`).
- **`antigravity` & `antigravity-cli`:** OTLP `antigravity` sessions can fail `context_unmeasurable` (`no_message_structure`) and emit `0` `tool.invoke` / `tool_call` rows (`tool_invocations_absent`); `antigravity-cli` records statusline/transcript sessions without per-turn charts when `no_message_structure` applies.
- **SQLite & unevidenced ingest errors:** Unreadable or malformed local databases emit explicit diagnostic codes without fabricating sessions — `CURSOR_WORKSPACE_UNREADABLE` (`cursor`), `DEVIN_SESSION_UNREADABLE` (`devin`), `SQLITE_SOURCE_UNREADABLE` (`warp`), and `SOURCE_FORMAT_UNEVIDENCED` (`zcode`), alongside `unclaimed` quarantined OTLP spans and `OTLP_LOG_UNATTRIBUTED` log problems.

## Skill availability by harness

Skills are measured as two independent facts per harness: the **listing** (the skills made
available to the session) and the **invocation** (a skill actually loaded). Each side is
either measured or absent with a reason; an absent side is never zero. The engine and the
payload contract are in the [skills view contract](architecture.md#skills-view-contract).

| Harness | Listed | Invoked | Enabling settings and sources | G0 verification (2026-10-13) |
|---|---|---|---|---|
| Claude Code (`claude-code`, `claude-cli`) | **Measured and served.** An `attachment` entry of type `skill_listing` in the session transcript JSONL (`~/.claude/projects/*/*.jsonl`) with `content` (`- name: description` lines), `skillCount`, `isInitial`, and `names[]`. The C# `ClaudeTranscriptMapper` stores the names (from `names[]`, or the content lines when that array is absent) in `record_skill_listing` on the turn the listing precedes; descriptions are not stored. The summary serves the distinct listed names as `summary.skills_listed`, the skills section serves the whole-list `listed_count` / `listed_uninvoked_count`, and the turn-content route serves each turn's own `skills` entry ([skills view contract](architecture.md#skills-view-contract)). Tool definitions come from the same transcript: each `api-request-shape` line carries the request's `tools`, and every turn whose `api-request` names that shape stores them as `tool_definition` rows. Transcripts written before Claude Code recorded request shapes carry no tool definitions, so their schema ranking stays not measurable. | **Measured and served per session and per turn.** Assistant `tool_use` blocks named `Skill`, from `input.skill`, and user slash commands (`<command-name>`) that name a listed skill, plus the stored `kyber.skills.invoked` attribute. The turn-content route serves each turn's own invoked names and marks the side not measurable when an off-turn record could be a missed invocation ([skills view contract](architecture.md#skills-view-contract)). | No sender setting. The data is read from the transcript by a folder import, a file source. Claude's `ParserContractVersion` is `"3"` (`HarnessSourceRegistry.ClaudeTranscriptV3ParserContractVersion` in `dash/server/KyberDash.Data/Collector/HarnessSourceRegistry.cs`). | **Verified** from real transcripts on the owner's machine. Fixture: `dash/src/canon/fixtures/skills/claude-code/`. |
| Claude Desktop (`claude-desktop`) | **Measured from the OTLP request body** when the body carries the listing, and from the transcript when one is recorded (the transcript wins). Desktop model-call records are harness `claude-code`, so the body path applies to those records. The `claude-desktop` transcript path was not separately checked for a `skill_listing`. | Same extraction as Claude Code, if the transcript carries `Skill` calls (not separately verified). | As Claude Code: the transcript, or the request body. | **Body-sourced listing verified** on the 2026-10-19 store snapshot (308 bodies carry it). Not yet confirmed on a live turn (owner gate 1). Transcript listing still unverified. |
| GitHub Copilot (`copilot`, source `github-copilot`) | **Measured** on `invoke_agent` spans from `github.copilot.context.skills`, a JSON-array string of names. This key is not `gen_ai.skills`. Descriptions come from the `<available_skills>` block in the system-prompt part, when that part is stored. A listing on a rollup `invoke_agent` applies to the turns directly under it. VS Code Copilot records no listing key; its listing is read from the `<skills>` block in the system-prompt part instead, and a prompt with no such block stays not measurable. | **Not measurable** unless a `skill` tool record exists. None exists in the owner's store, which holds only `view`, `task`, `bash`, and `edit` tool spans. | OTLP capture from Copilot ([in-app enablement](#in-app-collection-enablement)). Descriptions need the system-prompt part stored, which the content-enabled capture described in the Copilot Chat row provides. | **Verified** for the listing (one real `invoke_agent` span). Invocation is not measurable in the owner's store. Fixture: `dash/src/canon/fixtures/skills/copilot-chat/`. |
| Copilot CLI (`copilot-cli`) | **Measured** from `system.message` events in `~/.copilot/session-state/<id>/events.jsonl`. The reader attaches the prompt of the same agent (root events carry no `agentId`, subagent events name theirs) to each `assistant.message` turn as a `system_prompt` part, and the skills engine parses the `<available_skills>` block for names, descriptions and derived tokens. Root turns lead, so calls without a message id (rollup legs) that pair by position stay within the root agent's turns; a call past the turn list gets no prompt. | **Not separately verified.** It follows the Copilot rule above: not measurable unless a `skill` tool record exists. | Reads the journal by a folder import, a file source. No sender setting. | **Verified** on a real session on the owner's machine (2026-10-21). Tool definitions are **not measurable**: the journal holds no tool schemas, and the prompt's `<tools>` section is guidance for a subset of tools, not the offered set. |
| Antigravity (`antigravity`, `antigravity-cli`, `antigravity-ide`) | **Measured** on `llm.invoke` spans from `gen_ai.skills`, one string `Active Skills: a, b, ...`. The listing carries names only; descriptions come from each skill's `SKILL.md` (see [Antigravity skill descriptions](#antigravity-skill-descriptions)). `gen_ai.usage.skill_tokens` is the harness-reported per-turn resident size, identical on every turn in the owner's data. The conversation-database path sets no listing key, so a session has a listing only where OTLP spans supplied one. | **Inferred from the conversation transcript** (`<root>/brain/<conversationId>/.system_generated/logs/transcript.jsonl`): a `view_file` whose path's basename is `SKILL.md` counts as one read of the skill named by its parent directory. A read is not proof the skill was followed. A call the transcript covers carries the reads of its own segment as `kyber.skills.invoked`, and `[]` when the transcript was read and named no skill. A turn without the key is not measured. Where no record of a session carries that key, invocation is **not measurable**, with a reason that names the transcript. Where only some turns carry it, invocations are measured over those turns, and the view says how many there are. See [Antigravity transcript pairing](#antigravity-transcript-pairing). | OTLP spans claimed by `antigravityAdapter` (see [Verified harness outcomes](#verified-harness-outcomes)), and the conversation databases read by a folder import, with the transcript read beside each database. No separate skill setting. Parser contract `2`, parse cache version `6`. | **Verified** for the listing (one real `llm.invoke` span). Invocation is inferred from transcript `SKILL.md` reads. Fixture: `dash/src/canon/fixtures/skills/antigravity/`. |
| Pi (`pi`) | **Not measurable**, with a reason that names the absent source. | Parser-extracted names only, where the Pi parser provides them, stored as raw `kyber.skills.invoked`. Wire format **unverified**. | Pi file-source ingest. The Pi parser contract was bumped for the skills work (`PI_PARSER_CONTRACT_VERSION` is `3`). | **Unverified.** The owner's store holds no Pi records. Fixture README: `dash/src/canon/fixtures/skills/pi/`. |
| OpenCode (`opencode`) | **Measured** on `llm.invoke` steps from `opencode.context.skills` (a JSON array of listed skill ids), under consent. When that key is absent or empty, the listing is parsed from the `<available_skills>` block of the captured system prompt. Without consent the listing is not measurable, with a reason. A malformed block yields a named not-measurable reason, never an empty measured list. | **Measured** from the `skill` tool's input id, the skills attached to a prompt, and `session.skill.activated` when it fires. Stored as `kyber.skills.invoked` on the step and de-duplicated per turn. | The V2 plugin (`kyberdash-opencode`) and the consent file. The Settings switch sets neither today ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696)). No OpenTelemetry key. | **Pinned by the replay of recorded OpenCode 2.2.1 events**, and confirmed by the live gate on 2026-10-31 (the listed and invoked skill rows matched OpenCode's own). |
| Other file-ingested harnesses that record invoked names (Codex, Kilo Code, Cline CLI, CodeWhale, OpenClaude, DSH) | No listing source was verified for these in G0. They are **not measurable** until one is. | Parser-extracted names only, where the parser provides them, stored as raw `kyber.skills.invoked`. The parsers' contract versions were bumped for this work (Codex is `3`, Kilo is `4` after the kilo.db reader work). | Dot-folder or file-source ingest through a folder import. | **Unverified.** |
| Any other or unknown harness | **Not measurable**, with a reason. | Only where the parser supplies names. | None beyond the harness's own collection. | **Unverified.** |

**Invoked names on the turn record.** For file-ingested harnesses, the parsers already extract
skill names into `ParsedProviderCall.skills`. The synthesizer stores them on the turn record as
the raw attribute `kyber.skills.invoked`. The list is de-duplicated and kept in first-seen order,
and the key is absent when there are none. The one exception is the Antigravity family: a call the
transcript covers keeps `[]`, which is a measured none, while an uncovered call has no key. Absent
means not measured, and `[]` on the payload is the measured none described in the
[skills view contract](architecture.md#skills-view-contract).

**Listing precedence (Claude Code).** `ClaudeTranscriptMapper` keeps skill names only in `record_skill_listing` (ignoring `isInitial`, performing no `isInitial` replacement, and storing no descriptions); the detector (`inactive-skill-reference`) reads `isInitial` only to reject a non-boolean value and unions all listings it sees across turns. A listing read from a request body is used only when the record has no transcript listing.

**Parser contracts.** `HarnessSourceRegistry` (`dash/server/KyberDash.Data/Collector/HarnessSourceRegistry.cs`)
holds the parser contract versions for the file-ingested harnesses (for Claude Code,
`ClaudeTranscriptV3ParserContractVersion = "3"`). Advancing a contract makes existing checkpoints
stale, so the next folder import re-reads them under the refresh window rules. Whether sessions
older than that window gain a listing after a bump is **unverified**. See the
[runbook](runbook.md#2a-local-harness-source-refresh).

**Fixtures.** The G0 captures are sanitized, real-shape records under
`dash/src/canon/fixtures/skills/<harness>/`. Each folder has a README that states what was found
or not found. The `claude-code` capture is read by the Claude `skill_listing` parser test.

## Antigravity tool definitions and system prompt

**Verdict: partly recoverable.** Inspected read-only against a real `~/.gemini/antigravity*`
tree (counts and shapes only; no content is committed).

| Item | On disk? | Where / why |
|---|---|---|
| MCP tool schemas (name, description, `parameters`) | **Yes** | `<root>/mcp/<serverName>/<toolName>.json`, beside an `instructions.md` per server. The agent's own prompt text (stored in the conversation DB) says each MCP server directory holds "tool schemas", read on demand; "eagerly loaded" tools are additionally registered natively. |
| Built-in tool schemas (`list_dir`, `run_command`, ...) | **No** | Defined inside the language-server binary. Absent from the conversation DB (`steps`, `gen_metadata`, `executor_metadata`, `trajectory_metadata_blob`), `cli.log`, `log/`, `brain/`, `builtin/` and the `GetCascadeTrajectoryGeneratorMetadata` response shape the provider already parses. Only invocations survive, as tool name plus JSON arguments in `steps.step_payload`. |
| System prompt | **No** | `gen_metadata` rows hold the model, token counters and request ids only. |
| Skill text | Partly | Each skill's `SKILL.md` is on disk under the skill roots and is read for descriptions only (see [Antigravity skill descriptions](#antigravity-skill-descriptions)). The text the model was shown is not recorded. |

**What KyberDash does.** `dash/src/synth/readers/antigravity.ts` (`readAntigravityMcpCatalogue`)
reads `<root>/mcp/<server>/<tool>.json` for the root that owns a conversation database
(`antigravity`, `antigravity-cli`, `antigravity-ide`) and emits one `tool_definitions` part per
server, with `server` set from the directory name and `text` a JSON array of the schemas. Each
part carries `resident: false`: the catalogue is what the session was offered, not proof that
the model had it in context. The parts attach to the session's first call turn only. A file
over 1 MiB, a file that does not parse, and a file without a non-empty string `name` are skipped;
at most 2,000 files are read per server.

Limits, stated so they are not read as more than they are:

- The catalogue is a **snapshot of the directory at ingest time**, not a per-turn record. A
  server added or removed after the session ran is reflected anyway.
- Because the parts are `resident: false`, they add no tokens to the resident context composition
  (`dash/src/analysis/context.ts`). They are counted as offered (`TurnPressure.nonResidentToolDefinitions`).
  The session inspector labels such a block `offered (MCP catalogue)`; a block that mixes
  catalogue and resident parts carries one label for the whole block (todo
  [antigravity-offered-label-per-definition](../todo/antigravity-offered-label-per-definition.md)).
- Built-in tools, the system prompt and the skill text the model was shown stay unmeasurable.
  A session with no MCP directory shows the dashboard's "does not export tool definitions"
  banner and a tool drawer that says so instead of a blank panel.
- Tool invocations are not read from this directory. They come from the transcript, per call
  (see [Antigravity transcript pairing](#antigravity-transcript-pairing)).

Parser contract `2` (`ANTIGRAVITY_PARSER_CONTRACT_VERSION` in `dash/src/refresh/registry.ts`) and
parse cache version `6` (`CACHE_VERSION` in `dash/src/providers/antigravity.ts`). The session-cache
parse label is `worktree-project-grouping-v5-agy-step-segments-v1` (`dash/src/ingest/session-cache.ts`).
The transcript is read on every parse rather than cached, so new tool activity appears without a
version bump.

## Antigravity transcript pairing

Tool calls and skill reads come from the conversation transcript,
`<root>/brain/<conversationId>/.system_generated/logs/transcript.jsonl`, parsed by
`dash/src/providers/antigravity-transcript.ts`. The transcript carries no token counts, so its
steps are attached to a model call by step index, never by time. The protobuf `steps.step_payload`
column is not decoded, and the top-level protobuf field #2 is never used for pairing.

The transcript is read on every parse, through the shared capped reader (`readSessionFile`, 128 MiB,
`MAX_SESSION_FILE_BYTES`). The reader reads the whole file before it checks the cap (todo
[readsessionfile-stat-before-cap](../todo/readsessionfile-stat-before-cap.md)). A transcript over
the cap is treated as absent: its calls get no tool or
skill activity. The provider attaches
activity to shallow copies of the cached calls and clears the transcript-derived fields (`tools`,
`toolSequence`, `skills`) on every call with a pairing id before any lookup. The session cache
therefore never holds transcript-derived data, and a transcript that has since vanished, grown past
the cap or become unreadable leaves no stale activity behind.

The pairing contract:

- A `PLANNER_RESPONSE` step's `tool_calls` gives `{name, args}`. Every `args` value is JSON-encoded
  twice and is decoded before use. A `GENERIC` step holds a tool's output.
- Each model call is keyed by `gen_metadata.last_step_index`, stored on the `chatModel` attribute
  `last_step_index` (field #20). It is the last step the model saw as input. The model's own
  `PLANNER_RESPONSE` is at `last_step_index + 1`.
- Call N owns the steps whose index is in `(lsi[N], lsi[N+1]]`. The upper bound is inclusive, so
  step `lsi[N+1]` is call N's own output. The last call's range is open above.
- The provider stamps the call with the pairing id `agy-step:<lsi>`, and the reader pairs turns on
  that id.
- A `GENERIC` step gives a call's result only when the segment holds exactly one call. A shared
  output cannot be attributed among several calls.
- A call before a mid-conversation transcript start is **uncovered**: it contributes no tool calls and
  no skills key. A call without a pairing id, such as a status-line snapshot, gets nothing, and the
  status-line recorder writes no transcript path. No time-based attachment exists.
- **Coverage.** A call's segment is covered when the transcript holds a step at or before `lsi + 1`
  and one after `lsi` (`segmentTranscript` sets `covered`). The provider is the only source of
  coverage: it is the one place that knows whether the transcript reaches a call.

What a paired call carries:

- **Tool calls** become `tool.invoke` child records of that call's turn, in transcript order.
- **Skill reads.** A `view_file` whose path's basename is `SKILL.md` names the skill by its parent
  directory. The name must match `^[\w.-]+$`, and `.` and `..` are rejected. A `grep` whose search
  path ends in `SKILL.md` names no skill. A skill read twice in one segment is held once in
  `kyber.skills.invoked`, while both reads stay in the tool sequence.

What the Skills view shows, as implemented:

- A covered call carries `skills` on the parsed call: the names its segment's `SKILL.md` reads, or
  `[]` when none was read. An uncovered call has no `skills` at all (`attachTranscriptActivity`
  removes the field).
- The synthesizer keeps that array for the Antigravity family whatever reader turn paired the call,
  so `kyber.skills.invoked: []` is stored as a measured none. Every other provider still drops an
  empty array, because for them an empty list is an absence (`invokedSkillsOf` in
  `dash/src/synth/synth.ts`).
- Per turn, the Skills view counts a turn only where its record carries `kyber.skills.invoked` as
  an array. A turn without the key has no `skills_invoked` in the payload, so it is never read as a
  measured none (`skillsInvokedOnTurn` in `dash/src/canon/sessions.ts`).
- Invocation is measured for a session only when some record in it carries the key. Otherwise the
  Skills view reports invocation as not measurable, and the reason names the transcript.
- Where some Antigravity turns carry the key and some do not, the invocation figures (and
  `listed_uninvoked_count`) cover the measured turns only. The payload then carries
  `invocationsCoverage: { measuredTurns, totalTurns }`, and the Skills panel reads "Invocations
  measured on X of Y turns". The key is set only when `0 < measuredTurns < totalTurns`, so a fully
  covered session omits it and so does a session with no measured turn
  (`buildSkillsView` in `dash/src/canon/skills.ts`).

**What the transcript reader reaches (OTLP-only sessions).** The reader works only on file-based
sessions, that is, on conversation databases that a refresh has imported. It does not reach sessions
that exist only as OTLP spans. On the owner's store, 2026-10-21, 13 Antigravity sessions were
OTLP-only:

- Up to 8 of them have a conversation database under `~/.gemini/antigravity-cli/conversations/`
  with transcript coverage. These gain transcript activity only after `antigravity-cli` is imported
  (see the backfill below). One further database is empty, with no transcript.
- Four have slug `gen_ai.session.id` values equal to `copilot_chat.chat_session_id`, with no
  conversation id and no brain directory. They cannot be joined.
- OTLP records stay harness `antigravity` by design. File records of the CLI root are harness
  `antigravity-cli`. Whether the session view joins the two labels on one session id is
  **unverified** (todo [antigravity-harness-label-session-join](../todo/antigravity-harness-label-session-join.md)).
- File records carry no skill listing, so a file-only session's Skills panel shows the listing as not
  measurable. The listing exists only on OTLP spans (todo
  [antigravity-file-session-skill-listing](../todo/antigravity-file-session-skill-listing.md)).

The cause of the OTLP-only gap is recorded as a finding, not a fix: `--harness antigravity` never
includes `antigravity-cli` or `antigravity-ide`, because `antigravity` has local files of its own
and so stands only for itself. Name `antigravity-cli` to import it; `antigravity-ide` has no local history.
The backfill is in the [runbook §2c](runbook.md#2c-import-folder-history-kyber-import-history).

## Antigravity skill descriptions

The listing names skills only. A skill's description is read from its own `SKILL.md` frontmatter
(`description`, with folded scalars joined by single spaces) by
`dash/src/canon/antigravity-skill-text.ts`. The roots are tried in order, and the first `SKILL.md`
that holds a description wins:

1. `~/.gemini/config/skills/<name>/`
2. For each of `antigravity`, `antigravity-ide` and `antigravity-cli`: `~/.gemini/<root>/skills/<name>/`,
   then `~/.gemini/<root>/builtin/skills/<name>/`.

A skill that no root holds has no description and no `derived_tokens`. Nothing is invented; `derived_tokens` is a local-tokenizer count labelled with the tokenizer used. The
lookup runs for Antigravity sessions when the session payload is built (`buildSessionRow` in
`dash/src/canon/sessions.ts`).

The cache is keyed by the `SKILL.md` path and is valid only while that file's mtime and size are
unchanged, so an edited description is read again on the next payload build with no restart. An
absent `SKILL.md` is never stored, so a skill that appears later is picked up. A file that exists
is cached under its mtime and size even when it holds no description, so that answer stands until
the file changes. A name of `.` or `..`, or any name outside `^[\w.-]+$`, is refused before any
path is built. The new text reaches the screen when that session's payload is next built, which is
the next projection pass that rebuilds it: `kyber build`, or a refresh or accepted OTLP batch that
projects. The maintenance pass alone may skip projection while the corpus is unchanged (see
[runbook §2g](runbook.md#2g-skills-view-rebuild-and-capture-fixtures)).

## Copilot CLI journal and system prompt

Copilot CLI keeps its counters in `~/.copilot/session-store.db` and its transcript in
`~/.copilot/session-state/<sessionId>/events.jsonl`. `dash/src/synth/readers/copilot.ts` reads the
journal (`copilotCliReader`, registered under `copilot` and `copilot-cli`); the store's counters
come from `loadCopilotCliCalls`.

- **One prompt per message.** The reader yields one turn per `assistant.message`, keyed by its
  `messageId`. Each turn carries as its `system_prompt` part the latest `system.message` the agent
  had written before that message. The provider stamps the same `messageId` as the call's
  `pairingId`, so every call takes the prompt of its own message.
- **Root and subagents.** Root events carry no `agentId`. A subagent's events name theirs, and its
  messages take the subagent's own prompt, never the root's.
- **Retention.** Prompt text goes when the operator's text deletion setting removes it. Such a session
  shows no system prompt; its records keep their counters and the not-measurable reasons below.
- **A journal is never read as SQLite.** In the synth provider the empty-load fallback into
  `loadCopilotCliCalls` is skipped for `.jsonl` paths (`callsAndTurns` in `dash/src/synth/provider.ts`), so an empty journal load runs the
  content reader alone. Only a `.db` path reaches the store loader.
- **System prompt measurability is per record.** `system_prompt` is declared not measurable for
  Copilot CLI and lifted per record (`measurabilityForRecord`, `dash/src/canon/measurability.ts`): a
  record is measured only where its paired message turn carries a `system_prompt` part. A record the
  journal did not pair keeps the Copilot CLI reason. The other keys keep the copilot family's
  declaration.
- **Tool definitions** are not measurable. The journal holds no tool schemas, and the `<tools>`
  section of the prompt is usage guidance, not the offered set.
- **Skill listing** is measured from `<available_skills>` in the prompt, names and descriptions alike.
- **Skill invocations** come from the parser, as on main: a `skill` tool request on an
  `assistant.message` becomes the call's `skills`, stored as `kyber.skills.invoked`.
- **Tool invocations are ingested (`CopilotCliMapper.BuildToolInvokeRecord`).** `CopilotCliMapper`
  (`dash/server/KyberDash.Data/Harnesses/CopilotCli/CopilotCliMapper.cs`) joins journal
  `toolRequests`, `tool.execution_start`, and `tool.execution_complete` events on `toolCallId`
  into child `RecordOp.ToolInvoke` records. Tool results emit `ContentBucket.ToolResultContent`
  parts (`PlainText` for plain text, or `Withheld` with `PlainText = null` when
  `ToolContentMeasurer` classifies a payload as `IsDocument`). Every `assistant.message` emits an
  `llm.invoke` record even when `outputTokens` is absent on Copilot CLI 1.0.81+ (omitting
  `TokenClass.Output` instead of skipping the message).

Known upstream issues, not fixed by this change. Each is filed as a todo:

- Copilot CLI 1.0.81 and later omit `outputTokens`; `CopilotCliMapper` emits `llm.invoke`
  without `TokenClass.Output` rather than fabricating zero. Historical tracking:
  [copilot-cli-output-tokens-skipped-messages](../todo/copilot-cli-output-tokens-skipped-messages.md).
- Journal messages outside the refresh window are not read. Todo
  [copilot-cli-journal-refresh-window](../todo/copilot-cli-journal-refresh-window.md).
- The session store's `sessions` table yields `$0`, `unknown`-model placeholder rows, and `data.db`
  is never discovered. Todo [copilot-cli-placeholder-session-rows](../todo/copilot-cli-placeholder-session-rows.md).

Parser contract `3` (`COPILOT_PARSER_CONTRACT_VERSION` in `dash/src/refresh/registry.ts`). Copilot
moved to its own contract because the per-record `system_prompt` declaration changed, so stored
checkpoints under contract `2` re-derive.

## Antigravity aggregate-token investigation (T7)

**Verdict: (a), for aggregate counters.** Antigravity's September 4 statusline spans
for the two short sessions inspected (`rd-pi` and `rd-cursor`) emit
`gen_ai.usage.input_tokens: 0` and `gen_ai.usage.output_tokens: 0`. Those exact zeroes
survive into the corresponding `canon.db` `records.tokens_json` values; this is not an
ingest drop or a `NULL` value rendered as zero. **[VERIFIED]**

**[VERIFIED]** The same raw spans do export measured context-band counts under
`gen_ai.usage.sys_tokens`, `tool_tokens`, `skill_tokens`, `rule_tokens`, and
`msg_tokens`. The canonical adapter preserves them as typed `parts_json` buckets
(`system_prompt`, `tool_definitions`, `instruction_context`, and
`conversation_history`), so these names are recognized rather than an unmapped
semantic-convention rename. They are not a safe substitute for a reported aggregate
input/output counter: the producer's aggregate fields remain zero, and the component
counts describe input-context composition rather than generated output.

**[VERIFIED]** The working Gemini/Antigravity path is distinguishable: a nonzero span
from session `da5d8015-e8d1-4cbf-a6c8-612d2cff8682` carried nonzero
`gen_ai.usage.input_tokens`, `output_tokens`, and `cache_read.input_tokens` in raw
telemetry, with matching canonical token fields. The anomaly is therefore source data
for the affected short sessions, not a general Gemini adapter failure.

The required product response is the T2 formatter sentinel: show an unavailable reason
for aggregate counters instead of a numeric zero. No reader mapping change is indicated
by this investigation. Cache creation remains independently
`not_measurable` for Gemini/Antigravity.

## Cache counter and prefix byte survey (Survey E4)

Task E4 surveys whether cache counters (`cache_read`, `cache_creation`) and request-prefix
bytes can be obtained across all 10 agent harnesses in KyberDash. These signals are the
prerequisite for prefix-stability diagnosis and cache reuse analysis.

Where request-prefix bytes are unavailable, prefix-stability diagnosis degrades to the
counter-only fallback (`cache_read ÷ input`), recorded as `detect-but-cannot-locate`.
Absent signals are never rendered as zero spend or zero cache hit rate.

| Harness | Cache counters | Cache confidence | Prefix bytes | Prefix confidence | Fallback | Observed signal & rationale |
|---|---|---|---|---|---|---|
| Copilot | `supported` (`cache_read` + `cache_creation`) | `verified` | `supported` | `verified` | `detect-but-cannot-locate` | OTLP capture provides cache-inclusive usage (`gen_ai.usage.cache_read.input_tokens`, `cache_creation.input_tokens`) and maps message/instruction parts. When content capture is disabled, falls back to `cache_read ÷ input`. |
| Claude Code | `supported` (`cache_read` + `cache_creation`) | `verified` | `not_measurable` | `documented` | `detect-but-cannot-locate` | Enhanced telemetry exports cache-exclusive counters (`cache_read_tokens`, `cache_creation_tokens`). `ClaudeTranscriptMapper` (`dash/server/KyberDash.Data/Harnesses/Claude/ClaudeTranscriptMapper.cs`) extracts `tool_definitions` from `api-request-shape` entries when present, while older transcripts without request shapes stay unmeasured for `tool_definitions` and all transcripts omit runtime `system_prompt`; full prefix byte reconstruction requires `OTEL_LOG_RAW_API_BODIES=1`. |
| Cursor | `unsupported` | `verified` | `not_measurable` | `verified` | `none` | Hook capture (not in the current program) and enterprise OTel export emit token totals (`promptTokens`, `outputTokens`, `schemaTokens`) without cache read/write counters. Prompt text is isolated; prefix stability cannot be computed. |
| Windsurf | `unsupported` | `documented` | `not_measurable` | `documented` | `none` | Cascade transcripts and telemetry export non-model attributes under `windsurf.*` without cache read/creation counters or request-prefix boundaries. |
| Roo Code | `supported` (`cache_read` + `cache_creation`) | `verified` | `not_measurable` | `verified` | `detect-but-cannot-locate` | Cline-family transcripts (`tasks/<id>/ui_messages.json` on `api_req_started`) record `cacheReads` and `cacheWrites`. Turn history is stored, but template system prompts are omitted on disk. |
| Cline | `supported` (`cache_read` + `cache_creation`) | `verified` | `not_measurable` | `verified` | `detect-but-cannot-locate` | Task transcripts (`ui_messages.json` / CLI session data) record `cacheReads` and `cacheWrites`. Turn history is available, but dynamic system prompts are injected at runtime. |
| Aider | `unsupported` | `documented` | `not_measurable` | `documented` | `none` | Displays cache metrics in terminal output via LiteLLM (`cache_read_input_tokens`, `cache_creation_input_tokens`), but does not export native OTLP telemetry or structured cache counters in `.aider.chat.history.md`. |
| Codex | `supported` (`cache_read`) | `verified` | `supported` | `verified` | `none` | Rollout session files record `cached_tokens` (`cache_read`); cache creation is implicit in OpenAI caching. Full system instructions (`base_instructions.text`), workspace instructions (`agents_md.text`), and conversation turns are preserved for direct prefix reconstruction. |
| Gemini / AGY | `partial` (`cache_read` only) | `verified` | `not_measurable` | `verified` | `detect-but-cannot-locate` | OTel statusline telemetry exports cached input tokens (`cached_content_token_count` / `cache_read`). Explicit caching architecture has no cache-creation counter (`PROVIDER_UNMEASURABLE: cache_creation`). Standard traces omit prompt prefix bytes. |
| OpenCode | `measured` when the plugin's step records carry OpenCode usage (cache read and cache write are exported whenever OpenCode reports them), otherwise `not_measurable` | `documented` | `not_measurable` | `documented` | `none` | Token usage and cost come from OpenCode's own step figures, carried by the V2 plugin ([pipeline](architecture.md#opencode-v2-capture-plugin-pipeline-kyberdash-opencode)). Without counters the reason is "OpenCode exports no session telemetry unless the KyberDash capture plugin has recorded sessions; none carrying this counter were observed", never a zero. Prefix bytes stay not measurable. The plugin adds the system prompt, tool definitions and skills under consent (see the OpenCode plugin row above). |

## Ingest coverage observability

Coverage is stated from rows that exist; anything unrecorded renders as unknown with a
reason, never as zero, per [honest unobservability](../rules/honest-unobservability.md).

- **Refresh window.** Each refresh run persists its window in
  `refresh_run.history_weeks` (the weeks that run read: 2 for a scheduled refresh, 1 to 52 for an import, default 1; the one-time re-read
  records 2, although no weeks limit it).
  An import of named harnesses, and the one-time re-read of some harnesses, are left out, because they
  say nothing about the others. After a clean, the window is unknown until the next full import.
  Runs recorded before window tracking read as `null` and render as "coverage window
  unknown (recorded before window tracking)". The report and the Context Doctor banner
  print "Coverage window: last N weeks (\<from> → \<through>)" from the last
  successful run, and an empty scoped window hints
  `kyberdash kyber import-history --weeks <n>`.
- **Ingest activity.** The live OTLP receiver writes `ingest_log` rows: one row per
  distinct span source per decoded batch (source is `service.name`, `'otlp'` when
  unnamed), sized to the arriving batch so quarantined traffic still counts as
  received, plus one `otlp:logs` row per log batch so last-received reflects any
  receiver request. Per-source activity joins `records GROUP BY source` (true for
  history, including legacy `unattributed` and `codeburn/*` rows) with `ingest_log`
  sums and `MAX(timestamp)` as `lastReceivedAt`. No rows in either table yields
  `{ status: 'unknown' }` with "no receiver activity recorded"; receiver liveness is
  never claimed from this page. `ingest_log.count` sizes the arriving batch, not the
  accepted subset: quarantined and rejected traffic still counts as received, and
  `otlp:logs` rows never produced a stored record. `GET /api/kyber/meta` exposes
  those sums as `sources[].seen`/`sources[].new`, so `new` means received-since-logging
  began, not newly stored records — read it as receiver activity, never as corpus
  growth. The audit write is fenced so it can never fail the ingest it audits.
- **Coverage route.** `GET /api/kyber/coverage` returns the refresh window, the
  ingest activity above, per-reason quarantine counts, and `source_checkpoint`
  statuses (`ok`, `failed`, or `invalidated` after a store upgrade) with each `record_count`.
- **Family display (display-only).** `harnessFamily` groups `claude-cli`,
  `claude-desktop`, and `claude-code` under the `claude-code` family label for
  display; stored ids stay verbatim, per-origin source counts stay visible
  beside the family label so no aggregate is fabricated, and every surface
  except the two folded twins keeps its own rollup key and API filter
  namespace (`claude-desktop` folds onto `claude-code` and `cursor-agent`
  onto `cursor` at the derived layer, issue #182).
  `/api/kyber/harnesses` rows carry `family`, the verbatim rollup `noDataReason`,
  and a checkpoint summary. Zero-data harnesses keep their rollup reason and group
  under an explicit "no records in coverage window" state.
- **Source display names.** Stored `codeburn/<provider>` names keep their prefix;
  surfaces render them through `sourceDisplayName`, which strips the prefix for
  local-file sources, renders OTLP names verbatim, and labels legacy
  `unattributed` rows as "unattributed (legacy)". The raw value rides along as
  `rawSource` for auditability.

## Dashboard verification boundary
**[VERIFIED]** The Sessions rail uses the ASAD session dashboard and canonical session
payload. The six views consume the payload directly: overview, per-turn token spend,
context composition, tool/schema cost, timeline, and cost/token accounting. The Copilot Chat
row above records collection and normalization evidence. Live session rendering remains unverified here.

**[NOT LIVE-VERIFIED]** The full-content drawer has fixture coverage, but was not exercised
against a live session. The dashboard presents unavailability reasons instead of
shape-fallback data; an owner-controlled raw Claude body is still required for live
per-server schema bands.

## Remaining owner/runtime gates

1. Enable `OTEL_LOGS_EXPORTER=otlp`, `OTEL_LOG_USER_PROMPTS=1`, and `OTEL_LOG_RAW_API_BODIES=1`
   for one Claude Code process (no settings-file edit) and capture one `api_request_body`
   event, to verify the [Claude Code OTLP content](#claude-code-otlp-content-live) path against
   a live sender — and to record its `LogRecord.body`, attribute keys, scope name, and whether
   `body_truncated` fired. Until then that section, including the [request-body correlation](#claude-request-body-correlation) and its tool-definition and skill-listing reads, is **[NOT LIVE-VERIFIED]**, and live ground-truth per-server schema enrichment remains
   unverified. After the OTLP service restarts against the real store (`kyberdash web` or
   `kyberdash otel`), the owner checks:
   - the start-up line `Relinked N of M quarantined Claude request bodies in T ms` prints, and the
     quarantined Claude body count falls toward the residual in the
     [runbook §2i](runbook.md#2i-claude-request-body-relink-and-quarantined-count);
   - a recent Claude Desktop main-thread turn shows its system prompt, and its tool definitions show
     the "no tools array" not-measurable reason rather than an empty list;
   - a Claude Desktop sub-agent turn shows tool definitions;
   - a session whose request body carried the skill listing shows that listing on the Skills view
     (if the session row is stale, run the build in the runbook first).
2. Once Cursor hook capture is restored ([issue 701](https://github.com/dpalfery/kyber-weave/issues/701)),
   register it beside the owner's existing Cursor hooks and execute one turn.
3. Exercise the full-content drawer against a live canonical session.
4. Live-source `kyber import-history` smoke against installed roots on a **temporary** `--db`
   remains an operator gate; T8 browser acceptance used a fixture-populated temp store,
   not `~/.kyberdash/canon.db`.
5. `GET /api/kyber/findings` has no `harness` query. HarnessDetail filters findings in
   `fetchFindings` on the client; unstamped legacy finding rows are visible on every tab.
6. Kilo Code collection has not been exercised against the owner's live store. Run
   `kyberdash kyber import-history --db /tmp/kilo-check.db --state-dir /tmp/kilo-check
   --harness kilo-shared-runtime --weeks 16` against a **temporary** store, confirm records for the
   2026-07 to 2026-10 sessions, then open a Kilo session's Context view and confirm
   conversation and tool-result content. The kilo.db reader, the parser contract `4` bump and
   the folder-import route are fixture-verified only.

## OpenCode V2 plugin API pins (2.2.1)

The external OpenCode contract that the V2 plugin is built against. The pins come from the
published `@opencode/plugin` 2.2.1 type declarations and from events recorded on the owner's machine.
The OpenCode live gate is the end-to-end check that they hold. The V1 pins are removed with the V1
support ([ADR 0048](../adr/0048-opencode-capture-is-a-v2-only-plugin-pipeline.md)).

**Registration.** `setup` receives the V2 context: `ctx.session.hook(name, callback)`, `ctx.tool.hook(name, callback)`,
`ctx.event.subscribe()` (an async iterable of bus events) and `ctx.location.directory`. `setup` may return a `Cleanup`
that stops the subscription (`@opencode/plugin` 2.2.1, `promise/plugin.d.ts`, `promise/event.d.ts`). The `context` payload is
`SessionRequest { sessionID; model; system: SystemPart[]; messages; options }` extended by
`SessionContext { agent; tools: Record<string, { description; input }> }`. `system` and `tools` are mutable and the
identity fields are readonly (`promise/session.d.ts`). The `tools` object is keyed by tool name, which is why the
plugin serializes it as an array of `{ name, description, input }`.

**Hooks the plugin registers.** Session `prompt` (the user's prompt text and attached skills), `context`
(system parts, tools and the skill listing, once per step), `model.request` (the request kind, `primary` by
default), and tool `execute.before` and `execute.after` (name, call id, message id, input, and status or
error). The plugin does not register `experimental.idle`. The 2.2.1 type documentation says idle runs just
before the session goes idle and can be followed by more steps in the same execution, so it is not a
terminal signal. The other V2 namespaced hooks (`compaction`, `generate`, `title`,
`http.request`, `http.response`, `retry`, and the WebSocket and permission hooks) are not used.

**Bus events the plugin reads.** `session.created` (location directory, version and model),
`session.renamed` (title), `session.execution.started`, `session.execution.succeeded`,
`session.execution.failed` (error), `session.execution.interrupted` (reason: `user`, `shutdown`,
`superseded` or `inactivity`), `session.step.started` and `session.step.ended` (assistant message id,
finish reason, tokens `{input, output, reasoning, cache: {read, write}}`, and cost),
`session.tool.called`, `session.tool.success`, `session.tool.failed`, and `session.skill.activated`.
Every event carries `created` in epoch milliseconds, and the spans use that time. Execution events
carry only the session id and the event id, so the request's anchor is the event id.

**Hook input keys the plugin reads.** Tool hooks carry `messageID` and `id` (the call id), which tie a
tool span to its step. The `prompt` hook carries `prompt.text` and `prompt.skills[].id`. Both are
content or metadata in the contract-3 span.

**Install target.** OpenCode 2.x discovers a plugin file in every `.opencode/plugins/` directory and in
`~/.config/opencode/plugins/` (`opencode.ai/v2/docs/plugins/`). KyberDash writes one file there,
`<root>/plugins/kyberdash-opencode.js`, where the root is `--config-dir`, else `$OPENCODE_CONFIG_DIR`, else
`~/.config/opencode`. It never writes a `plugins` key into `opencode.jsonc`. OpenCode's `opencode plugin`
commands and watched-config reload (`opencode service restart`) are not used.

**Desktop-vs-CLIv2 deltas.** Desktop runs a local OpenCode server (`opencode-cli`
sidecar) in the background with the same plugin dirs and config keys (Windows:
`%USERPROFILE%\.config\opencode`, `%USERPROFILE%\.cache\opencode`). Desktop v21
loaded npm plugins from `~/.cache/opencode/node_modules/` instead of the config tree
and broke data-file plugins ([issue #12222](https://github.com/anomalyco/opencode/issues/12222));
the fix installs npm plugins into config directories
([PR #12352](https://github.com/anomalyco/opencode/pull/12352)). Desktop sends
automatic system notifications when a response is ready or a session errors; CLIv2 has
no equivalent surface. Desktop troubleshooting is disable-plugins then clear-cache and
restart; CLIv2 uses watched-config reload / `opencode service restart`.

**Loader rule.** The 2.2.1 loader reads only the default export and accepts `{ id, setup }`. OpenCode 1.19.4 failed to load that export, so OpenCode 1.x is not supported (ADR 0048). Skill listings are prompt text in an `<available_skills>` block, which the plugin reads as the fallback for the context hook's listing.

## Sources

- [Claude Code monitoring & usage](https://code.claude.com/docs/en/monitoring-usage)
- [Copilot SDK — OpenTelemetry](https://github.com/github/copilot-sdk/blob/main/docs/observability/opentelemetry.md)
- [GitHub Changelog — enterprise-managed OTel export](https://github.blog/changelog/2026-07-08-enterprise-managed-opentelemetry-export-for-vs-code-and-cli/)
- [Codex configuration reference](https://developers.openai.com/codex/config-reference)
- [Cursor — OpenTelemetry Export](https://cursor.com/docs/enterprise/opentelemetry-export)
- [Kilo Code — settings](https://kilo.ai/docs/getting-started/settings)
- [Kilo Code upstream (`Kilo-Org/kilocode`) at `42530c80`, read 2026-10-21 — OTLP export trigger, resource attributes, AI SDK span recording off](https://github.com/Kilo-Org/kilocode/tree/42530c80)
- [opentelemetry-hooks (agent hook → OTLP runner)](https://github.com/o11y-dev/opentelemetry-hooks)
- [Aider — prompt caching documentation](https://aider.chat/docs/usage/caching.html)
- [Cline — architecture and session data storage](https://github.com/cline/cline)
- [Roo Code — task data storage](https://github.com/RooVetGit/Roo-Cline)
- [Windsurf — IDE and Cascade documentation](https://codeium.com/windsurf)
- [OpenCode v2 build plugins (namespaced hooks)](https://opencode.ai/v2/docs/build/plugins)
- [OpenCode v2 plugins (configure, discover, manage)](https://opencode.ai/v2/docs/plugins/)

## SQLite stores read by the C# import

Kilo, Warp, Cursor and Devin SQLite stores are read (they were not read before the SQLite source reader). An unreadable store
or a schema that lacks a required table or column is a recorded problem (`SQLITE_SOURCE_UNREADABLE`,
`SQLITE_SOURCE_SCHEMA_MISSING`), not an empty import. Antigravity `.pb` files stay an unreadable gap: each records one
`ANTIGRAVITY_PB_UNREADABLE` warning because the repository has no schema to decode them.
