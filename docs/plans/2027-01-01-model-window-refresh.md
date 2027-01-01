---
id: plans/2027-01-01-model-window-refresh
title: Refresh model context sizes from a public list
doc-type: plan
status: draft
component: KyberDash
owner: dpalfery
last-reviewed: 2027-01-01
documentation-impact: extends-component
impact-components: [KyberDash]
task-file: none
---

# Refresh model context sizes from a public list

Status: In progress
Date: 2027-01-01
Goal: Make "Refresh model windows" download real context sizes, and use them as the last resort where a tool gives none.

## Request

- R1. The button downloads LiteLLM's public model list from one fixed address. No schedule, no automatic download.
- R2. A trimmed copy ships with KyberDash, so sizes work offline and before the first refresh.
- R3. Order of trust: reported, declared, looked up, unknown. The 200,000 default is never used for fullness.
- R4. The size used is the one for the service the tool runs through. No entry, or entries that disagree, means unknown. A Copilot turn is never looked up.
- R5. A looked-up size is labelled "looked up" wherever fullness or a context warning shows. Fullness from it is `derived`; a warning from it is `inferred`.
- R6. A failed or invalid download changes nothing stored and says so. Remote text never reaches the page. Size and time are bounded.
- R7. The operator sees what was updated, what failed, when it last ran and which models have no known size.
- R8. Sessions whose looked-up size a refresh changed are rebuilt. Runs from before this change need no repair.
- R9. A new decision record replaces decision 4 of ADR 0030.

## Decisions

| ID | Decision | Options considered | Why |
| --- | --- | --- | --- |
| D1 | One class, `SessionContextWindows`, gives the session's size, its source and each turn's size. The projection and the findings both use it. | Separate lookups in the projector, findings and rollups | The same session must get the same size everywhere. |
| D2 | The service comes from the tool: Claude Code is `anthropic`, Codex is `openai` and `chatgpt` together. Every other tool has no known service, so its models stay unknown. | Accept a model when every service in the list agrees; read the service from a prefix in the model name | OpenCode, Cursor and Antigravity can run a model through many services, or on the local machine with a smaller size. Copilot reports its own size and its service changes it, so a listed size would be a guess. |
| D3 | Names match exactly after upper-casing, reading `.` between digits as `-`, and removing a prefix equal to the service. Nothing is matched by similarity. | Reuse the price aliases | Price aliases join models of equal price, not of equal size. |
| D4 | The list is used only when no turn of the session has a usable reported or declared size, and only when it knows every turn that sent input. Turns may have different sizes. | Fill single turns; take the first or the largest | The store keeps one source per session, and a turn without a size is compared with the session's. Filling some turns would label a looked-up size as reported, or compare one model with the size of another. |
| D5 | Fullness divides by `max_input_tokens`. | Total window | The numerator counts input tokens only, so the largest input allowed is the matching limit. |
| D6 | The whole list is one unit of refresh, named `litellm`. Each row keeps its service in `vendor`. No table changes. | One unit per service | There is one download, so it succeeds or fails as one. |
| D7 | The document is refused as a whole when it is not a JSON object, or holds fewer than 1,000 usable sizes. | Accept any valid JSON | An empty but valid file must not wipe the list. |
| D8 | The newer of the bundled and the stored list is used. | Stored list always wins | An upgrade can ship a newer copy than an old refresh. |
| D9 | A refresh rebuilds only sessions that used a model whose looked-up size changed, inside the request and with ingestion paused, as a database clean does. | Rebuild everything; leave it to the next scheduled pass | An unchanged list costs nothing, and the reported count is true. |
| D10 | The harness answer counts its sessions with a looked-up size, and the page shows that count next to fullness. | A new stored basis value | The stored basis allows only `measured` and `derived`, and `derived` also covers locally counted text, so it cannot say "looked up". |

## Design harvest

| ID | Fact |
| --- | --- |
| H1 | `IModelWindowSource.FetchAsync` is the network seam. The adapter allows only the fixed https address, follows no redirect, stops reading past the size cap and returns a fixed failure code. |
| H2 | `ModelWindowList` parses and validates a document. The bundled copy uses the upstream format cut down to the service and the size, so one parser reads both. |
| H3 | `ModelWindowLookup` answers the size for a tool and a model, or that it is unknown. |
| H4 | The stored source of a looked-up size is `catalog`; people see "looked up". |
| H5 | `POST /api/kyber/model-catalog/refresh` answers the refresh, `GET /api/kyber/model-catalog` the list in use, when it was last refreshed and the models without a size. |
| H6 | A looked-up size is the most the service accepts for the model, not proof of what the tool was set to use. |
| H7 | The refresh route keeps the rule of every route that changes something: a request with an `Origin` header gets 403. Browsers add that header to every `POST`, so the button on the dashboard page is refused too, and says so. The route works for a local program such as `curl`. |
| H8 | A session whose captured text was deleted and that gets no new records is not rebuilt by a refresh. |

## Tasks

1. List, lookup and order: `KyberDash.Domain`. Tests: `ModelWindowListTests`, `ModelWindowLookupTests`.
2. Bundled copy, stored list and download: `KyberDash.Contracts`, `KyberDash.Data`. Tests: `ModelWindowRepositoryTests`, `LiteLlmModelWindowSourceTests` with a fake message handler.
3. Projector and findings use the lookup; changed sessions are rebuilt; rollups and report mark it derived. Tests: one session gives the same size and source in the projection and the finding; a Copilot turn stays unknown.
4. Refresh service and endpoints. Tests: success, each failure leaves the stored list as it was, 403 on a foreign request.
5. Web control, label and models without a size. Tests: `ModelWindowCatalogRefresh.test.tsx`, `HarnessDetail` test.
6. Proof in an isolated home with a real download, then documentation.

## Test plan

Targeted tests per task, no network in any unit test. Then the real service in an isolated home: a real refresh, and new turns for Claude Code, Codex and Copilot. The names of Claude Code and Codex models in a copy of the real store are compared with the list.

## Documentation to update

- New ADR 0103, `docs/adr/0030-kyberdash-declared-context-window-provenance.md`, `docs/adr/README.md`
- `docs/dash/architecture.md`, `docs/dash/runbook.md`, `docs/dash/requirements.md`
- `dash/THIRD_PARTY_NOTICES.md`

## Risks

- The list is edited by the public. A wrong size gives a wrong percentage, which is why it is labelled and never outranks the tool.
- Sessions stored before this change stay unknown until they get new records or a refresh changes their size.
- The button cannot work from a browser page until the owner decides whether the server may accept its own page (H7).
- `docs/dash/runbook.md` is being edited on another branch; a small conflict is likely.
