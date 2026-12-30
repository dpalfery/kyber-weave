## FAILURES

- **Critical — `dash/src/canon/adapters/claude-code.ts:330`:** A Claude call captured by both OTLP and the transcript is counted twice. Transcript import already creates a `tool.invoke` record; `dedupeTwinTurns` only deduplicates model turns.
- **Critical — `dash/src/analysis/findings.ts:509,646,857`:** Claude records retain the name `claude_code.tool`, which takes precedence over `tool_name`. Dormant-tool findings can flag invoked tools, and duplicate-call findings can conflate different tools. Missing arguments are also treated as identical empty arguments.
- **Critical — `dash/web/src/components/SessionInspectorDrawer.tsx:2511-2521`:** Folding discards earlier matching parts from **Copy Turn**. A Claude system-prompt string can start with the billing header and contain additional prompt text, so this silently omits user content. The selected turn’s header can also appear twice.
- **Major — `dash/src/canon/adapters/claude-code.ts:330`:** Existing tool spans were quarantined by the old ingestion path. This change only affects newly ingested spans; rebuilding or renormalizing existing records does not recover them, so historical sessions remain incorrect.
- **Major — `dash/web/src/components/AgentSessionDashboard.tsx:688-690`:** When a captured definition is priced but another tool was invoked without a captured definition, the ranking includes both as *offered* tools. Its offered count and unused-tool conclusions are wrong.

## SKIPPED STEPS / UNVERIFIED CLAIMS / INCOMPLETE WORK / VIOLATIONS

No separate findings.

## CHECKED

| Case | Result |
|---|---|
| Claude tool span classified once within OTLP parent/child pair | holds — `claude-code.ts:325-330` |
| Same call captured by transcript and OTLP | **BROKEN** — `synth.ts:796`, `twin-dedupe.ts:290` |
| Previously quarantined calls recovered | **BROKEN** — `ingest.ts:427`, `backfill.ts:166` |
| Dormant detector resolves Claude tool name | **BROKEN** — `findings.ts:375,509` |
| Duplicate detector distinguishes Claude calls | **BROKEN** — `findings.ts:644-669` |
| Oversized-result detector names Claude tool | **BROKEN** — `findings.ts:855-857` |
| `invoke_agent` attribute lookup | holds — `sessions.ts:125-130` |
| Task-summary attribute lookup | holds — `sessions.ts:179-184` |
| Session invocation names and counts | holds for a single source — `sessions.ts:818-821,1388-1394` |
| Uncalled definition retains its name and cost | holds — `sessions.ts:1407-1432` |
| Ranking excludes invocation-only rows from offered count | **BROKEN** — `sessions.ts:1436-1444`, `SchemaCostRanking.tsx:145-159` |
| Priced definition suppresses banner | holds — `AgentSessionDashboard.tsx:688-690,1200` |
| Per-tool tokens and resident turns display | holds for positive values — `SchemaCostRanking.tsx:348-353,396-403` |
| Overview retains token totals without duplicate section | holds — `AgentSessionDashboard.tsx:942-998,1136` |
| Billing-header folding preserves copied prompt content | **BROKEN** — `SessionInspectorDrawer.tsx:2511-2521,2831-2835` |
| Folded-header provenance renders | holds for indexed entries — `SessionInspectorDrawer.tsx:2938-2940` |
| Shared-context wire type accepts fold metadata | holds — `kyberApi.ts:647-655` |
| Fixture includes new tool-row fields | holds — `asad-session-shape.json:14-20` |

**Gaps:** Read-only review; tests could not run. CodeGraph and documentation MCP were unavailable, so file-based fallback was necessary.
