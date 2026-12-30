## FAILURES

- **Major — `src/KyberWeave.Core/Docs/Validation/PlanInventoryValidator.cs:100`:** A Markdown link inside a code fence or comment counts as a reachable plan. The inventory can therefore say “None” while an unlisted plan escapes `KW-DOC-LIFECYCLE-001`; the loader extracts links with a regex, including non-rendered text (`DocumentLoader.cs:273–276`).
- **Major — `src/KyberWeave.Core/Docs/Validation/PlanInventoryValidator.cs:100`:** A real reference-style link such as `[Rollout][plan]` with `[plan]: rollout.md` is not extracted. A listed plan is falsely reported as unlisted, causing `docs validate` to fail.
- **Major — `dash/dash/src/pages/ContextDoctor.tsx:154`:** Clicking a finding’s turn evidence drops its `runId`. Produced findings contain turn indices and run IDs (`dash/kyber/analysis/findings.ts:421–458`), but `TurnDetail` receives no run ID and cannot resolve the originating session.
- **Major — `dash/dash/src/pages/ContextDoctor.tsx:106–123`:** A failed findings request becomes an empty array and displays **“No findings detected”** rather than an error. Failed harness and run requests similarly appear as no observed harnesses. This presents unavailable diagnostics as a clean result.
- **Minor — `dash/dash/src/components/kyber/HierarchyBreadcrumb.tsx:73`:** On a finding detail with a run but no execution, the run breadcrumb is marked as the current page and rendered as a non-clickable span. `FindingDetail.tsx:124` supplies that run, so users cannot navigate directly back to it.
- **Minor — `docs/dash/architecture.md:372`:** The updated text says Context Doctor ranks harnesses by pressure and cache invalidation. The page passes rollups through without ranking (`ContextDoctor.tsx:112–117`); the store orders them alphabetically (`dash/kyber/canon/store.ts:1772`).

## SKIPPED STEPS / UNVERIFIED CLAIMS / INCOMPLETE WORK / VIOLATIONS

No agent claims or logs were supplied. Build, analyzer, test, and documentation gates could not be run in this read-only review.

## CHECKED

- **Holds:** Default landing and renamed navigation — `App.tsx:548,641–644,805–808`.
- **Holds:** Rail and harness selection return to the renamed root — `App.tsx:886–889,938–946`.
- **Holds:** Detail-page root callbacks use the renamed level — `App.tsx:1063–1096`.
- **BROKEN:** Landing evidence must open its originating turn — `ContextDoctor.tsx:154`.
- **BROKEN:** Failed diagnostic requests must not appear clean — `ContextDoctor.tsx:106–123`.
- **BROKEN:** Finding breadcrumbs must permit navigation to their run — `HierarchyBreadcrumb.tsx:73`; `FindingDetail.tsx:124`.
- **Holds:** Renamed page and breadcrumb IDs match the live e2e selectors — `ContextDoctor.tsx:127`; `HierarchyBreadcrumb.tsx:55`; `spine.spec.ts:14,57`.
- **Holds:** Refresh-filter selectors use the renamed IDs — `refresh-filters.spec.ts:74–77,126–130`.
- **Holds:** The CLI invokes the lifecycle validator and adds its diagnostics — `DocsValidateCommand.cs:27`.
- **Holds:** A missing index produces no lifecycle findings — `PlanInventoryValidator.cs:62–63`.
- **Holds:** Traversal stays within the configured index’s folder and resolves directory READMEs — `PlanInventoryValidator.cs:65,100–108,125–132`.
- **BROKEN:** Only rendered links must establish reachability — `PlanInventoryValidator.cs:100`; `DocumentLoader.cs:273–276`.
- **BROKEN:** Reference-style Markdown links must establish reachability — `PlanInventoryValidator.cs:100`; `DocumentLoader.cs:341–342`.
- **Holds:** The scaffold tells authors to list open plans — `DocsScaffolder.cs:612–616`.
- **Holds:** The dispatch pack is archived and linked from the inventory — `docs/plans/README.md:25`; `docs/archive/plans/2026-09-06-kyberdash-spine-tasks/README.md:2–5`.
- **Holds:** Rule reference and governance describe the new diagnostic — `docs/ci-pipelines/rule-reference.md:46`; `docs/docgraph/governance.md:47,54`.
- **BROKEN:** Current architecture must describe the actual harness ordering — `docs/dash/architecture.md:372`.
