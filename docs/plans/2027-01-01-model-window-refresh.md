---
id: plans/2027-01-01-model-window-refresh
title: Refresh model context sizes from a public list
doc-type: plan
status: draft
component: kyber-dash
owner: unassigned
last-reviewed: 2027-01-01
documentation-impact: extends-component
impact-components: [kyber-dash]
task-file: none
---

# Refresh model context sizes from a public list

Status: In progress
Date: 2027-01-01
Goal: Make "Refresh model windows" download real context sizes, use them where a tool gives none, and keep the sizes tools do give.

## Request

- R1. The button downloads LiteLLM's public model list from one fixed address. No schedule, no automatic download.
- R2. A trimmed copy ships with KyberDash, so sizes work offline and before the first refresh.
- R3. Order of trust: reported by the tool, declared in the tool's configuration, looked up, unknown. The 200,000 default is never used for fullness.
- R4. Codex, Cursor and Antigravity sizes that are read today and then dropped are kept.
- R5. The size used is the one for the service the session ran through. No entry, or entries that disagree, means unknown.
- R6. A looked-up size is labelled "looked up" wherever fullness or a context warning shows. Fullness from it is `derived`; a warning from it is `inferred`.
- R7. A failed or invalid download changes nothing stored and says so. Remote text never reaches the page. Size and time are bounded.
- R8. The operator sees what was updated, what failed, when it last ran and which models in use have no known size.
- R9. Stored sessions pick up new sizes after a refresh.
- R10. A new decision record replaces decision 4 of ADR 0030.

## Decisions

| ID | Decision | Options considered | Why |
| --- | --- | --- | --- |
| D1 | One resolver, `CanonPricing.ContextLimitOf(records, windows)`, applies the whole order. The findings use the same lookup through their existing `ResolveWindow` delegate. | Separate lookups in the projector, findings and rollups | The same session must get the same size everywhere. |
| D2 | The service comes from the tool: Claude Code is `anthropic`, every Copilot client is `github_copilot`, Codex is `openai` and `chatgpt` together. Every other tool has no known service, so its models stay unknown. | Accept a model when every service in the list agrees; read the service from a prefix in the model name | OpenCode, Cursor and Antigravity can run a model through many services, or on the local machine with a smaller size. A prefix such as `deepseek/` names the author, not the service. Agreement between hosts says nothing about a local copy. |
| D3 | Names match exactly after lower-casing, reading `.` between digits as `-`, and removing a prefix equal to the service. Nothing is matched by similarity. | Reuse the price aliases | Price aliases join models of equal price, not of equal size. |
| D4 | A session with turns on models of different looked-up sizes, or with any unlisted model, is unknown. | Take the first, the largest or the most used | The store keeps one size per session, and any of those would be a guess for some turns. |
| D5 | Fullness divides by `max_input_tokens`. | Total window | The numerator counts input tokens only, so the largest input allowed is the matching limit. |
| D6 | The whole list is one unit of refresh, named `litellm` in `vendorsUpdated` and `vendorsFailed`. Each row keeps its service in `vendor`. No table changes. | One unit per service | There is one download, so it succeeds or fails as one. An unusable row is skipped without losing the others. |
| D7 | The document is refused as a whole when it is not a JSON object, or holds fewer than 1,000 usable sizes. | Accept any valid JSON | An empty but valid file must not wipe the list. |
| D8 | The newer of the bundled and the stored list is used. | Stored list always wins | An upgrade can ship a newer copy than an old refresh. |
| D9 | Sizes a tool reports go in a new table, `record_reported_context_window`, added without a schema version change. Folder checkpoints of the affected tools are marked stale once, so their files are read again. | Bump the schema version, as the SQLite standard says for any added table | A bump deletes the store and with it all telemetry-only history. `record_source_claim` set the same precedent. |
| D10 | Antigravity's status line size is stored as declared. Codex and Cursor sizes are stored as reported. | All declared | ADR 0030 decision 1 names the status line as declared; Codex and Cursor write the size for each turn. |
| D11 | A refresh rebuilds only sessions that used a model whose looked-up size changed, inside the request, as a database clean does. The detector version goes from 9 to 10, so an upgrade rebuilds every session once. | Rebuild everything; leave it to the next scheduled pass | An unchanged list costs nothing, and the reported count is true. |

## Design harvest

| ID | Fact |
| --- | --- |
| H1 | `IModelWindowSource.FetchAsync` is the network seam. The adapter owns one client, allows only the fixed https address, follows no redirect, stops reading past the size cap and returns a fixed failure code. |
| H2 | `ModelWindowList` parses and validates a document. The bundled copy uses the upstream format cut down to the service and the size, so one parser reads both. |
| H3 | `ModelWindowLookup` answers the size for a tool and model, or why there is none. |
| H4 | The stored source label for a looked-up size is `catalog`; people see "looked up". |
| H5 | `POST /api/kyber/model-catalog/refresh` answers `rowCount`, `lastRefreshAt`, `vendorsUpdated`, `vendorsFailed`, `derivedRebuildCount` and `unknownModels`. `GET /api/kyber/model-catalog` lists the models in use with their sizes. |
| H6 | `record_reported_context_window` holds one size per record. When two observations of one turn are merged, the kept one inherits a size it lacks. |
| H7 | A looked-up size is the most the service accepts for the model, not proof of what the tool was set to use. |

## Tasks

1. List, lookup and order: `KyberDash.Domain` (`ModelWindowList`, `ModelWindowLookup`, `CanonPricing`). Tests: `ModelWindowListTests`, `ModelWindowLookupTests`, `CanonPricing` tests.
2. Bundled copy, stored list and download: `KyberDash.Contracts`, `KyberDash.Data`. Tests: `ModelWindowRepositoryTests`, `LiteLlmModelWindowSourceTests` with a fake message handler.
3. Projector, findings, bridge and rollups use the lookup; changed sessions are rebuilt. Tests: one session gives the same size and source on every path; a refresh changes a stored session.
4. Refresh service and endpoints. Tests: success, each failure leaves the stored list as it was, no remote text, unknown models, 403 on a foreign request.
5. Web control, labels and unknown models. Tests: `ModelWindowCatalogRefresh.test.tsx` and the components that show fullness.
6. Reported and declared sizes: Codex, Cursor and Antigravity mappers, table, writer, readers, hydration, merge. Tests: mapper, schema, store upgrade and merge tests.
7. Proof on a copy of the database, then documentation.

## Test plan

Targeted tests per task, no network in any unit test. Then a real refresh in an isolated home, and a count of the 838 sessions on a copy of the database by reported, declared, looked up and unknown. A prototype of D2 to D4 over every model call gives about 687 looked up; the built code must explain any difference.

## Documentation to update

- New ADR 0101 and `docs/adr/0030-kyberdash-declared-context-window-provenance.md`, `docs/adr/README.md`
- `docs/dash/architecture.md`, `docs/dash/field-register.md`, `docs/dash/runbook.md`, `docs/dash/requirements.md`
- `dash/THIRD_PARTY_NOTICES.md`

## Risks

- D9 departs from the written rule on schema versions. The pull request says so.
- The list is edited by the public. A wrong size gives a wrong percentage, which is why it is labelled and never outranks the tool.
- `docs/dash/runbook.md` is being edited on another branch; a small conflict is likely.
