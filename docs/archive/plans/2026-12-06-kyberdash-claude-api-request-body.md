---
id: plans/2026-12-06-kyberdash-claude-api-request-body
title: KyberDash Claude Code API Request-Body Parser and Correlation
doc-type: plan
status: archived
component: KyberDash
owner: dpalfery
last-reviewed: 2026-12-06
development-mode: test-first
autonomy: autonomous
documentation-impact: extends-component
impact-components:
  - KyberDash
---

# KyberDash Claude Code API Request-Body Parser and Correlation

Status: Completed
Date: 2026-12-06
Goal: Turn each Claude Code request-body log into system-prompt, tool-definition and conversation content on the model call it was sent for, with no extra zero-count record.

## Request

GitHub issue #691, "KyberDash: Claude Code: restore the API request-body parser and its correlation". The TypeScript engine had this; the C# engine that replaced it in #612 does not.

- **R1** A request body becomes system-prompt, tool-definition and conversation parts attached to its own model-call record.
- **R2** The body log adds no record of its own. Today each one becomes a model call with zero token counts, which shows up as a phantom turn.
- **R3** Consent gating is unchanged.
- **R4** Tests use a recorded body.
- **R5** KyberDash never estimates. A value that was not measured is absent or `not_measurable`, never zero.

### What main does today

- `OtlpLogMapper` maps a body log to its own `llm.invoke` record. It stores the log's body text, which is only the event name, as a conversation part. It never reads the attribute that holds the JSON.
- The reading side exists: message roles and tool definitions are stored and hydrated, and the inactive-skill detector in `CanonFindings` already reads a skill listing from system-prompt parts or system-role conversation parts. It has no request-body input.
- `ClaudeTranscriptMapper` already builds tool definitions from transcripts, including the MCP server name and the measured schema tokens. Follow that pattern.
- `docs/dash/architecture.md` already says that the C# engine lacks this correlation.

### Where the old behaviour is

Read it with `git show 'fc80ddf9d^:<path>'`:

- `dash/src/canon/adapters/claude-code.ts`: the parser, `parseClaudeApiRequestBody`.
- `dash/src/canon/log-ingest.ts`: the correlation, `findLogTarget` and `nearestClaudeModelCall`, and the rule for competing bodies.
- `dash/src/otel/fixtures/claude-desktop/`: sanitized recorded logs and traces, with a README that explains each body.

## Decisions

| ID | Question | Answer / decision | Mitigating and supporting information | Status / approval provenance |
|---|---|---|---|---|
| D1 | What identifies a body log, and where is the JSON? | A log attributed to `claude-code` whose `event.name` is `api_request_body`, with or without the `claude_code.` prefix. The JSON is the string in the `body` attribute. | The recorded logs use the unprefixed name. Existing C# tests use the prefixed name and put JSON in the log body itself, so accept that shape too. | Accepted (`autonomous`) |
| D2 | Which content does each piece become? | `system` becomes `system_prompt`. Messages become `conversation_history` and keep the role when it is system, user or assistant. Tool-result blocks become `tool_result_content`. `tools` become tool definitions with measured schema tokens. Thinking blocks are skipped; images and other binary blocks become a short placeholder. | Same mapping as the old parser. Use the existing content measurer so the size cap, JSON withholding and tokenizer labels still apply. | Accepted (`autonomous`) |
| D3 | Which model call owns a body? | The call whose span the log names, if that span is a model call. Otherwise the call with the nearest start, in the same trace, or in the same session when the log has no trace. The start must be within 2 seconds of the log, and a call that had already ended is excluded. An unresolved tie is no match. | Old rule. Desktop logs usually name the parent interaction or tool span, so the exact case alone is not enough. | Accepted (`autonomous`) |
| D4 | Which records can own a body? | Only OTLP-sourced Claude model calls that reported tokens. | Transcript records can share the session. Attaching to one would replace the content its transcript supplied. | Accepted (`autonomous`) |
| D5 | What if the call has not arrived yet? | Hold the body and retry on later flushes for 15 minutes from receipt, within a bounded count and size. | The sender emits the body when the request starts and exports the span when it ends, so the body normally arrives first. The C# engine has no log staging table; in-memory state is enough for this issue. | Accepted (`autonomous`) |
| D6 | What if two bodies claim one call? | The later log wins; equal times go to the higher log id. The losing body leaves nothing behind. | Old rule; it makes the result independent of arrival order. | Accepted (`autonomous`) |
| D7 | What if a body cannot be used or matched? | Write no record and leave every call's counts alone. Record a warning that gives the reason but no body text and no file path. | Covers truncated, by-reference (`body_ref`), missing, malformed and never-matched bodies. | Accepted (`autonomous`) |
| D8 | What gates consent? | The sender's opt-in, `OTEL_LOG_RAW_API_BODIES`, as now. The receiver's content-consent setting stays Factory-only, and attached content falls under the existing 14-day retention. | Attached content must use the normal content tables so that retention finds it. | Accepted (`autonomous`) |

## Design harvest

| ID | Target component | Target doc type | Section | Content to harvest |
|---|---|---|---|---|
| H1 | KyberDash | `architecture` | `docs/dash/architecture.md`, "Claude request-body log correlation" | Replace the statement that the C# engine lacks this with the rules in D1 to D7 as built. |
| H2 | KyberDash | `reference` | `docs/dash/telemetry-inventory.md`, request-body sections | What a body supplies, where it lands, and what is still not measured. Correct the claim that logs go to a `pending_logs` table. |
| H3 | KyberDash | `runbook` | `docs/dash/runbook.md`, Claude sender settings and problem guidance | What the new warnings mean and which sender settings to check. |

## Tasks

Work test-first and follow the repository's C# standard. Unit tests run in memory. Run only the tests you touch and leave the full suite to CI.

### T1: Parse body logs and stop creating phantom records

- **Objective:** A Claude body log yields parsed content ready to attach, or a warning, and never a record (D1, D2, D7).
- **Capabilities:** C# JSON parsing and OTLP log mapping.
- **Difficulty:** medium
- **Technology:** csharp
- **Session:** claude-request-body
- **Depends on:** none
- **Files:**
  - `dash/server/KyberDash.Data/Harnesses/Otlp/OtlpLogMapper.cs`
  - `dash/server/KyberDash.Data/Harnesses/Claude/ClaudeTranscriptMapper.cs`
  - `dash/server.tests/KyberDash.Application.Tests/Otlp/OtlpLogMapperTests.cs`
- **Commands:**
  - `kyber-weave review gates . --agent <you> --task T1`
- **Acceptance:**
  - Each kind of content in D2 lands in the right bucket with its role, and tools carry their name, server and schema tokens.
  - A body log produces no record and still counts as accepted.
  - Each unusable form in D7 produces a warning without payload text.
  - A Claude log whose body text only repeats its event name no longer gains a conversation part.
  - Two existing mapper tests use a body log as input. One asserts the phantom record and is replaced; the tokenizer test moves to another event type and keeps its purpose.

### T2: Match bodies to model calls and attach their content

- **Objective:** The collector attaches each body to the call that D3 to D6 select, whichever arrives first.
- **Capabilities:** C# ingest flow, SQLite store writes, bounded in-memory state with an injected clock.
- **Difficulty:** hard
- **Technology:** csharp
- **Session:** claude-request-body
- **Depends on:** T1
- **Files:**
  - `dash/server/KyberDash.Application/BoundedIngestWriter.cs`
  - `dash/server/KyberDash.Application/Services/OtlpCollectorService.cs`
  - `dash/server/KyberDash.Application/ServiceCollectionExtensions.cs`
  - `dash/server/KyberDash.Contracts/Repositories/`
  - `dash/server/KyberDash.Data/Repositories/SqliteRelationalStore.cs`
  - `dash/server.tests/KyberDash.Application.Tests/Fakes/InMemoryRelationalStore.cs`
- **Commands:**
  - `kyber-weave review gates . --agent <you> --task T2`
- **Acceptance:**
  - A body attaches when it arrives before its call, after it, or in the same flush, including when the later flush carries spans and no logs.
  - Attaching keeps the call's tokens, cost and unrelated parts, leaves one body's content after a replacement, and makes the session project again.
  - The SQLite store and the in-memory fake behave the same.
  - Two calls that start within the window each end with their own body, even when the wrong call's span arrives first.
  - A transcript record is never chosen.
  - Expired and evicted bodies produce the D7 warning, and expiry works for logs with old timestamps.

### T3: Prove it on the recorded export

- **Objective:** The recorded Claude Desktop export produces the right session end to end (R1, R2, R4).
- **Capabilities:** C# collector and projection tests.
- **Difficulty:** medium
- **Technology:** csharp
- **Session:** claude-request-body
- **Depends on:** T2
- **Files:**
  - `dash/server.tests/KyberDash.Application.Tests/Otlp/`
  - `dash/server.tests/KyberDash.Application.Tests/Projection/ClaudeSkillListingAnalysisTests.cs`
- **Commands:**
  - `kyber-weave review gates . --agent <you> --task T3`
- **Acceptance:**
  - The old fixture is restored unchanged under the C# tests and sent logs first, then traces.
  - The five readable bodies attach to the five model calls of the first interaction, each to the call that started just before it, including the body with no trace.
  - The sub-agent body supplies its 14 tool definitions, and its skill listing reaches the inactive-skill detector.
  - The truncated body produces a warning and leaves its call's counts unchanged.
  - The session has no zero-count model call.

### T4: Update the canonical docs

- **Objective:** The docs describe the behaviour as built.
- **Capabilities:** Governed Markdown.
- **Difficulty:** easy
- **Technology:** markdown
- **Session:** claude-request-body
- **Depends on:** T3
- **Files:**
  - `docs/dash/architecture.md`
  - `docs/dash/telemetry-inventory.md`
  - `docs/dash/runbook.md`
- **Commands:**
  - `kyber-weave docs validate .`
  - `kyber-weave docs drift .`
- **Acceptance:**
  - Every Design harvest row is applied, and both commands pass.

## Test plan

- Parsing and matching rules: in-memory unit tests, including the failure and tie cases.
- Attaching content: the same behaviour checked against the SQLite store and the in-memory fake.
- Arrival order: collector tests with the body first, the call first, and overlapping calls.
- End to end: the recorded export, from OTLP input to projected session and findings.
- Consent: no consent or retention code changes, so their existing tests in CI are the check.

## Documentation to update

- `docs/dash/architecture.md`: request-body correlation.
- `docs/dash/telemetry-inventory.md`: request-body sections and the `pending_logs` statement.
- `docs/dash/runbook.md`: sender settings and the new warnings.

## Risks

- **Log-derived calls are stamped at their end.** Claude's `api_request` log is emitted when the call finishes and carries a duration. Treating its timestamp as the start matches a body to the previous call.
- **Nearest so far is not always nearest.** A short call's span can arrive before the span of the longer call that owns the body. The recorded spans carry no model name, so the model cannot separate them. A first match has to stay open to correction while the body is held.
- **Rewriting a record drops attached content.** The store replaces a whole record when its span is written again, and content rows go with it. A repeated span export within the holding period must not lose the body.
- **A restart loses held bodies.** Calls keep their counts but lack that content. Persisting held bodies is out of scope; raise it with the owner if it matters in practice.
- **A missing `tools` array is normal.** Main-thread bodies in the recording have none. Leave tool definitions absent. The store has no per-record field for a `not_measurable` reason, and adding one is out of scope.
- **Expiry warnings can be late.** The collector flushes only when data is queued, so a warning can wait for the next export.

## Completion summary

Shipped in four commits on the run branch: T1 parsing (848b00d99, completed by a fix-up that also stops a Claude event log's repeated label gaining a conversation part), the T2 store operation and the T2 matching and holding rules, and T3 the recorded-export proof.

- **Store operation.** `IRequestContentStore` (implemented by `SqliteRelationalStore` and the in-memory fake, parity-tested) lists OTLP Claude model calls that reported tokens in a trace or session and time range, and `ReplaceRequestContent` swaps a call's system-prompt, conversation-history and tool-result parts and all tool definitions in place, appending after the call's other parts and marking its session for projection.
- **Matching.** `ClaudeRequestBodyMatcher` picks the named call, else the nearest start within 2 seconds that had not ended (a log-derived call's start is its stamp less its duration); a tie is no match. `ClaudeRequestBodyCorrelator` holds bodies 15 minutes from receipt (256 bodies, 128 MiB of text), re-evaluates them on every flush so a body can move to a nearer call, gives a contested call to the later log (higher log id on equal times), attaches again when a flush rewrote the call, and warns without body text for bodies that expire, lose their call or are evicted unattached.
- **Attribution.** Desktop body logs name the event `api_request_body` under the `com.anthropic.claude_code.events` scope; the log mapper now attributes any `com.anthropic.claude_code*` scope to Claude Code, so recorded logs are no longer rejected as unattributed.
- **Tests run.** Mapper, matcher, correlator, collector, recorded-export and store-parity classes pass; the declared gates (format, build, application and domain unit suites: 610 and 77 tests) pass.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [Parsing](../../dash/architecture.md#claude-request-body-log-correlation) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: applies the established OTLP log-mapping pattern to one event name |
| D2 | [Parsing](../../dash/architecture.md#claude-request-body-log-correlation) and [what a body supplies](../../dash/telemetry-inventory.md#claude-request-body-correlation) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: same content mapping as the retired parser, an implementation detail |
| D3 | [Matching](../../dash/architecture.md#claude-request-body-log-correlation) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: ports the retired engine's matching rule unchanged |
| D4 | [Matching](../../dash/architecture.md#claude-request-body-log-correlation) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: a candidate filter, not an architectural constraint |
| D5 | [Holding and attaching](../../dash/architecture.md#claude-request-body-log-correlation) and [runbook](../../dash/runbook.md#2i-claude-request-body-relink-and-quarantined-count) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: bounded in-memory state refines the existing ingest design; persisting held bodies is out of scope |
| D6 | [Holding and attaching](../../dash/architecture.md#claude-request-body-log-correlation) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: ports the retired engine's later-body-wins rule unchanged |
| D7 | [Warnings](../../dash/runbook.md#1a-enabling-claude-code-content-on-the-sender) and [parsing](../../dash/architecture.md#claude-request-body-log-correlation) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: applies the existing payload-free warning pattern |
| D8 | [Consent and retention](../../dash/architecture.md#claude-request-body-log-correlation) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: consent and retention are unchanged ([ADR 0014](../../adr/0014-unclipped-turn-inspection-and-copy-out-protocol.md), [ADR 0018](../../adr/0018-kyberdash-content-retention-purge.md)) |
| H1 | [Claude request-body log correlation](../../dash/architecture.md#claude-request-body-log-correlation) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: documents behaviour as built |
| H2 | [Claude request-body correlation](../../dash/telemetry-inventory.md#claude-request-body-correlation) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: documents behaviour as built |
| H3 | [Enabling Claude Code content on the sender](../../dash/runbook.md#1a-enabling-claude-code-content-on-the-sender) | extends-component | KyberDash | 2026-12-06 | archived | no ADR — ADR waiver: documents behaviour as built |
