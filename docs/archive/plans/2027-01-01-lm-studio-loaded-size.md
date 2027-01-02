---
id: plans/2027-01-01-lm-studio-loaded-size
title: Read the Loaded Context Size From LM Studio for New Local Runs
doc-type: plan
status: archived
component: KyberDash
owner: dpalfery
last-reviewed: 2027-01-01
documentation-impact: extends-component
impact-components: [KyberDash]
task-file: none
---

# Read the Loaded Context Size From LM Studio for New Local Runs

Status: Completed

Date: 2027-01-01

Goal: a new turn that ran on a local LM Studio model keeps the context size the model was loaded with.

## Request

| ID | Requirement |
| --- | --- |
| R1 | While the run is live, read the loaded size from LM Studio and store it with the turn. |
| R2 | Use the loaded size, never the largest size the model supports. |
| R3 | The address is `http://localhost:1234` unless configured. |
| R4 | A short time limit. LM Studio off, or the model not loaded, leaves the size unknown and never fails ingest. |
| R5 | Never store or log a token. |
| R6 | When the size OpenCode was configured with and the loaded size differ, the loaded size wins. |
| R7 | Old runs are not repaired. |

## Decisions

| ID | Decision | Options considered | Why |
| --- | --- | --- | --- |
| D1 | Ask LM Studio only for a model call whose `opencode.model.provider` is `lmstudio` or `lm-studio`, in any letter case. | Match any turn by model name. | A remote service can serve the same model name with another size. |
| D2 | Read during live telemetry ingest, and only for a turn dated at most five minutes from now, by its end or, without one, its start. | Read at projection time, or for every turn. | The size exists only while the model is loaded. A late or replayed turn could get the size of a later load. |
| D3 | Match the turn's model to a loaded instance id, then to a model key whose loaded instances all have one size. The names must be equal. No match, two sizes, or a loaded copy whose size cannot be read gives no size. | Take the first loaded instance. | A wrong size is worse than an unknown one. Stored OpenCode turns carry the same name LM Studio lists. |
| D4 | Ask `/api/v1/models`, and `/api/v0/models` only when the first answers 404. | Only one of them. | Older LM Studio versions have only the second. |
| D5 | One second for each request, 4 MiB at most, no redirects, no proxy. The answer, or the failure, is kept for 15 seconds. | A call per turn. | Ingest runs on one background loop. A server that is off must not slow each batch. |
| D6 | The address comes from `KYBERDASH_LM_STUDIO_URL`. It must be http or https and hold only a host and a port. A bad value stops the start with a message that does not repeat it. | A dashboard setting. | It follows the other process settings. A credential in an address would otherwise reach a log. |
| D7 | The size is stored in `record_reported_context_window` with the source `lm-studio:loaded_instances.config.context_length`, or `lm-studio:loaded_context_length` from the older list, and replaces a size the tool sent. | A new table or rank. | ADR 0101 stores the source as text for this reason. The server that runs the model knows its size best. |
| D8 | No token is sent. An LM Studio that asks for one leaves the size unknown. | A token setting. | Nobody asked for it, and a token needs a place to live. |

## Design harvest

| ID | Fact |
| --- | --- |
| H1 | `ILoadedModelSizes.Find(modelId, usedAt)` is the seam; `LmStudioLoadedModels` is its adapter and takes an `HttpMessageHandler`. |
| H2 | `TranscriptIngestionService.IngestSpans` normalizes the spans, then `NormalizedSpanBatch.WriteTo` applies `LoadedContextWindows`, which asks the seam for each turn of an LM Studio provider just before the write. Normalization itself stays without a network. |
| H3 | Any failure (refused, timed out, bad status, bad JSON, too large) is "no size". |
| H4 | `/api/v1/models`: `models[].key`, `models[].loaded_instances[].id` and `.config.context_length`. `/api/v0/models`: `data[].id`, `.state` and `.loaded_context_length`. |

## Completion summary

A live OpenCode turn on a local LM Studio model keeps the size the model was loaded with. The address is a setting.

Proof, 2027-01-01: the real collector in an isolated home, a running LM Studio, and four synthetic spans. The loaded
model had 753,705 of a possible 1,048,576.

| Turn | LM Studio on | LM Studio unreachable |
| --- | --- | --- |
| Local model, no size sent | 753,705 | none |
| Local model, 32,000 sent | 753,705 | 32,000 |
| Same model, other provider | none | none |
| Local model, not loaded | none | none |

- The model names of stored OpenCode turns equal the names LM Studio lists, so real turns match.
- The older model list was checked by a test and by reading the running server's answer, not by a run on an old version.
- Gates for the changed code files pass, with 800 application and 79 domain tests. All 3,064 data tests pass.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [ADR 0102 decision 1](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md#decision) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0102](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md) |
| D2 | [ADR 0102 decision 2](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md#decision) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0102](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md) |
| D3 | [Telemetry inventory, LM Studio read](../../dash/telemetry-inventory.md#where-each-tool-gets-its-context-size) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0102](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md) |
| D4 | [Telemetry inventory, LM Studio read](../../dash/telemetry-inventory.md#where-each-tool-gets-its-context-size) | extends-component | KyberDash | 2027-01-01 | archived | no ADR — ADR waiver: the endpoint order is a fact of the LM Studio interface, recorded in the inventory |
| D5 | [ADR 0102 decision 5](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md#decision) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0102](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md) |
| D6 | [Runbook, LM Studio address](../../dash/runbook.md#lm-studio-address) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0102](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md) |
| D7 | [Architecture, Context size per turn](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0102](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md) |
| D8 | [ADR 0102 decision 6](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md#decision) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0102](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md) |
| H1 | [Architecture, Context size per turn](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | no ADR — ADR waiver: it names the seam and its adapter, which apply the pattern of ADR 0101 |
| H2 | [Architecture, Context size per turn](../../dash/architecture.md#context-size-per-turn) | extends-component | KyberDash | 2027-01-01 | archived | no ADR — ADR waiver: it places an existing pattern in the ingest path; the decision is ADR 0102 decision 2 |
| H3 | [ADR 0102 decision 4](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md#decision) | extends-component | KyberDash | 2027-01-01 | archived | [ADR 0102](../../adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest.md) |
| H4 | [Telemetry inventory, LM Studio read](../../dash/telemetry-inventory.md#where-each-tool-gets-its-context-size) | extends-component | KyberDash | 2027-01-01 | archived | no ADR — ADR waiver: it lists fields of an outside interface |

## Tasks

1. **Adapter.** `ILoadedModelSizes`, `LmStudioLoadedModels`. Tests with a fake handler: both endpoints, no match,
   two sizes, off, slow, bad JSON, cached answer, old turn.
2. **Ingest.** `LoadedContextWindows`, `IngestSpanNormalizer`, `TranscriptIngestionService`, registration. Tests: span to session fullness,
   loaded size over sent size, another provider is never asked about.
3. **Address.** `DashOptions.LmStudioAddress`, `DashRuntimeSettings.ParseLmStudioAddress`, `DashCommandLine`. Tests: default, override, refused values.
4. **Proof.** An isolated home and the running LM Studio; the same model's turn sent to the collector.

## Test plan

- The tests listed per task, without a network.
- The declared gates for every touched file.

## Documentation to update

- `docs/dash/architecture.md` (Context size per turn), `docs/dash/telemetry-inventory.md`, `docs/dash/runbook.md`
  (the address setting), `docs/reference/seams.md` if it lists dashboard seams, and a new ADR 0102.

## Risks

- A model reloaded with another size between the turn and the read gives the turn the newer size. The window is the
  few seconds the plugin waits before it sends.
- An OpenCode provider named `lmstudio` that points at another machine is asked about at the configured address.
  The model is normally not loaded there, so the size stays unknown.
- Only OpenCode names its provider, so a local run from another tool keeps what that tool sent, or an unknown size.
