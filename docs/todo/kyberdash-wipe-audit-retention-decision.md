---
id: todo/kyberdash-wipe-audit-retention-decision
title: Decide whether a wipe-all should also clear the operational audit
doc-type: todo
component: KyberDash
status: draft
owner: dpalfery
last-reviewed: 2026-12-31
---

# Decide whether a wipe-all should also clear the operational audit

A wipe-all empties the corpus, but the things below survive it, and the
request that prompted this note was for a wipe that clears *every* row of every
table. Clearing them is a decision, not a bug fix, because most are load-bearing; only the last row has no recorded reason:

| Survivor | Why it is kept |
|---|---|
| `refresh_run` (pre-wipe rows) | [ADR 0032](../adr/0032-kyberdash-user-initiated-clean.md) decision 8 keeps them as audit history. Coverage ignores the rows older than the last clean, so it reports no window *without* the rows being deleted. |
| `operator_setting_*`, `store_state` | They are not corpus. The first hold the five shared settings (folder import, pause, cadence, receiver, port), which `SettingsService` reads; `store_state` holds the schema and detector versions. The wipe changes neither; it records the time it ran in `store_clean_stamp`. |
| `ingest_log`, `token_cache` | Operational audit, and the token/pricing cache. Both rebuild; neither is corpus. |
| `model_context_window_catalog` | The downloaded public model list, replaced on request. |
| `source_checkpoint`, `quarantined_span*`, `ingest_problem*` | Import progress and diagnostic evidence. The C# engine keeps them in every clean. |
| `session` | Each session's id, title and working directory. The row belongs to the harness and not to one collected source, and a clean deletes by source, so it reports zero sessions deleted (`CleanService`). |
| `metric_point` | No recorded reason: the C# engine's clean does not delete them. |

A clean does not shrink the file. SQLite keeps the freed pages until `kyberdash kyber vacuum` runs
([runbook §2b](../dash/runbook.md#2b-database-clean-kyber-clean)).

## What to decide

Either supersede [ADR 0032](../adr/0032-kyberdash-user-initiated-clean.md) decision 8
and widen the clean, or add an explicit opt-in hard reset (for example
`kyberdash kyber clean --all --everything`) whose help text states that it clears the audit, the
caches, and the window catalog. The second leaves the existing contract and its tests
untouched, which is what makes it the smaller change.

Whichever is chosen, the shared settings and the store's own state must survive, or the owner
loses their configuration.
