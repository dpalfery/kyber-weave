---
id: adr/0016-kyberdash-harness-source-refresh
title: Harness-Source Jobs, Client-Surface Identity, and Checkpointed Local Refresh
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2026-12-31
---

# ADR 0016: Harness-Source Jobs, Client-Surface Identity, and Checkpointed Local Refresh

## Status

Accepted, 2026-09-12; harvested as shipped 2026-09-13. Extends [ADR 0008](0008-kyberdash-single-canonical-store.md) and [ADR 0009](0009-multi-signal-ingestion-span-shaped-record.md). The schema-11 checkpoints and split identities now match this decision; the public command is `kyberdash dash refresh`, not `kyber-weave dash refresh` (corrected 2026-10-16, below). Verified behaviour lives in [KyberDash architecture](../dash/architecture.md#local-harness-source-refresh).

Amended 2026-10-10 ([issue #319](https://github.com/dpalfery/kyber-weave/issues/319)):
decision 1's refresh-trigger sentence is revised, and so is the rejected alternative it
decided. A surface may now ask for a refresh — the web dashboard's **Refresh data** and the
tray's refresh both go to `POST /api/kyber/refresh` on the engine — but the ask is a request
to run the refresh lifecycle, never a way to choose what gets read: whether a run reads
folder sources at all is the shared setting `settings.folder_import.scheduled`, off by
default, and only a terminal `dash refresh` (trigger `cli`) always imports. The scheduling
that drives those asks, the one-off import, and the hosts that own them are decided in
[ADR 0033](0033-kyberdash-surfaces-are-display-layers.md) and stated as a standing boundary
in [`rules/kyberdash-display-layer`](../rules/kyberdash-display-layer.md). Decisions 2–8
are unchanged.

Amended 2026-10-16: decision 1's command name is corrected. The public command is
`kyberdash dash refresh` — the `dash refresh` leaf on the KyberDash CLI — and not
`kyber-weave dash refresh`, which the separate `kyber-weave` binary does not register. The
original text named the wrong binary; no behaviour changes, and decisions 2–8 are unaffected.

Amended 2026-12-31: decision 6 originally ended with a purge of content older than 14 days after every refresh. Old
text is now deleted only when the operator turns that on, and only by the running web engine
([ADR 0018](0018-kyberdash-content-retention-purge.md)).

Amended 2026-11-10 ([plan](../archive/plans/2026-11-10-kyberdash-refresh-out-of-memory.md)): the repair contract gains three rules for calls that have no native id, and decision 7's stable identity now holds for them too. No new decision is recorded; this amendment is the record.

- **Window-independent hash identity.** A hash-backed record's ordinal is its occurrence index among the batch's calls with the same native session id and timestamp, not its index in the windowed batch. A re-read of the same call gets the same id whatever the history window starts at. No parser contract version changes: a unit whose source changed is re-read under the new ids, and an unchanged unit keeps its old ids.
- **Supersede on commit.** `CanonStore.commitSourceUnit` (now `CanonStoreRepository.CommitSourceUnit` in the C# engine, [ADR 0084](0084-kyberdash-csharp-engine.md)) runs in one transaction. Before it writes, it deletes existing `llm.invoke` rows of the same harness and source key whose session, timestamp and name match a call in the batch, whose span is not in the batch, and whose stored payload is hash-backed (`raw.provenance.recordDigest`). Their `tool.invoke` children and provenance rows go with them. Rows with a stable native id are never touched.
- **Schema 24 repair.** A store on schema 23 is repaired once, when a build of this version opens it. In each group of call rows that more than one import wrote (same harness, session, timestamp and name), it keeps the latest import's rows and deletes the older hash-backed rows with their children and provenance. A group written by one import is left alone. Older builds refuse a schema 24 store, as they do for every schema step.

Decision 6's additive rule is qualified by the supersede rule: deletions are limited to stale hash-backed copies. The raw payload of a row that stays is still never rewritten by a refresh; a deleted stale copy's payload goes with its row. The architecture passage is [record identity and the window-independent ordinal](../dash/architecture.md#record-identity-and-the-window-independent-ordinal), and the upgrade steps are in the [runbook](../dash/runbook.md#2e1-upgrading-the-store-to-schema-24-duplicate-record-repair).

## Context

KyberDash fills `canon.db` from local coding-harness history as well as OTLP. Vendor folders, model names, and provider objects are not the same as the surfaces a developer filters on. A Gemini chat store is not Antigravity; Copilot CLI is not Copilot for VS Code; Codex Desktop and Codex CLI share a root and differ by native originator. Collapsing those identities makes Context Doctor filters lie, and a full-corpus reparse on every run does not scale.

The [refresh pipeline plan](../archive/plans/2026-09-06-kyberdash-refresh-pipeline.md) fixed the product contract before the checkpointed, record-windowed scheduler landed. This record keeps those constraints from being renegotiated.

## Decision

1. **Public command.** Local-history ingest is `kyberdash dash refresh` — the `dash refresh` leaf on the KyberDash CLI. It is neither a top-level `refresh` command nor a branch on the separate `kyber-weave` binary. `--history-weeks` is a positive integer; omission means two weeks (`DEFAULT_HISTORY_WEEKS = 2`). There is no public `--provider` / vendor selector. Usage errors (invalid `--history-weeks`) exit `2` before the store opens; any failed harness job or derivation failure exits `1`; complete success, including absent sources, exits `0`. A dashboard refresh button is not a decision about sources: it asks the engine to run a refresh (`POST /api/kyber/refresh`), and the run reads folder sources only when the shared setting `settings.folder_import.scheduled` is `on`. A terminal `dash refresh` (trigger `cli`) is the one run that always imports, because a person typing it asked for their own history back ([ADR 0033](0033-kyberdash-surfaces-are-display-layers.md) decisions 2 and 6).
2. **One logical job per harness source type**, not per vendor, parent dot-folder, or file. Native files or database records are the units of work inside a job.
3. **Client surfaces stay distinct** whenever the source supplies deterministic evidence (`antigravity` / `antigravity-cli` / `antigravity-ide`; Copilot CLI vs editor vs agent; Codex and Claude classified from native originator/entrypoint, with an explicit unclassified bucket when evidence is missing). VS Code distributions of one client remain one harness. A shared store with no client discriminator (today: Kilo's shared runtime DB) stays one honest identity rather than a guessed split.
4. **Gemini is a model/provider identity, not a coding harness.** Canonical records must not use harness `gemini` merely because an Antigravity session used a Gemini model. Network sources such as Vercel Gateway stay off this local-history job set.
5. **Windowing is record-timestamped and UTC-anchored.** Inclusion is `[commandStartedAt - N×7 days, commandStartedAt]`. A chat that crosses the cutoff contributes only in-window records. File mtime is a discovery hint, never a semantic timestamp. Future-dated records are quarantined, not imported.
6. **Reruns are checkpointed, idempotent, and additive.** Schema version **11** adds `source_checkpoint` and `record_provenance`. `CanonStore.commitSourceUnit` (now `CanonStoreRepository.CommitSourceUnit`) writes accepted records, provenance, and the unit checkpoint in one transaction. They do not rewrite or delete `records.raw`. A failed harness job does not cancel other jobs. Successful jobs persist and derive. Derivation failure does not roll back committed raw rows. A source disappearing from discovery never auto-deletes history. After its own jobs drain, the running web engine deletes old text if the operator turned that on; a terminal refresh deletes none (amended 2026-12-31, [ADR 0018](0018-kyberdash-content-retention-purge.md)).
7. **Stable identity is split-surface plus native ids**, not array position. OTLP counters remain authoritative; file content fills gaps. Generic OTLP without a deterministic client is unclassified, not merged into a guessed harness.
8. **Implementation stays in the merge zone.** Reuse upstream parser, `DateRange`, cache, and provider discovery through Kyber-owned adapters under `dash/kyber/refresh/**`. That directory is an ADR 0006 contact surface: `isAllowedUpstreamImporter` in `dash/kyber/tools/boundary.ts` already allowlists `kyber/refresh/` alongside `synth/**` and `canon/adapters/**`. Edits to `dash/src/**` are not authorized by this decision.

## Implementation notes (harvest 2026-09-13)

- Gemini is excluded from harness jobs and from `canonicalHarnessId`. `SURVEYED_HARNESSES` still lists `gemini` as an E4 **survey family** for cache-counter vocabulary; that is not a stored harness id. The web harness selector may still show a **Gemini** display label (G4a); it must not query `runs?harness=gemini` as a coding-harness filter.
- `dash/kyber/cli/refresh.ts` re-exports `refreshHarnessSources` (alias `refreshLocalProviders`) and does not walk providers itself.
- Orchestrator `RefreshReport.exitCode` is `0 | 1`. Exit `2` is Commander `invalidArgument` on `--history-weeks`, not a report field.

## Alternatives Considered

- **One job per upstream provider object.** Rejected. Antigravity's three roots and Copilot's source types would collapse in the scheduler even if the UI later tried to split them.
- **Treat Gemini as a harness because Antigravity lives under `~/.gemini`.** Rejected. Path coincidence is not client identity; it already produced false rollups.
- **Infer missing client splits from vendor or model.** Rejected. Unclassified or shared identities are honest; guessed filters are not.
- **A UI-triggered refresh that decides its own sources.** Rejected. The CLI contract —
  windowing, checkpoints, per-harness isolation — is what makes a refresh safe to ask for
  repeatedly, so a surface's **Refresh data** is an API request to that same engine rather
  than a second implementation: it cannot widen the window, choose the sources, or import
  folder history the setting has withheld. Before the CLI contract existed, a button would
  have hidden the same full-corpus failure modes.

## Consequences

- Split surfaces persist as distinct harness ids (`copilot-cli`, `cursor-agent`, `claude-unclassified`, and the rest of the registry inventory).
- `normalizeHarnessName` must not collapse those ids. Survey-family maps may still group split surfaces onto a shared E4 cache survey (telemetry vocabulary, not stored identity).
- Schema 11 migrates in place; production stores still need the existing backup path before opening a new binary.
- CLI output must stay free of chat content and raw local paths.
- The surfaces' refresh is a request over `POST /api/kyber/refresh`; the schedule that
  normally issues it is owned by `JobHost` (`dash/src/jobs/host.ts`) in the `kyberdash web`
  server, and a run whose only question was "did a human ask" is answered by the trigger,
  not by which surface pressed the button
  ([ADR 0033](0033-kyberdash-surfaces-are-display-layers.md)).

## Related

- [ADR 0033: The KyberDash Tray and Web Dashboard Are Display Layers](0033-kyberdash-surfaces-are-display-layers.md) — the engine hosts the jobs, and folder import is opt-in
- [KyberDash display-layer rule](../rules/kyberdash-display-layer.md) — the surfaces hold no scheduler or job
- [KyberDash architecture](../dash/architecture.md)
- [ADR 0006](../archive/adrs/0006-kyberdash-soft-fork-merge-zone-and-embedded-receiver.md) — `dash/kyber/refresh/**` adapter seam
- [ADR 0008](0008-kyberdash-single-canonical-store.md)
- [ADR 0009](0009-multi-signal-ingestion-span-shaped-record.md)
- [ADR 0018](0018-kyberdash-content-retention-purge.md) — the operator's deletion of old text
- [Plan: KyberDash harness-source refresh pipeline](../archive/plans/2026-09-06-kyberdash-refresh-pipeline.md)
