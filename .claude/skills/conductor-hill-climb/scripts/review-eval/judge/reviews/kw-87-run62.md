**Request changes.** `KW-DOC-LIFECYCLE-001` can both miss unlisted plans and reject correctly listed ones. The Context Doctor rename is wired through the live UI, but the review also found broken evidence navigation and acceptance checks that can give misleading results.

## FAILURES

- **Major — `src/KyberWeave.Core/Docs/Validation/PlanInventoryValidator.cs:62`: The rule silently skips repositories that use the repository root as their docs root.** With `docs validate . --docs-root .`, `DocsLayout.cs:36` produces `./plans/README.md`, but `DocumentLoader.cs:270` stores `plans/README.md`. The exact lookup returns no diagnostic even when the inventory exists and an open plan is unlisted.
- **Major — `src/KyberWeave.Core/Docs/Validation/PlanInventoryValidator.cs:100`: Examples count as inventory entries.** `DocumentLoader.cs:273–286,341` matches link-shaped text anywhere in the raw Markdown. A link inside a fenced example or HTML comment marks a plan reachable even though a reader cannot follow it from the rendered inventory.
- **Major — `src/KyberWeave.Core/Docs/Validation/PlanInventoryValidator.cs:125`: Valid links can fail the gate.** A reference-style link is never extracted by `DocumentLoader.cs:341`. An inline link with a title is extracted with the title included in the path; a percent-encoded filename is compared without decoding. In each case, a reader can open the plan but `docs validate` reports it as unlisted.
- **Major — `dash/dash/src/pages/ContextDoctor.tsx:154`: Clicking a workspace finding’s turn evidence loses its owning run.** Live detectors emit links with a turn index and span ID but no execution ID, and put the run ID on the finding (`dash/kyber/analysis/findings.ts:421–459`). The landing page forwards neither the finding’s run ID nor its session ID. `App.tsx:1061,1083` opens `TurnDetail` without a run, so it requests `/api/kyber/run/undefined` and cannot resolve the evidence session.
- **Major — `dash/e2e/spine.spec.ts:79–80`: G4a rejects supported harness data.** It requires a Gemini button and forbids a Copilot CLI button. The shell renders populated canonical harnesses (`dash/dash/src/App.tsx:52–62`), and the refresh acceptance fixture explicitly populates `copilot-cli` (`dash/e2e/refresh-filters-world.ts:50–54`). ADR 0016 makes the Gemini label optional and keeps Copilot CLI distinct. A refreshed store can therefore fail the gate for behaving correctly.
- **Minor — `dash/dash/src/pages/ContextDoctor.tsx:106–123`: A failed findings query looks like a clean workspace.** `fetchJson` throws on a non-OK response, but after retries the page converts missing data to `[]` and renders “No findings detected” (`FindingList.tsx:361`). An unavailable diagnosis is not a negative diagnosis.
- **Minor — `dash/dash/src/pages/ContextDoctor.tsx:131`: The baseline selector does not affect the diagnosis.** Changing it updates the selected label, but neither the findings query nor the scorecard receives the baseline. Drilling into a run initializes a fresh baseline (`RunDetail.tsx:141`), contrary to ADR 0012’s scope and baseline preservation decision.
- **Minor — `dash/dash/src/App.tsx:692–698`: A failed pairing response hides the pending request.** If a user clicks Approve or Deny and the POST fails before reaching the server, the ID remains in `responded`. Polling can still return the request, but the filter keeps it hidden and the user cannot retry without reloading.

## SKIPPED STEPS

- **Minor — `dash/dash/src/App.test.tsx:234`: The test named “by default” sets the default explicitly.** It would still pass if `<App />` opened Usage. The browser gate does exercise the default; the unit test does not.
- **Minor — `dash/e2e/spine.spec.ts:54–55`: G2 checks the inspector wrapper, not the selected context item.** `TurnDetail.tsx:117` always puts a child in that wrapper. The assertion can pass even if clicking the band does not change the displayed block.
- **Minor — `dash/e2e/refresh-filters.spec.ts:27`: An existing bundle is treated as a current bundle.** When Playwright reuses a local server (`dash/playwright.config.ts:20`), its build command is skipped. The isolated refresh spec then serves any existing `dist`, so it can fail on old selectors or pass against an older implementation.

## UNVERIFIED CLAIMS

Read-only review: build, analyzer, test, documentation-gate and exact nine-diagnostic baseline results could not be verified; no logs were supplied.

## INCOMPLETE WORK

- **Minor — `docs/archive/plans/2026-09-06-kyberdash-spine-tasks/README.md:21`: The archive’s setup command still points to the removed directory.** The old Attention selectors are intentionally preserved as history. The source path in the copy command now fails on this checkout; label the setup as historical rather than presenting it as a runnable recipe.
- **Minor — `docs/dash/architecture.md:372`: The updated architecture says Context Doctor ranks harnesses by pressure and cache invalidation.** The page passes rollups through in their existing order (`ContextDoctor.tsx:112–121,159–163`); the store orders rollups by harness ID (`dash/kyber/canon/store.ts:1772`). The findings are ranked, not the harnesses.

## VIOLATIONS

- **Minor — `src/KyberWeave.Cli/Commands/Docs/DocsValidateCommand.cs:1–2`: `System.Threading` follows a project import**, contrary to the C# standard’s System-first ordering.

## CHECKED

`App` and `ContextDoctor` below refer to `dash/dash/src/App.tsx` and `dash/dash/src/pages/ContextDoctor.tsx`. `Validator` is `src/KyberWeave.Core/Docs/Validation/PlanInventoryValidator.cs`; `Pack` is `docs/archive/plans/2026-09-06-kyberdash-spine-tasks/`.

| Case | Result and source |
|---|---|
| When the root README describes the diagnostic spine, it names Context Doctor. | `holds` — `README.md:204` |
| When the shell imports the landing page, it resolves to the renamed export. | `holds` — `App:29`; `ContextDoctor:79` |
| When navigation uses the root key, the location type and tab registry accept the same value. | `holds` — `App:75,548` |
| When production mounts `<App />`, it starts on Context Doctor; explicit Compare still starts on Compare. | `holds` — `dash/dash/src/main.tsx:43`; `App:641–645` |
| When a diagnostic callback opens a location, it activates the Context Doctor section. | `holds` — `App:769–774` |
| When a user clicks the Context Doctor header tab, it returns to the root. | `holds` — `App:805–809` |
| When a user clicks All Harnesses, it resets the provider and returns to the root. | `holds` — `App:886–891` |
| When a user selects Context Doctor in the rail, it returns to the root and closes the drawer. | `holds` — `App:937–948` |
| When the diagnostic section renders, the shell title and landing component use the new name. | `holds` — `App:1040–1057` |
| When a user selects the root crumb from a harness, it returns to Context Doctor. | `holds` — `App:1066` |
| When a user selects it from a run or execution, it returns to Context Doctor. | `holds` — `App:1075` |
| When a user selects it from a turn, it returns to Context Doctor. | `holds` — `App:1086` |
| When a finding detail renders an actionable root crumb, it returns to Context Doctor. | `holds` — `App:1096` |
| When a breadcrumb has a current level or a navigable ancestor, it renders the corresponding current marker or callback. | `holds` — `dash/dash/src/components/kyber/HierarchyBreadcrumb.tsx:46–55,142–159` |
| When a consumer types the landing-page props, it uses the renamed interface. | `holds` — `ContextDoctor:19,79–86` |
| When rollups contain no observed harness, the page falls back to run identities without inventing scores. | `holds` — `ContextDoctor:70–73,96–121` |
| When the landing page renders, it exposes the new page ID, heading and context-diagnostics copy. | `holds` — `ContextDoctor:127,136–140` |
| When workspace evidence names a turn, navigation opens the owning run and session. | `BROKEN` — `ContextDoctor:154`; `App:1061,1083` |
| When the findings request fails, the page distinguishes the failure from no findings. | `BROKEN` — `ContextDoctor:106–123,145–152` |
| When a baseline is selected, the scorecard applies it and the drill-down preserves it. | `BROKEN` — `ContextDoctor:131,159–163`; `dash/dash/src/pages/RunDetail.tsx:141` |
| When a pairing response fails, the pending request remains actionable. | `BROKEN` — `App:692–698` |
| When readers consult the spine ADR, its topology and component name match the rename. | `holds` — `docs/adr/0012-progressive-disclosure-6-level-diagnostic-spine.md:26–27,53` |
| When readers consult the refresh ADR and ADR index, both use the current name. | `holds` — `docs/adr/0016-kyberdash-harness-source-refresh.md:18`; `docs/adr/README.md:32` |
| When readers consult the catalog or dashboard overview, both name the current landing page. | `holds` — `docs/catalog.md:26`; `docs/dash/README.md:46` |
| When readers use the architecture’s hierarchy, navigation and component lists, those names match the UI. | `holds` — `docs/dash/architecture.md:340,348–355,364,483,491` |
| When readers use the architecture to predict harness order, the documented ranking matches the matrix. | `BROKEN` — `docs/dash/architecture.md:372`; `ContextDoctor:113–121` |
| When readers follow the web runbook, its header, rail and landing names match the UI. | `holds` — `docs/dash/runbook.md:340–345` |
| When the pack README is archived, it has archival metadata and links back to its parent. | `holds` — `Pack/README.md:2–7,14` |
| When each task is archived, it has an `archive/` ID and `archived` status. | `holds` — `Pack/T1-decision-id-sweep.md:2–5`, `T2-formatter-sentinel.md:2–5`, `T3-fabricated-harnesses.md:2–5`, `T4-empty-chart-guard.md:2–5`, `T5-mono-numerals.md:2–5`, `T6-left-edge-artifact.md:2–5`, `T7-q9-token-counts.md:2–5`, `T8-walking-skeleton.md:2–5` |
| When readers inspect the archived gate, it retains the original selectors. | `holds` — `Pack/spine.spec.ts:19,42` |
| When readers follow the moved pack’s setup command, its source path exists. | `BROKEN` — `Pack/README.md:21` |
| When readers follow the parent plan’s four changed references, they reach the relocated pack. | `holds` — `docs/archive/plans/2026-09-06-kyberdash-spine.md:55,140,334,346` |
| When readers open the plan inventory, it states the reachability requirement and links the archived pack on the spine row. | `holds` — `docs/plans/README.md:14,25` |
| When readers look up the new rule, the reference and governance pages describe its severity and scope. | `holds` — `docs/ci-pipelines/rule-reference.md:8,40–46`; `docs/docgraph/governance.md:8–12,47–61` |
| When `docs init` scaffolds a plans index, it tells authors to link open plans. | `holds` — `src/KyberWeave.Core/Docs/Scaffolding/DocsScaffolder.cs:613–616` |
| When the registry derives or overrides `plan-index`, the validator consumes that named entry. | `holds` — `src/KyberWeave.Core/Configuration/ConfigRegConfig.cs:34,48,85–101`; `Validator:54–56` |
| When no inventory document is loaded, the lifecycle rule is silent. | `holds` — `Validator:62–63` |
| When the effective docs root is `.`, the generated index resolves to the loaded document. | `BROKEN` — `Validator:62`; `src/KyberWeave.Core/Configuration/DocsLayout.cs:36` |
| When a plain relative link points to a pack directory, traversal follows its README and task links. | `holds` — `Validator:98–109,125–132` |
| When a chain passes through a document outside the plans folder, it does not list the plan. | `holds` — `Validator:102–109,135–141` |
| When plan links form a cycle, traversal visits each document once. | `holds` — `Validator:94–109` |
| When a link appears only in a Markdown example or comment, it does not list the plan. | `BROKEN` — `Validator:100`; `src/KyberWeave.Core/Docs/Parsing/DocumentLoader.cs:273–286,341` |
| When a valid reference-style, titled or percent-encoded link points to a plan, it lists the plan. | `BROKEN` — `Validator:125`; `src/KyberWeave.Core/Docs/Parsing/DocumentLoader.cs:273–286,341`; `src/KyberWeave.Core/Docs/Graph/DocGraphProjection.cs:362–381` |
| When an in-folder plan is unreachable, the validator emits `KW-DOC-LIFECYCLE-001` with an actionable hint and the CLI exits nonzero. | `holds` — `Validator:68–79`; `src/KyberWeave.Cli/Commands/Docs/DocsValidateCommand.cs:27,45–46` |
| When reviewing the changed CLI file against the C# import standard, System imports come first. | `BROKEN` — `src/KyberWeave.Cli/Commands/Docs/DocsValidateCommand.cs:1–2` |
| When both live browser specs target the landing page and root breadcrumb, their selectors match the components. | `holds` — `dash/e2e/spine.spec.ts:14,57–58`; `dash/e2e/refresh-filters.spec.ts:77,126–127` |
| When the default unit test runs, it exercises `<App />` without supplying a page. | `BROKEN` — `dash/dash/src/App.test.tsx:230–234` |
| When G2 clicks a context band, it verifies the selected block’s content. | `BROKEN` — `dash/e2e/spine.spec.ts:54–55` |
| When G4a runs against a store with canonical Copilot CLI data, it accepts the corresponding tab. | `BROKEN` — `dash/e2e/spine.spec.ts:79–80` |
| When the refresh spec starts with a stale `dist`, it builds and serves the reviewed source. | `BROKEN` — `dash/e2e/refresh-filters.spec.ts:27–39`; `dash/playwright.config.ts:17–20` |
