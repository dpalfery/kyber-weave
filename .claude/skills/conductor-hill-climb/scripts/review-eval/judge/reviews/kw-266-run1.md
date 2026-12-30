## FAILURES

- **Major — `dash/src/cli/doctor.ts:190`:** A Warp database can be stat-able but unreadable. Doctor returns immediately on `existsSync`, while `openDatabase` can fail copying that same file; Warp discovery then swallows the error. The requested permission diagnosis is missed.
- **Major — `dash/src/cli/doctor.ts:351`:** Permission errors are included in the verdict only when *no* candidates are found. If Warp Stable is readable but Preview is denied, doctor reports OK and hides the missing Preview data.
- **Major — `dash/src/providers/devin.ts:525`:** After an unpriced transcript is ingested, setting `devin.acuUsdRate` does not price existing canonical records. Refresh reuses unchanged fingerprints (`refresh/source-reader.ts:216`), and even a reread excludes existing span IDs (`refresh/orchestrator.ts:481`).
- **Major — `dash/src/providers/devin.ts:304`:** A transcript with a step-level `timestamp` but no `metadata.created_at` or matching `sessions.db` row loses its timestamp. Refresh consequently rejects the call as `MISSING_TIMESTAMP` (`refresh/source-reader.ts:175`).
- **Major — `dash/src/cli/doctor.ts:344`:** A parser yielding zero calls is counted as successfully parsed. The new empty-transcript fixture therefore produces an OK Devin verdict despite providing no usable records; malformed transcripts can do the same.
- **Minor — `dash/src/cli/doctor.ts:248`:** The permission advice always prescribes macOS Full Disk Access, including for ordinary Linux or Windows permission errors.
- **Minor — `dash/src/cli/doctor.ts:361`:** A valid JSON rate such as `1e999` becomes `Infinity`, which doctor accepts as configured, although the parser rejects it as non-finite.
- **Minor — `dash/src/cli/doctor.test.ts:529`:** The chmod test fails when run as root, which can traverse the locked directory. Existing permission tests explicitly skip that case.

## SKIPPED STEPS

No evidence available to establish skipped steps.

## UNVERIFIED CLAIMS

No agent claims or logs were supplied.

## INCOMPLETE WORK

- **Major — `docs/plans/README.md:28`:** The plan is marked complete and archived even though its Warp permission-surfacing contract is incomplete.

## VIOLATIONS

None beyond the failures above.

## CHECKED

- Missing-rate Devin discovery — **holds**, `dash/src/providers/devin.ts:585`.
- Missing-rate parsing and marker — **holds** at parser boundary, `dash/src/providers/devin.ts:525`; canonical repricing later is **BROKEN**, `dash/src/refresh/orchestrator.ts:481`.
- Transcript timestamps — **BROKEN**, `dash/src/providers/devin.ts:304`.
- Missing-rate doctor verdict — **holds** for discovered candidates, `dash/src/cli/doctor.ts:360`.
- Empty parsed transcript verdict — **BROKEN**, `dash/src/cli/doctor.ts:344`.
- Stat-able unreadable Warp database — **BROKEN**, `dash/src/cli/doctor.ts:190`.
- Partially accessible Warp roots — **BROKEN**, `dash/src/cli/doctor.ts:351`.
- Permission advice across platforms — **BROKEN**, `dash/src/cli/doctor.ts:248`.
- Finite configured rate validation — **BROKEN**, `dash/src/cli/doctor.ts:361`.
- Permission regression test under root — **BROKEN**, `dash/src/cli/doctor.test.ts:529`.
- Plan closeout — **BROKEN**, `docs/plans/README.md:28`.

**GAPS:** Read-only review; commands, build, tests, documentation validation and drift were not run. CodeGraph and documentation MCP tools were unavailable; documentation-index fallback was used.
