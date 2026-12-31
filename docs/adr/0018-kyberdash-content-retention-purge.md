---
id: adr/0018-kyberdash-content-retention-purge
title: Stored Content with a 14-Day Automatic Purge
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2026-12-31
---

# ADR 0018: Stored Content with a 14-Day Automatic Purge

## Status

Accepted, 2026-09-13. Extends [ADR 0008](0008-kyberdash-single-canonical-store.md) and [ADR 0014](0014-unclipped-turn-inspection-and-copy-out-protocol.md). Records spine decision D18 (store content; purge after 14 days; never hashes-only).

Amended 2026-12-31: **deleting text is the operator's choice, not automatic.** This replaces decisions 1
to 4; decision 5 stands.

- Deletion is off by default. The operator turns it on in the shared settings and chooses how many days of
  text to keep, 1 to 3650. The suggestion is 14.
- A pass runs in the `kyberdash web` engine after the projection. It deletes the text of content parts and
  of tool call inputs and results, and keeps each part's size in tokens. Sessions, records, token counts,
  costs and findings stay. The C# engine stores no raw packets, so there are none to keep.
- Text goes a whole session at a time, once the session has had no activity for the chosen days. Deleting
  the old part of a session in use would change its findings, and the next import of its file would bring
  the text back.
- A session without its text is not projected again, because its findings and context figures cannot be worked
  out without the text. They stay as they are until its records change. From then on it is worked out from what is
  left, and keeps the earlier findings that its records do not contradict.
- The delete checks again, inside its own write, that the session is still idle and that no record was stored
  since the projection was checked. Otherwise it deletes nothing and the next pass tries again.
- Turning it off or changing the days stops a running pass before its next session.
- There are two new tables: `operator_setting_text_retention` holds the setting and `record_text_deletion` marks
  the records whose text was deleted. The store version is not raised, because raising it discards the database.
- The C# engine had recorded a purge cutoff on every pass without deleting anything. Those marks are now
  written only after a pass that finished deleting.

The reason: deletion cannot be undone, and only the operator knows how long the text is useful to them.
The [runbook](../dash/runbook.md#4-content-retention-policy) has the operating detail.

## Context

[ADR 0014](0014-unclipped-turn-inspection-and-copy-out-protocol.md) requires unclipped plaintext in the Context Inspector and a 14-day rolling retention window so that local `canon.db` does not accumulate unbounded prompt text. The spine plan answered Q3 the same way: persist content, then purge it; do not invent a hashes-only store.

The dedicated `kyber purge-content` CLI named in ADR 0014 was not shipped. Retention had to land without racing the schema-11 checkpoint migration (`store.ts` / `source-state.ts`) and without deleting `records.raw`.

## Decision

1. **Content stays on the record for 14 days.** `CONTENT_RETENTION_DAYS` is 14. Newer `content_json` / `parts_json` remain available to the inspector.
2. **Automatic purge after local refresh.** `purgeExpiredContent` runs at the end of `refreshHarnessSources` (after harness jobs drain, before derived-session rebuild). The pass stamps metadata `content_retention_days` and `content_purged_through`.
3. **Empty content in place; never delete `records.raw`.** Rows stay. `setContent` writes `'{}'` for `content_json` and NULL `parts_json`. A SQL NULL in `content_json` would break `toRecord` JSON parse, so the empty object is the purge sentinel. Compressed `records.raw` is untouched (ADR 0008).
4. **No schema bump for retention.** The purge uses existing columns and metadata keys. Checkpoint/provenance remain schema 11.
5. **Hashes-only storage is rejected.** Inspection and copy-out still require plaintext inside the window.

## Alternatives Considered

- **Hashes-only after ingest.** Rejected. Destroys the inspector ADR 0014 exists for.
- **Standalone `kyber purge-content` as the only path.** Deferred. Operators currently get the window by running `dash refresh`; an explicit purge command remains unshipped.
- **NULL `content_json` as the purged form.** Rejected. `toRecord` JSON-parses that column; NULL would fail reads.

## Consequences

- Refresh is the operational retention trigger documented in the [runbook](../dash/runbook.md).
- `kyber build` does not itself purge content.
- Findings, tokens, timestamps, and raw payloads survive past 14 days; assembled inspector text does not.

## Related

- [ADR 0008: Single Canonical Store](0008-kyberdash-single-canonical-store.md)
- [ADR 0014: Unclipped Turn Inspection and Copy-Out](0014-unclipped-turn-inspection-and-copy-out-protocol.md)
- [ADR 0016: Harness-Source Refresh](0016-kyberdash-harness-source-refresh.md)
- [KyberDash architecture](../dash/architecture.md)
- [KyberDash runbook](../dash/runbook.md)
