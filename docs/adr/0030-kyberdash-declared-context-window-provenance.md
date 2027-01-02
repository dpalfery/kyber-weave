---
id: adr/0030-kyberdash-declared-context-window-provenance
title: Declared Context Windows as Their Own Provenance, with Derived Pressure and Inferred Compaction Findings
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2027-01-01
---

# ADR 0030: Declared Context Windows as Their Own Provenance, with Derived Pressure and Inferred Compaction Findings

## Status

Accepted, 2026-10-07. Records decisions D5 and D12 of the KyberDash context-capture plan. Extends
[ADR 0013](0013-telemetry-grounded-finding-contracts-and-waste-ranking.md), whose ranking rule
(decision 2, D6) this record applies. Decision 4 and the order in decision 6 are replaced by
[ADR 0103](0103-kyberdash-looks-up-a-context-size-last-in-a-public-model-list.md), accepted 2027-01-01; the other
decisions stand.

## Context

Context pressure is the share of the context window a turn fills. Its denominator is the window
size, and very few harnesses report that in per-turn telemetry. Without a window, pressure is
`not_measurable`, and the compaction-hazard finding that depends on it is not emitted.

Some harnesses declare a window in their own local configuration. Pi's `models-store.json`
carries a `contextWindow` per model, and a statusline payload can carry `context_window_size`.
The harness declares that number in its own local config, but it is a configured value, not
a measurement of the turn. A configuration that is stale or wrong produces a confident-looking
percentage that is wrong.

The other source would be a model catalog that maps model ids to published windows. A catalog
is not the harness's own view. It needs maintaining as models change, and it guesses which
variant and tier a session actually ran under. This record rejected it; ADR 0103 later allowed a
looked-up size, last and labelled, for the reasons it gives.

KyberDash already keeps two vocabularies apart. Availability (`measured`, `derived`,
`not_measurable`) says where a figure came from. Measurement class (`deterministic`, `inferred`,
`coverage-gap`, ADR 0013 decision 1) says how much a finding can be trusted.

## Decision

1. **A window a harness declares in its own local config counts.** Examples are Pi
   `models-store.json` `contextWindow` and a statusline `context_window_size`.
2. **A declared window is stored with its own provenance, distinct from per-turn telemetry.** A
   consumer can always tell a declared window from a window reported for the turn.
3. **Pressure computed against a declared window is `derived`, never `measured`.**
4. **There is no model catalog.** *Superseded by [ADR 0103](0103-kyberdash-looks-up-a-context-size-last-in-a-public-model-list.md):
   a size may be looked up in a public model list, last, and only where the tool's service is known. Until ADR 0103
   the rule here was that a window is never looked up from a model id.*
5. **The compaction-hazard finding fires against a declared window, with measurement class
   `inferred` and a "declared window" caveat.** Under ADR 0013 decision 2 (D6), it therefore
   ranks below deterministic findings of comparable volume.
6. **Window precedence is reported, then declared, then default — and a default window is
   never used for pressure.** *ADR 0103 puts a looked-up size after the declared one and ahead of
   the unknown; the default is still never used. Where a looked-up size applies, pressure is `derived` and the
   finding fires as `inferred`; the rest of this decision holds for a session that has none of the three.* The #181 refusal to fabricate a window stands: with neither a
   reported nor a declared window, pressure stays `not_measurable` and the session stays an
   unknown-window session. The compaction-hazard finding fires only against a declared or
   reported window, never a default one.

## Alternatives Considered

- **Treat a declared window as measured.** Rejected. It is configuration, not observation. A
  stale entry would produce pressure figures and findings that look as trustworthy as counters
  the provider billed.
- **A model catalog of published windows.** Rejected. It is a second source of truth that has to
  track every model release. It also cannot know the tier, variant or harness override the
  session actually used.
- **Ignore declared windows and leave pressure `not_measurable`.** Rejected. It discards the
  number the harness declares in its own local config, and leaves compaction hazards
  invisible for every harness that does not report a window per turn.
- **Fire the compaction finding as `deterministic` when a window is declared.** Rejected. The
  finding is only as good as the denominator, and ADR 0013 decision 2 exists so that inferred
  findings cannot outrank verified ones.

## Consequences

- The store gains a window source that is not per-turn telemetry, with provenance that every
  consumer has to carry through to the figure it renders.
- Pressure figures can appear for harnesses that had none. Each one is labelled `derived`, and
  the compaction finding carries its caveat, so the gain in coverage does not read as a gain in
  certainty.
- A wrong declared window yields wrong pressure. KyberDash cannot detect that, because it has
  nothing to check the declaration against.
- Harnesses that declare no window stay `not_measurable` for pressure, unless ADR 0103's
  lookup knows their model.

## Related

- [ADR 0013: Telemetry-Grounded Finding Contracts, Waste Ranking, and Relocation Discipline](0013-telemetry-grounded-finding-contracts-and-waste-ranking.md)
  — decision 2 (D6) is the ranking rule: an inferred finding cannot outrank a deterministic finding of comparable token volume
- [ADR 0011: ASAD as the Only Context View and as the Canonical Session Contract](0011-asad-only-context-view-and-payload-contract.md)
  — `not_measurable` reasons rather than zeros
- [ADR 0029: Per-Bucket, OTel-First Content Precedence](0029-kyberdash-per-bucket-otel-first-content-precedence.md)
- [ADR 0101: KyberDash stores the context size each tool reports, per turn](0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md)
  — extends decision 6: a reported size is stored per turn, and fullness uses each turn's own
- [ADR 0103: KyberDash looks a context size up in a public model list](0103-kyberdash-looks-up-a-context-size-last-in-a-public-model-list.md)
  — replaces decision 4 and changes the order in decision 6
- [KyberDash architecture](../dash/architecture.md)
