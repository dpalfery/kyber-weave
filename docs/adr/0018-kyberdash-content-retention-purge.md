---
id: adr/0018-kyberdash-content-retention-purge
title: Stored Content and the Operator's Text Deletion
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2026-12-31
---

# ADR 0018: Stored Content and the Operator's Text Deletion

## Status

Accepted, 2026-09-13. Extends [ADR 0008](0008-kyberdash-single-canonical-store.md) and [ADR 0014](0014-unclipped-turn-inspection-and-copy-out-protocol.md). Records spine decision D18 (store content; never hashes-only).

Amended 2026-12-31: **deleting text is the operator's choice, not automatic.** The Decision section states the
amended decision. It replaces the original decisions 1 to 4: a fixed 14-day window, a purge after every refresh,
`{}` in `content_json` as the mark of purged content, and no new tables. The original decision 5 stands. The reason:
deletion cannot be undone, and only the operator knows how long the text is useful to them. The C# engine had also
recorded a purge cutoff on every pass without deleting anything.

## Context

[ADR 0014](0014-unclipped-turn-inspection-and-copy-out-protocol.md) requires unclipped plaintext in the Context Inspector. As first written it also required a 14-day rolling retention window, so that local `canon.db` would not accumulate unbounded prompt text; since 2026-12-31 it leaves retention to the operator's setting that this record describes. The spine plan had answered Q3 the same way as the original: persist content, then purge it; do not invent a hashes-only store.

The dedicated `kyber purge-content` CLI named in ADR 0014 was not shipped. Retention had to land without racing the schema-11 checkpoint migration (`store.ts` / `source-state.ts`) and without deleting `records.raw`.

## Decision

1. **Deletion is off until the operator turns it on.** They do that in the shared settings and choose how many
   days of text to keep, 1 to 3650. The suggestion is 14. A stored number outside that range deletes nothing.
   Turning it off or changing the days stops a running pass before its next session.
2. **Text goes a whole session at a time**, once the session has had no activity for the chosen days. Deleting
   the old part of a session in use would change its findings, and the next import of its file would bring the
   text back. The deletion runs after the projection, at the end of an engine pass or of a terminal import. The delete checks again, inside its
   own write, that the session is still idle and that no record was stored since the projection was checked.
   Otherwise it deletes nothing and the next pass tries again. The cutoff is recorded only when a pass leaves
   none of that text behind, by a write that refuses if the setting changed or a record was stored meanwhile. The text of a record that belongs to no session goes once the record itself is that old, in
   groups of up to 500 records.
3. **Sizes and results stay.** The pass deletes the text of content parts and of tool call inputs and results, and
   keeps each part's size in tokens. Sessions, records, token counts, costs and findings stay. The C# engine stores
   no raw packets, so there are none to keep.
4. **A session without its text is not projected again.** Its findings and context figures cannot be worked out
   without the text, so they stay as they are until its records change. From then on it is worked out from what is
   left, and keeps the earlier findings that its records do not contradict. When a second harness starts to use the
   session's key, what was worked out stays under the old id, whether its text is deleted before or after that. A clean of one
   harness removes it only if it came from that harness's records.
5. **Two new tables, no new store version.** `operator_setting_text_retention` holds the setting and
   `record_text_deletion` marks the records whose text was deleted. Raising the store version would discard the
   database.
6. **Hashes-only storage is rejected.** Inspection and copy-out need the plain text for as long as it is kept.

The [runbook](../dash/runbook.md#4-content-retention-policy) has the operating detail.

## Alternatives Considered

- **Hashes-only after ingest.** Rejected. Destroys the inspector ADR 0014 exists for.
- **Standalone `kyber purge-content` as the only path.** Deferred. The running engine deletes at the end of a pass; an explicit purge command remains unshipped.
- **Deleting automatically after 14 days.** The original decision, replaced on 2026-12-31.
- **Deleting each record's text by its own age.** Rejected. It would change the findings of a session in use.

## Consequences

- Text stays in `canon.db` without limit until the operator turns deletion on.
- A terminal `kyber refresh` deletes nothing. A pass of the running engine does, and so does a terminal `kyber import-history`, which runs the same pass.
- After deletion the inspector shows sizes in place of the text. Findings, tokens, timestamps and costs survive.
- Session titles, error messages and finding titles stay, and can quote captured words.

## Related

- [ADR 0008: Single Canonical Store](0008-kyberdash-single-canonical-store.md)
- [ADR 0014: Unclipped Turn Inspection and Copy-Out](0014-unclipped-turn-inspection-and-copy-out-protocol.md)
- [ADR 0016: Harness-Source Refresh](0016-kyberdash-harness-source-refresh.md)
- [KyberDash architecture](../dash/architecture.md)
- [KyberDash runbook](../dash/runbook.md)
