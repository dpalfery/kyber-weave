## FAILURES

- **Major — `dash/src/providers/claude.ts:396`**: Two genuine Claude calls with distinct message IDs but identical counters within 60 seconds are merged, even across a new user prompt. Turns and usage disappear. The plan’s counter-matching decision does not excuse this data loss.
- **Major — `dash/src/canon/twin-dedupe.ts:212`**: The same heuristic drops genuine same-counter file turns for *every* harness, including retries. Session, run and finding totals are understated.
- **Major — `dash/src/synth/synth.ts:840`**: Counter bucketing also merges non-contiguous desktop calls: an A/B/A sequence loses the second A even when B is a different turn.
- **Major — `dash/src/synth/readers/claude.ts:149`**: For matching usage at 0, 50 and 100 seconds, the reader chains all three groups, but the provider compares against the first call and emits two. Positional pairing then leaves the second call without its content.
- **Major — `dash/src/canon/twin-dedupe.ts:180`**: Rebuilding content from parts overwrites same-bucket content on legacy records without parts. Likewise, two flat-content donors with the same key lose one value. Schema migration explicitly retains such records (`store.ts:358`).
- **Minor — `dash/src/canon/twin-dedupe.ts:170`**: Merged parts retain their original per-turn `order` values. `contentFromParts` sorts on those values, so two multi-part halves interleave instead of preserving keeper-first conversation order.
- **Minor — `dash/src/synth/synth.ts:986`**: Serial synthesis collapses across the entire input, but `synthesizeParallel` collapses separately per chunk (`synth.ts:1051`). A pair straddling a chunk boundary produces different records, violating the parity contract.

## INCOMPLETE WORK

- **Major — `dash/src/refresh/registry.ts:20`**: Bumping the parser version re-reads old transcripts but does not repair their stored rows. `recordsForUncoveredCommit` excludes existing span IDs (`refresh/orchestrator.ts:475`), and `commitSourceUnit` never removes obsolete ones (`store.ts:1236`). Old duplicate rows and stale content remain after the checkpoint advances. The new test seeds only one old row and checks the checkpoint, not repair (`pipeline.test.ts:305`).

## VIOLATIONS

- **Minor — `docs/plans/README.md:28`**: The plan is archived with no canonical documentation harvested, despite the inventory’s closeout rule (`README.md:12`). The new file-only dedupe behavior is absent from the architecture contract.

## CHECKED

| Case | Result |
|---|---|
| Refresh SQL comment relocation preserves the schema | holds — `refresh-run.ts:60` |
| File-only duplicate collapse preserves genuine turns | **BROKEN** — `twin-dedupe.ts:212` |
| Content transplant preserves legacy flat content | **BROKEN** — `twin-dedupe.ts:180` |
| Merged parts retain conversation order | **BROKEN** — `twin-dedupe.ts:170` |
| Claude extraction distinguishes genuine calls | **BROKEN** — `providers/claude.ts:396` |
| Reader and extractor agree on turn boundaries | **BROKEN** — `readers/claude.ts:149` |
| Desktop synthesis respects intervening calls | **BROKEN** — `synth.ts:840` |
| Serial and parallel synthesis agree across chunks | **BROKEN** — `synth.ts:986` |
| Parser-version bump repairs existing records | **BROKEN** — `registry.ts:20`, `orchestrator.ts:475` |
| Version bump invalidates Claude checkpoints | holds — `registry.ts:40`, `source-state.ts:106` |
| Completed plan’s decisions reach current documentation | **BROKEN** — `docs/plans/README.md:28` |

**GAPS:** Read-only review; commands and gates could not be run. CodeGraph and documentation MCP tools were unavailable, so documentation was read from the index.
