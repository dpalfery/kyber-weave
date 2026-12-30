---
id: squad/skill-resource-dispositions
title: Skill-resource dispositions and policy-line ledger
doc-type: reference
status: current
component: KyberSquad
owner: dpalfery
last-reviewed: 2026-12-30
---

# Skill-resource dispositions and policy-line ledger

This reference is the content-preservation audit for the supplemental files that sit
beside the canonical `SKILL.md` files under `products/kyber-squad/skills/`. It exists so
that, for every one of those resources, a reader can answer three questions: what kind of
content it is, what happens to it, and — where it states a rule a host could reverse — where
that rule now lives. It is a governed `reference` document (D5) and it outlives the plan that
created it,
[`2026-09-28-skill-resource-dispositions.md`](../archive/plans/2026-09-28-skill-resource-dispositions.md).

**D2 — a skill's own directory is a durable home, except for a technology.** Review lenses,
`kw-spec` phase references, PR provider files and scripts, the setup inventory, and
`kw-setup-dev-environment/agents/openai.yaml` stay where they are, with a recorded reason: they
are procedure for a role or a tool, not how a technology is written. A **technology skill is
not a home** (owner decision, 2026-11-22): the per-technology skills `csharp-dev`, `dal-dev`,
`maui-dev`, `typescript-dev`, `rust-dev`, `python-dev`, `go-dev`, `github-devops` and
`csp-security` were deleted, and Squad no longer ships them. Every rule, framework-correctness
fact, security floor and procedure they held moved into the matching folder of the shipped
standards templates under `products/kyber-squad/standards/` — prohibitions to
`<tech>.rules.md`, commands and procedure to `<tech>.skills.md`, everything else to a `###`
section of `<tech>.standards.md` — which a worker receives through
`docs_get_coding_standard_for_technology`. A new technology gets a standards folder, never a
skill. The rows below marked `removed-with-skill` record where each deleted file's content went.

**Classification rule, in brief.** A line is **policy** — a stack, library, naming, layout, or
required-practice choice a host could reasonably reverse — when the matching
`standards/<tech>/<tech>.standards.md` template either already states it (`duplicate`, pointer added) or
lacks it (`migrated`, added to the template). A line is **technique** when it is a
framework-correctness fact, a security floor, or a how-to whose violation is a defect no
matter what the host prefers; in a technology skill it moved to the template with the policy,
and in any other skill it stays in the skill. A line that names a project fact or one
host's taste — a project name, a version, a wrapper class, an agent name, a tuning constant,
"do not add Scalar" — is `superseded`: removed from the skill and recorded here, never added
to a template (D4); so is a line that only restates a vendor's own documentation. Only the
technology-skill references may carry a `migrated`, `duplicate`, or `superseded`
ledger row; a policy-looking line found elsewhere is `retained` with a reason.

**Delivery.** `squad install` and `squad pack` render every file that some Markdown link chain,
starting at a skill's own `SKILL.md`, actually reaches — a file named only in a code span is
packaged into both archives but never rendered beside its principal. Every resource below
that still ships is `rendered` except `skills/kw-setup-dev-environment/agents/openai.yaml`, which is `packaged-only`
Codex skill-UI metadata that no instruction links to, and which stays that way by design (D6).
The four technology checklists (`go.md`, `rust.md`, `tauri.md`, `typescript.md`) are `rendered`
because `skills/code-review/SKILL.md` links them under Technology checklists.

**Records, not guidance.** Rows that cite a deleted technology skill's file are records of
wording that file held; the file no longer exists, and the rule lives where its row's
`Destination` says. The Policy-line ledger below quotes verbatim excerpts from the
resource files so that later edits can be checked against them (A5). A `migrated`,
`duplicate`, or `superseded` excerpt is a record of wording that is being removed or replaced,
not an instruction to follow — an agent resolving one of these skills should read the file as
it stands, not this ledger's quotations of what it used to say.

## Resource dispositions

| Resource | Content class | Disposition | Delivery | Destination | Verification |
|---|---|---|---|---|---|
| `skills/code-review-loop/code-review-loop.md` | procedure | removed-with-skill | — | `skills/kw-review-loop/SKILL.md` → The loop | Its procedure is now the one loop in the skill; the three-round limit and the Arbiter call were dropped by owner decision. |
| `skills/code-review/references/azure.md` | review-pointer | pointer-already-#126 | rendered | the declared `<azure-coding-standard>` | Pointer-only since #126 (finding 7); resolves the `<azure-coding-standard>` registry token where the host declares one. |
| `skills/code-review/references/configuration.md` | procedure | retain-in-place | rendered | — | The host's `review:` configuration keys, moved out of `SKILL.md` because the reviewer does not read them on a cycle. Split out of `SKILL.md` on 2026-11-13 so each review cycle reads only its own part. |
| `skills/code-review/references/csharp.md` | review-pointer | pointer-already-#126 | rendered | the declared `<csharp-coding-standard>` | Pointer-only since #126; resolves `<csharp-coding-standard>` where declared. |
| `skills/code-review/references/first-review.md` | procedure | retain-in-place | rendered | — | The council fan-out and the lens catalogue, read only in a first full review; the council's gate run names it on its `next:` line. Split out of `SKILL.md` on 2026-11-13 so each review cycle reads only its own part. |
| `skills/code-review/references/github-actions.md` | review-pointer | pointer-already-#126 | rendered | the declared `<github-actions-coding-standard>` | Pointer-only since #126; resolves `<github-actions-coding-standard>` where declared. |
| `skills/code-review/references/go.md` | review-pointer | pointer-already-#126 | rendered | the declared `<go-coding-standard>` | Pointer-only; names the `<go-coding-standard>` registry token and reports "no Go standard declared" when undeclared. Linked from `SKILL.md` under Technology checklists. |
| `skills/code-review/references/lenses/authz-tenancy.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria consumed directly by the code-review skill's parallel council; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/blast-radius-revertibility.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/correctness.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/dependency-supply-chain.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/di-composition.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/documentation-accuracy.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/duplicate-implementation.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/infra-workflow.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/intent-alignment.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/model-placement.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/performance.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/prior-art.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/security.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/static-analysis-triage.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/supportability.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/test-adequacy.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/lenses/test-infrastructure.md` | lens-criteria | retain-in-place | rendered | — | Review-lens criteria; not a host-reversible policy (D2). |
| `skills/code-review/references/pre-push.md` | procedure | retain-in-place | rendered | — | The pre-push self-review gate, read only when a person asks a session to review its own change. Split out of `SKILL.md` on 2026-11-13 so each review cycle reads only its own part. |
| `skills/code-review/references/pulumi.md` | review-pointer | pointer-already-#126 | rendered | the declared `<pulumi-coding-standard>` | Pointer-only since #126; resolves `<pulumi-coding-standard>` where declared. |
| `skills/code-review/references/python.md` | review-pointer | pointer-already-#126 | rendered | the declared `<python-coding-standard>` | Pointer-only since #126; resolves `<python-coding-standard>` where declared. |
| `skills/code-review/references/quick-review.md` | procedure | retain-in-place | rendered | — | The quick review, read alone when a person asks for one. Split out of `SKILL.md` on 2026-11-13 so each review cycle reads only its own part. |
| `skills/code-review/references/react.md` | review-pointer | pointer-already-#126 | rendered | the declared `<react-coding-standard>` | Pointer-only since #126; resolves `<react-coding-standard>` where declared. |
| `skills/code-review/references/rust.md` | review-pointer | pointer-already-#126 | rendered | the declared `<rust-coding-standard>` | Pointer-only; names the `<rust-coding-standard>` registry token and reports "no Rust standard declared" when undeclared. Linked from `SKILL.md` under Technology checklists. |
| `skills/code-review/references/sql.md` | review-pointer | pointer-already-#126 | rendered | the declared `<sql-server-coding-standard>` | Pointer-only since #126 (finding 7 verified this file directly); resolves `<sql-server-coding-standard>` where declared. |
| `skills/code-review/references/tauri.md` | review-pointer | pointer-already-#126 | rendered | the declared `<tauri-coding-standard>` | Pointer-only; names the `<tauri-coding-standard>` registry token and reports "no Tauri standard declared" when undeclared. Linked from `SKILL.md` under Technology checklists. |
| `skills/code-review/references/typescript.md` | review-pointer | pointer-already-#126 | rendered | the declared `<typescript-coding-standard>` | Pointer-only; names the `<typescript-coding-standard>` registry token (`docs/standards/typescript/typescript.standards.md`). Linked from `SKILL.md` under Technology checklists. |
| `skills/code-review/references/verifier-cycle.md` | procedure | retain-in-place | rendered | — | The review loop and what a verifier cycle re-checks, read in every cycle after the first; the gate run names it on its `next:` line. Split out of `SKILL.md` on 2026-11-13 so each review cycle reads only its own part. |
| `skills/kw-create-pull-request/assets/pull-request-description.md` | procedure | retain-in-place | rendered | — | The default pull request description template the skill fills when the host declares none. |
| `skills/kw-create-pull-request/providers/azure-devops.md` | provider-guidance | retain-in-place | rendered | — | Rewritten by the archived [provider-aware kw-create-pull-request plan](../archive/plans/2026-09-28-provider-aware-create-pull-request.md); provider facts are sourced and cited in this file (D2). |
| `skills/kw-create-pull-request/providers/github.md` | provider-guidance | retain-in-place | rendered | — | Rewritten by the archived provider-aware kw-create-pull-request plan; provider facts are sourced and cited in this file (D2). |
| `skills/kw-create-pull-request/scripts/github-create-pr.ps1` | script | retain-in-place | rendered | — | Rewritten by the archived provider-aware kw-create-pull-request plan when `create-pull-request-github`'s scripts were relinked here (D2). |
| `skills/kw-create-pull-request/scripts/github-create-pr.sh` | script | retain-in-place | rendered | — | Rewritten by the archived provider-aware kw-create-pull-request plan when `create-pull-request-github`'s scripts were relinked here (D2). |
| `skills/csharp-dev/SKILL.md` | procedure | removed-with-skill | — | none | Router table only; "What this folder covers" in csharp.skills.md rewritten to name standards headings. Clean Architecture row pointed to host AGENTS.md (host-specific, superseded). |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | mixed | removed-with-skill | — | `standards/csharp/csharp.standards.md` → Coding standards › Web API surface | DTO/TypedResults/ProblemDetails/OpenAPI/cancellation/route constraints already stated (duplicate); moved ProducesResponseType-match, thin controllers, ApiController/Route; code samples and Microsoft doc links superseded (vendor docs). |
| `skills/csharp-dev/references/azure-ai-rag.md` | mixed | removed-with-skill | — | `standards/csharp/csharp.standards.md` → Coding standards › Azure AI and retrieval | Moved portable decisions (index via options, hybrid search, batching, chunking, citations, de-dup, degrade, web credibility/rate limit, structured logging); secrets duplicate (Safety); SDK list, numeric tuning constants, agent/wrapper names superseded as host facts. |
| `skills/csharp-dev/references/bff-yarp.md` | mixed | removed-with-skill | — | `standards/csharp/csharp.standards.md` → Naming and layout › Backend-for-frontend | Added cookie+OIDC, auth-only controllers, routes in config, header/pipeline order, dev-only CSP relaxation; token/host/CORS/fallback/bypass rules already there (duplicate); project tree, sample JSON, ports, React/Pigment facts superseded as host-specific. |
| `skills/csharp-dev/references/build-commands.md` | procedure | removed-with-skill | — | `standards/csharp/csharp.skills.md` → Commands | build/watch/filtered-test commands moved; filtered-test rule and `dotnet build` already in Done checklist (duplicate); `dotnet run` and data-access pointer dropped as trivial/duplicate. |
| `skills/csharp-dev/references/file-upload.md` | technique | removed-with-skill | — | `standards/csharp/csharp.standards.md` → Coding standards › File upload; `csharp.rules.md` → Security floors | Both-limits, extension+magic-byte gates, generated filename, anti-forgery, streaming moved; code samples and doc links superseded; client-filename ban also a rule. |
| `skills/csharp-dev/references/opentelemetry.md` | technique | removed-with-skill | — | `standards/csharp/csharp.standards.md` → Coding standards › Observability; `csharp.skills.md` → Commands | One exporter, AddSource, semantic tags, no high-cardinality tags, sampling, Azure Monitor moved; no-spans checklist to skills; pinned package versions, endpoint code, default-sampler tutorial text superseded. |
| `skills/csp-security/SKILL.md` | policy | removed-with-skill | — | `standards/csharp/csharp.standards.md` → Security and data handling › Security headers and CSP, Authorization/rate limiting/input, Logging; Coding standards › HTTP pipeline; `csharp.rules.md` → Security floors | Headers/CSP/HSTS, authz, rate limiting, input, CORS, logging, pipeline order moved; ASVS L2 stated as template default host may change; secrets (duplicate, Safety; "env vars only" dropped as host choice vs Key Vault); host policy names, MCR/Pigment/dapper-sql/Auth Design refs superseded. |
| `skills/dal-dev/SKILL.md` | procedure | removed-with-skill | — | none | Sub-task routing table pointing at the three references; no rule in it, so nothing to move (superseded by the template folders themselves). |
| `skills/dal-dev/references/adonet-repository.md` | mixed | removed-with-skill | — | `standards/data-access-layer/data-access-layer.standards.md` → Coding standards (Commands and parameters, Transactions, Failure handling); `data-access-layer.rules.md` → Transactions | Moved: typed parameters with size, no AddWithValue, DBNull for absent values, const SQL, CancellationToken on every async call, late-open/early-release connection, null on not-found, same SqlTransaction on every command (also a rule), rollback-in-catch with `throw;`, log-and-rethrow with inner exception. Duplicate (already in Stack/Hard rules/Placement): no Dapper/EF, factory-only connections, connection-string sourcing, nested transactions, lifetimes, placement, no swallowed exceptions. Superseded: the full repository code sample (tutorial) and the `<Solution>` DI method name (host-specific). |
| `skills/dal-dev/references/migration-scripts.md` | mixed | removed-with-skill | — | `standards/data-access-layer/data-access-layer.standards.md` → Commands (Migrations) | Moved: `SystemMethods.CurrentUTCDateTime` for audit defaults, FluentMigrator `If...DoesNotExist` guards for re-runnable `Up()`, migration must match approved table definition then verify against the dacpac. Duplicate: ownership/divergence and conflict-resolution procedure (rules.md Approved schema), migrate/rollback commands (Done checklist), one-migration-per-change, never edit applied, non-nullable add, Down() is a host decision. Superseded: the versioning code sample and the Down() sample (tutorial; Down() mandate already ruled out). |
| `skills/dal-dev/references/schema-design.md` | mixed | removed-with-skill | — | none | Nothing new needed: every rule is already in `standards/sql-server/` (Schema and types, Queries, T-SQL authoring, Indexes, Delivery, Parameters always, Least privilege, and rules.md hardcoded-credentials / unreviewed-DDL / xp_cmdshell); the Microsoft Learn Prime Directive is in `sql-server.skills.md`; the data-layer boundary is in dal rules.md (Approved schema) and Placement. Superseded: the Learn reference-link list (vendor docs; the sql-server skills file already carries the links that matter). |
| `skills/github-devops/SKILL.md` | procedure | removed-with-skill | — | none | Pure router table to six references; the five MSBuild rows (build performance, incremental build, Directory.Build organization, modernization, anti-patterns) are moved to `standards/csharp/` by the csharp move; the CI Build Diagnostics row is covered by the github-actions move below; the "read only the relevant reference" rule is skill-loading mechanics, superseded. |
| `skills/github-devops/references/build-performance.md` | mixed | removed-with-skill | — | `standards/csharp/csharp.standards.md` → Commands › Build speed; `csharp.skills.md` → Commands | -m by runner vCPUs, no-restore/no-build, NuGet cache, NodeReuse, analyzers moved; perf-summary/binlog commands to skills; MSBuild Server and filtered-test caveat (duplicate, Done checklist) dropped; ConcurrentGarbageCollection snippet dropped as wrong/irrelevant. |
| `skills/github-devops/references/ci-build-diagnostics.md` | mixed | removed-with-skill | — | `standards/github-actions/github-actions.standards.md` → Commands "Build diagnostics"; `standards/github-actions/github-actions.skills.md` → "Diagnosing a failed .NET build in CI" | Capture (`/bl:{}`, pwsh escape, old-SDK name), upload-on-failure, keep-on-clean and no default `-v:diagnostic` are standards; binlog MCP/replay commands, isolation build and the failure-pattern table are skills; the reference links and the source frontmatter were superseded (vendor docs). Pinning/least-privilege already in devops, not restated. |
| `skills/github-devops/references/directory-build-organization.md` | mixed | removed-with-skill | — | `standards/csharp/csharp.standards.md` → Naming and layout › Build files | Root props baseline, chaining, props vs targets, CPM, VersionOverride moved; TreatWarningsAsErrors/AnalysisMode already stated (duplicate, Commands); pinned versions, net8 and package list superseded. |
| `skills/github-devops/references/incremental-build.md` | technique | removed-with-skill | — | `standards/csharp/csharp.standards.md` → Coding standards › MSBuild correctness; `csharp.skills.md` → Commands | Inputs/Outputs, stamp files, obj/ output, determinism, UpToDateCheck moved; diagnostic log commands to skills; batching tutorial and sample XML superseded (vendor docs). |
| `skills/github-devops/references/msbuild-anti-patterns.md` | technique | removed-with-skill | — | `standards/csharp/csharp.standards.md` → Coding standards › MSBuild correctness, Naming and layout › Build files; `csharp.rules.md` → Build files | Slashes, quoted conditions, built-in tasks, design-time guard, no source-tree writes, HintPath, cycles moved; samples superseded. |
| `skills/github-devops/references/msbuild-modernization.md` | technique | removed-with-skill | — | `standards/csharp/csharp.standards.md` → Naming and layout › Build files | SDK-style rules, packages.config, AssemblyInfo, multi-targeting moved; legacy sample and property-function tutorial superseded (vendor docs). |
| `skills/go-dev/SKILL.md` | procedure | removed-with-skill | — | `standards/go/go.skills.md` → What this folder covers | Routing table only; replaced by the rewritten folder-coverage list. Fetch-the-standard text superseded (docs tool does it). |
| `skills/go-dev/references/concurrency.md` | technique | removed-with-skill | — | `standards/go/go.standards.md` → Coding standards / Concurrency; `go.rules.md` | Goroutine exit, sender-closes, unbuffered default, mutex-or-confine, signal.NotifyContext were already stated (duplicate, kept in place). Added errgroup fan-out with SetLimit and the pre-1.22 loop-variable note, mutex-copy and atomic rules, select-default busy loop, bounded Shutdown and Windows SIGTERM caveat; bounded-shutdown and mutex-copy also in rules. Code samples reduced to prose. |
| `skills/go-dev/references/errors-and-context.md` | technique | removed-with-skill | — | `standards/go/go.standards.md` → Coding standards / Errors, Context; `go.rules.md` | %w wrapping, errors.Is/As, handle-once, ctx-first, Background/TODO, no stored ctx and defer cancel were already stated (duplicate). Added message format, sentinel/type/wrapped shape choice, panic meaning, timeout placement, ctx.Err in loops, context-values rule; never-compare-strings, no stored ctx and defer cancel repeated in rules as defect-level musts. |
| `skills/go-dev/references/gates-and-platforms.md` | procedure | removed-with-skill | — | `standards/go/go.standards.md` → Commands; `go.skills.md` → Running the gates; `go.rules.md` | Gate commands already in Done checklist (duplicate). Added gate list and suppression rule to Commands, race-detector cgo needs and LF line endings to Commands, run-order and cross-OS vet/build procedure to skills. Path and build-constraint rules were already in Cross-platform (duplicate). |
| `skills/go-dev/references/modules-and-cross-compilation.md` | technique | removed-with-skill | — | `standards/go/go.standards.md` → Naming and layout / Modules and dependencies, Cross-platform; `go.rules.md` | Package layout, go.sum committed, no local replace, cgo-off and -trimpath were already stated (duplicate). Added a Modules and dependencies subsection (directives, explicit versions, fork replace comment, vendor, govulncheck reachability), cross-build example, cgo cross-compiler note; prohibitions mirrored in rules. |
| `skills/kilo-review-loop/scripts/post_replies.py` | script | removed-with-skill | — | `skills/kw-review-loop/SKILL.md` → scripts/pr_threads.py | Rewritten as `pr_threads.py`, which also lists threads and waits for a review. |
| `skills/kw-review-loop/providers/azure-devops.md` | provider-guidance | retain-in-place | rendered | — | Provider-specific review-thread workflow; not a host-reversible policy (D2). |
| `skills/kw-review-loop/scripts/pr_threads.py` | script | retain-in-place | rendered | — | Lists, answers and waits on GitHub review threads; linked from its `SKILL.md` and delivered beside the principal in every harness. |
| `skills/kw-plan-and-execute/references/run-a-spec.md` | procedure | retain-in-place | rendered | — | How the lead agent delivers a finished spec; not a host-reversible policy (D2). |
| `skills/kw-spec/references/autonomy-decisions.md` | procedure | retain-in-place | rendered | — | Autonomous-mode decision rule and hard-block escalation marker; not a host-reversible policy (D2). |
| `skills/kw-spec/references/closeout-phase.md` | procedure | retain-in-place | rendered | — | Spec-closeout phase procedure; not a host-reversible policy (D2). |
| `skills/kw-spec/references/design-phase.md` | procedure | retain-in-place | rendered | — | Spec-design phase procedure; not a host-reversible policy (D2). |
| `skills/kw-spec/references/requirements-phase.md` | procedure | retain-in-place | rendered | — | Spec-requirements phase procedure; not a host-reversible policy (D2). |
| `skills/kw-spec/references/single-agent.md` | procedure | retain-in-place | rendered | — | How a lead agent with no conductor above it writes and approves a spec itself; not a host-reversible policy (D2). |
| `skills/kw-spec/references/spec-authoring.md` | procedure | retain-in-place | rendered | — | Spec start-or-resume procedure, including harness-neutral initialise-before-edit; not a host-reversible policy (D2). |
| `skills/kw-spec/references/tasks-phase.md` | procedure | retain-in-place | rendered | — | Spec-tasks phase procedure; not a host-reversible policy (D2). |
| `skills/maui-dev/SKILL.md` | procedure | removed-with-skill | — | none | Router table and "read only the relevant reference" instruction; superseded because the standards tool selects sections by topic, and the pointer to the declared standard is already how workers get it. |
| `skills/maui-dev/references/app-lifecycle.md` | mixed | removed-with-skill | — | `standards/maui/maui.standards.md` → Coding standards › App lifecycle; `maui.rules.md` → Correctness | Moved Window event roles, never block the UI thread (ANR), OnAppearing guard and cancel, persist incrementally rather than rely on Stopped, thin platform hooks; Android back-button caveat folded into Navigation (guard covers iOS); window-state table and Preferences sample superseded (Preferences use in a ViewModel conflicts with the existing Settings rule). |
| `skills/maui-dev/references/collectionview.md` | mixed | removed-with-skill | — | `standards/maui/maui.standards.md` → Coding standards › CollectionView; `maui.rules.md` → Correctness | Moved never-nest-in-ScrollView (added from framework knowledge, the skill only implied flat layouts), one-selection-path rule, RefreshView, threshold guard (and fixed the sample's bug that left the flag set), grouping, batching, EmptyView selector; x:DataType in templates was duplicate (already in MVVM, now extended); layout/selection-mode tables and SwipeView sample dropped as tutorial, SwipeView ancestor-binding kept as one binding bullet. |
| `skills/maui-dev/references/data-binding.md` | mixed | removed-with-skill | — | `standards/maui/maui.standards.md` → Coding standards › MVVM (data binding rules); `maui.rules.md` → Correctness | Moved x:DataType on root and templates, no x:DataType="x:Object", XC0022/XC0025 as errors, constructor-injected BindingContext, Mode, relative ancestor binding, main-thread dispatch for ObservableCollection, typed code bindings; CommunityToolkit source-generator pattern was duplicate (MVVM section already mandates [ObservableProperty]/[RelayCommand]); StringFormat/TargetNullValue samples and link list superseded as vendor-doc material. |
| `skills/maui-dev/references/dependency-injection.md` | mixed | removed-with-skill | — | `standards/maui/maui.standards.md` → Coding standards › Dependency injection and Testing › Testability; `maui.rules.md` → Correctness | Moved lifetime rules (singleton services, transient pages/VMs, no Scoped), no service locator, deferred container-dependent resources, `#else` fallback for platform registration, routed pages transient, minimal-container tests; constructor-injection and registration samples duplicate (existing DI section) and the host-flavoured motorcycle examples superseded. |
| `skills/maui-dev/references/environment-doctor.md` | procedure | removed-with-skill | — | `standards/maui/maui.skills.md` → Environment doctor | Condensed the 10 steps into 9 numbered command lines (maui-check, workload, SDK, Android/JDK, Xcode, clean per-TFM build, emulator, IDE reload, diagnostic log); dropped the quick-reference table and escalation prose as repeats, and the hard-coded JDK-17 claim kept only as the toolchain's stated expectation. |
| `skills/maui-dev/references/safe-area.md` | technique | removed-with-skill | — | `standards/maui/maui.standards.md` → Coding standards › Safe area (.NET 10) | Moved the .NET 10 default of SafeAreaEdges.None, the Shell.SafeAreaEdges fix, interactive-controls-inside rule, ScrollView/KeyboardOverlapBehavior, and the Android SetDecorFitsSystemWindows call; dropped the enum table, "what is safe area" and link list as vendor-doc restatement. |
| `skills/maui-dev/references/shell-navigation.md` | mixed | removed-with-skill | — | `standards/maui/maui.standards.md` → Coding standards › Navigation; `maui.rules.md` → Correctness | Moved ContentTemplate over Content, unique route registration, await GoToAsync, IQueryAttributable preferred, ShellNavigationQueryParameters, GetDeferral guard with CanCancel/Complete; Shell-only, INavigationService and route registration in AppShell were already stated (Navigation); route/GoToAsync syntax samples dropped as vendor docs. |
| `skills/maui-dev/references/theming.md` | mixed | removed-with-skill | — | `standards/maui/maui.standards.md` → Coding standards › Theming; `maui.rules.md` → Correctness | Moved semantic named colours, no hex in pages, AppThemeBinding with resources, DynamicResource for runtime-changing colours, UserAppTheme toggle persisted via settings service, ConfigChanges.UiMode, API 29 limit, implicit styles; XAML samples and link list dropped as tutorial. |
| `skills/pr-review-fix-comments/providers/azure-devops.md` | provider-guidance | removed-with-skill | — | `skills/kw-review-loop/SKILL.md` → providers/azure-devops.md | The tool map and thread status rules moved. |
| `skills/pr-review-fix-comments/providers/github.md` | provider-guidance | removed-with-skill | — | `skills/kw-review-loop/SKILL.md` → The loop | GitHub access now goes through `scripts/pr_threads.py`. |
| `skills/python-dev/SKILL.md` | procedure | removed-with-skill | — | `standards/python/python.skills.md` → What this folder covers | Routing table only; replaced by the rewritten folder-coverage list. The "fetch the standard first" text is the docs tool's own behavior, so it was dropped as superseded. |
| `skills/python-dev/references/fact-grounded-coding.md` | procedure | removed-with-skill | — | `standards/python/python.skills.md` → Gathering facts; `python.rules.md`; `python.standards.md` → Coding standards / Bug fixes | Evidence ladder and Pylance tool routing moved to skills (tool-agnostic, tools named as available); the common-trap prohibitions moved to rules; repro-first and fix-the-producer moved to a Bug fixes subsection. Example workflows and answer-shape prose were condensed into those. |
| `skills/python-dev/references/pylance-docs.md` | technique | removed-with-skill | — | `standards/python/python.skills.md` → Pylance documentation | Search-then-fetch workflow and "do not read referenced paths from disk" kept briefly; the generic "prefer official docs" lines were superseded as restatement. |
| `skills/python-dev/references/pylance-refactoring.md` | technique | removed-with-skill | — | `standards/python/python.skills.md` → Automated refactoring; `python.rules.md` | Refactoring names, modes, scope handling, buffer-versus-disk save caveat and no-op accounting moved to skills; "never reapply" and "named refactorings only" moved to rules. Tool-fact restatements and per-workflow examples were collapsed. |
| `skills/rust-dev/SKILL.md` | procedure | removed-with-skill | — | none | Router table and "read only the relevant reference" rule; nothing to move. |
| `skills/rust-dev/references/async-tokio.md` | technique | removed-with-skill | — | `standards/rust/rust.standards.md` → Naming and layout (Stack), Coding standards (Async); `rust.rules.md` → Errors and async | Moved: single runtime via `#[tokio::main]`/Builder, libraries never create one, no `full` features, tokio::fs/sleep replacements, scope std Mutex guard, tokio Mutex as smell, prefer mpsc/watch, lost detached-task errors, CancellationToken + select!, cancel-safety, graceful shutdown steps, JoinError handling, cfg(unix) SIGTERM and Windows ctrl_close; no-block and no-guard-across-await added as a rule. Duplicate: spawn_blocking, no std::thread::sleep, JoinHandle/JoinSet ownership, graceful shutdown on Ctrl+C/SIGTERM. Superseded: the full shutdown `main` code sample. |
| `skills/rust-dev/references/cross-compilation.md` | mixed | removed-with-skill | — | `standards/rust/rust.standards.md` → Naming and layout (Dependencies, Cross-platform); `rust.skills.md` → What this folder covers | Moved: pure-Rust crate preference, zigbuild/cross choice (use the one named, not both), musl static binary, `cargo tree -i openssl-sys --target all` check and `native-tls`, additive features (removal breaks other dependents), hand triples to devops; `rustup target add` + `cargo build --target` procedure to skills.md. Duplicate: rustls via features, SHA-pinned git rev with comment and why, commit Cargo.lock/--locked, cfg target-specific dependencies. Superseded: the reqwest and git-dependency TOML samples. |
| `skills/rust-dev/references/errors-and-boundaries.md` | technique | removed-with-skill | — | `standards/rust/rust.standards.md` → Coding standards (Errors); `rust.rules.md` → Errors and async | Moved: keep `#[source]`/`#[from]`, never flatten to String, convert at the boundary, lowercase message style, `pub` vs `pub(crate)`, borrowed inputs/owned outputs, `#[non_exhaustive]`, let-else restructuring; no-unwrap added as a rule. Duplicate: thiserror in libraries, anyhow with context in binaries, no anyhow in public API, no unwrap/expect with clippy deny and invariant-message exception. Superseded: ConfigError/main code sample; "accept dependencies as parameters" (already in Stack). |
| `skills/rust-dev/references/gates-and-platforms.md` | procedure | removed-with-skill | — | `standards/rust/rust.standards.md` → Commands (toolchain pin, Per platform) | Moved: `rust-toolchain.toml` pin and no `+nightly`, per-OS toolchain needs (Xcode CLT, build-essential, MSVC Build Tools), name unrun OS and uncompiled cfg branches in the digest. Duplicate: the fmt/clippy/build/test commands, `-D warnings`, item-scoped `#[allow]` with a reason, Path/PathBuf, cfg(unix) with Windows counterpart, never run the full suite (Done checklist, shared-rules). Superseded: the gate table (restates the Done checklist); "rustfmt normalizes line endings" (tool behaviour). |
| `skills/kw-setup-dev-environment/agents/openai.yaml` | metadata | retain-in-place | packaged-only | — | Codex skill-UI metadata (display name, default prompt, implicit-invocation policy); no instruction references it, so no closure reaches it (D2, D6). |
| `skills/kw-setup-dev-environment/references/inventory.md` | inventory | retain-in-place | rendered | — | Host bootstrap inventory reference; not a host-reversible policy (D2). |
| `skills/task-gate/references/rework.md` | procedure | retain-in-place | rendered | — | The failure loop a gate failure sends a worker round: what to fix, when to rework, when to stop. Kyber-authored procedure rather than host-reversible policy, and the single home the trim in slice 8 moved the copies to. |
| `skills/typescript-dev/SKILL.md` | procedure | removed-with-skill | — | none | Router table and "read only the relevant reference" rule; pointer to `docs_get_coding_standard_for_technology` is already the delivery mechanism, so nothing to move. |
| `skills/typescript-dev/references/data-access.md` | technique | removed-with-skill | — | `standards/typescript/typescript.standards.md` → Coding standards (Data access); `typescript.rules.md` → Security and data handling | Moved: empty-id early return for `IN ()`, placeholders from `?` only, parameter cap/chunking, keyset cursor, time window, `.all()` vs `.iterate()`, no `readFile` on unbounded files, wide columns by primary key, prepare outside loop, BEGIN/COMMIT/ROLLBACK, fixed-object identifier allow-list; bound-values/allow-list also added as a rule. Duplicate: no SELECT *, no N+1, bound reads, parameterized SQL, prepared once, streaming. Superseded: before/after SQLite code samples (`node:sqlite` driver-specific illustration). |
| `skills/typescript-dev/references/errors-and-async.md` | technique | removed-with-skill | — | `standards/typescript/typescript.standards.md` → Coding standards (Errors and async); `typescript.rules.md` → Errors and async | Moved: hidden-failure fallback is a disguised absent value, Node error-code guard and ENOENT rule, floating-promise lint rules kept on, allSettled reports rejections, shared-iterator concurrency cap, abort-signal wait loop, start/stop pairing, bounded shutdown, libraries return or throw; empty catch/floating promise added as a rule. Duplicate: Error subclasses with cause, instanceof branching, catch allowed actions, no floating promises, Promise.all, AbortSignal, process.exit only in entry. Superseded: IngestError/mapLimit/poll/shutdown code samples and the allowed-vs-not catch table (restates the bullets). |
| `skills/typescript-dev/references/esm-and-gates.md` | mixed | removed-with-skill | — | `standards/typescript/typescript.standards.md` → Naming and layout (Modules and packages, Cross-platform), Commands (Gates); `typescript.skills.md` → What this folder covers | Moved: moduleResolution specifier style, no `__dirname`, `import type`, one JSON import form, `engines.node` contract, dependencies vs devDependencies and lockfile via package manager, per-tsconfig typecheck, POSIX-only scripts, path.resolve comparison, LF checkouts, run every declared gate and name unrun OS; per-platform Node/toolchain procedure to skills.md. Duplicate: node: prefix, ESM, cross-platform path rules, suppression naming rule and the exact gate commands (Done checklist), never run the full suite (Done checklist and shared-rules). Superseded: the gate table (restates the Done checklist). |
| `skills/typescript-dev/references/types-and-absent-values.md` | technique | removed-with-skill | — | `standards/typescript/typescript.standards.md` → Coding standards (Types, Absent is not zero) | Moved: JSON.parse-as is not narrowing, validator/guard guidance, replace `!` with a named decision, extra compiler flags, Number.isFinite, sum/average-with-missing shape, `?? 0` accumulator seed exception, nullable column = `T \| null`, no COALESCE. Duplicate (already in Types/Absent): no any/!/as, unknown narrowing, discriminated unions with never exhaustiveness, no `?? 0`/`\|\| 0`, aggregates report excluded members. Superseded: the 30-line guard and `Pricing` code samples (tutorial). |

One hundred and two rows: 51 `removed-with-skill` (47 from the deleted technology skills, D2, and 4 from the
comment-fixing skills that `kw-review-loop` replaces), 11 `pointer-already-#126`, 40 `retain-in-place`.
Delivery: 50 `rendered`, 1 `packaged-only` (`openai.yaml`), and `—` for the 51 removed files, which no
longer ship.

## Policy-line ledger

Line numbers are as of base commit `611862e` prior to the policy migration. `Destination`
is `<technology> § <heading>`, or `<technology>.rules § <heading>` when the rule's home is that
technology's rules file; `—` where none applies. `Anchor` is set only where `Destination`
is set. `Reason` is required, and shown, only for `superseded` and `retained` rows.

This table covers every normative line — `use`, `never`, `always`, `must`, `do not`, `prefer`,
`avoid`, a required pattern or tool, or a checklist item — in the six policy-bearing
references (dal-dev's three and csharp-dev's `aspnetcore-webapi.md` / `bff-yarp.md` /
`azure-ai-rag.md`) and in the three policy-bearing maui-dev references. Ninety-nine rows: 36 `migrated`, 48
`duplicate`, 15 `superseded`, 0 `retained`.

| Source | Line | Excerpt | Disposition | Destination | Anchor | Reason |
|---|---|---|---|---|---|---|
| `skills/dal-dev/references/adonet-repository.md` | 11 | `Do not use EF Core` | duplicate | data-access-layer § Stack | `Dapper and Entity Framework are out of scope` | — |
| `skills/dal-dev/references/adonet-repository.md` | 18 | `Always inject` | duplicate | data-access-layer § Stack | `creates and opens connections. Never` | — |
| `skills/dal-dev/references/adonet-repository.md` | 59 | `Connection strings come from configuration` | duplicate | data-access-layer § Hard rules | `never a literal, never a committed file` | — |
| `skills/dal-dev/references/adonet-repository.md` | 103 | `Use a transaction for multi-statement work` | duplicate | data-access-layer § Hard rules | `Do not nest transactions` | — |
| `skills/dal-dev/references/adonet-repository.md` | 113 | `factory Singleton` | duplicate | data-access-layer § Hard rules | `Register the factory as Singleton and repositories as Scoped` | — |
| `skills/dal-dev/references/adonet-repository.md` | 60 | `Never a literal, never a committed file` | duplicate | data-access-layer § Hard rules | `never a literal, never a committed file` | — |
| `skills/dal-dev/references/adonet-repository.md` | 74 | `or other multi-statement batch, keep the SQL in a constant` | duplicate | data-access-layer § Hard rules | `String concatenation into SQL is an injection` | — |
| `skills/dal-dev/references/adonet-repository.md` | 75 | `value as a typed parameter. Do not interpolate` | duplicate | data-access-layer § Hard rules | `String concatenation into SQL is an injection` | — |
| `skills/dal-dev/references/adonet-repository.md` | 104 | `paired with a data change. Do not nest transactions` | duplicate | data-access-layer § Hard rules | `Do not nest transactions` | — |
| `skills/dal-dev/references/adonet-repository.md` | 116 | `On failure, log with structured properties` | duplicate | data-access-layer § Failure handling | `Do not swallow database exceptions` | — |
| `skills/dal-dev/references/schema-design.md` | 10 | `Before asserting a best practice, version-specific behavior, or syntax, verify against Microsoft Learn` | superseded | — | | The Microsoft Learn verification workflow moved to `sql-server.skills.md` § Ground every recommendation in Microsoft Learn; skills have no test-checked destination form. |
| `skills/dal-dev/references/schema-design.md` | 16 | `build T-SQL by concatenating unvalidated input. Use parameterized commands and` | migrated | data-access-layer § Hard rules | `String concatenation into SQL is an` | — |
| `skills/dal-dev/references/schema-design.md` | 17 | `Use SQLCLR or an external process instead` | migrated | sql-server.rules § Security and data handling | `Recommend SQLCLR or an external process instead` | — |
| `skills/dal-dev/references/schema-design.md` | 18 | `Apply **least privilege**: grant minimum permissions` | duplicate | sql-server § Least privilege | `get the permissions the application uses, and no more` | — |
| `skills/dal-dev/references/schema-design.md` | 19 | `Prefer **Microsoft Entra ID / Kerberos authentication**` | migrated | sql-server § Least privilege | `Prefer Microsoft Entra ID or Kerberos authentication over SQL authentication` | — |
| `skills/dal-dev/references/schema-design.md` | 20 | `Never hardcode credentials, connection strings, or secrets` | migrated | data-access-layer § Hard rules | `Connection strings and credentials come from configuration` | — |
| `skills/dal-dev/references/schema-design.md` | 26 | `Schema-qualify every object reference` | duplicate | sql-server § T-SQL authoring | `Schema-qualify every object reference` | — |
| `skills/dal-dev/references/schema-design.md` | 27 | `SET NOCOUNT ON;` | duplicate | sql-server § T-SQL authoring | `is the first statement in a stored-procedure body` | — |
| `skills/dal-dev/references/schema-design.md` | 28 | `in stored procedures, views, or table-valued functions. List columns explicitly.` | duplicate | sql-server § Queries | `couples the caller to column order and leaks whatever gets added later` | — |
| `skills/dal-dev/references/schema-design.md` | 29 | `Do not prefix user stored procedures with` | duplicate | sql-server § T-SQL authoring | `User procedures take a` | — |
| `skills/dal-dev/references/schema-design.md` | 30 | `SCOPE_IDENTITY()` | migrated | sql-server § T-SQL authoring | `Use SCOPE_IDENTITY() rather than @@IDENTITY` | — |
| `skills/dal-dev/references/schema-design.md` | 31 | `Make scripts **idempotent**: use` | duplicate | sql-server § T-SQL authoring | `so a script can run twice` | — |
| `skills/dal-dev/references/schema-design.md` | 33 | `Write **sargable predicates**: don't wrap functions around columns` | migrated | sql-server § Queries | `Write sargable predicates: do not wrap functions around columns in WHERE or JOIN` | — |
| `skills/dal-dev/references/schema-design.md` | 39 | `Denormalize only as a documented performance decision` | duplicate | sql-server § Schema and types | `documented performance decision` | — |
| `skills/dal-dev/references/schema-design.md` | 40 | `Choose the **narrowest correct data type**:` | duplicate | sql-server § Schema and types | `The narrowest correct type.` | — |
| `skills/dal-dev/references/schema-design.md` | 41 | `for Unicode text. Avoid deprecated` | migrated | sql-server § Schema and types | `Avoid the deprecated text, ntext, and image types` | — |
| `skills/dal-dev/references/schema-design.md` | 42 | `Every table must have a clustered index` | duplicate | sql-server § Schema and types | `Every table has a clustered index` | — |
| `skills/dal-dev/references/schema-design.md` | 43 | `Ideal clustered key: **narrow, unique, ever-increasing, immutable, non-nullable, fixed-width**` | duplicate | sql-server § Schema and types | `narrow, unique, ever-increasing, immutable, non-nullable, and fixed-width` | — |
| `skills/dal-dev/references/schema-design.md` | 44 | `as clustered key (16 bytes, not ever-increasing) unless sequentially generated` | duplicate | sql-server § Schema and types | `unless its values are generated sequentially` | — |
| `skills/dal-dev/references/schema-design.md` | 45 | `Enforce integrity with constraints` | duplicate | sql-server § Schema and types | `Integrity is enforced with constraints` | — |
| `skills/dal-dev/references/schema-design.md` | 51 | `Order multi-column index keys: equality/join columns first` | duplicate | sql-server § Indexes | `equality and join columns first` | — |
| `skills/dal-dev/references/schema-design.md` | 52 | `clause to cover queries with non-key columns. Don't include` | duplicate | sql-server § Indexes | `rather than widening the key, and never include` | — |
| `skills/dal-dev/references/schema-design.md` | 53 | `Before adding an index, check for overlapping indexes` | duplicate | sql-server § Indexes | `Check for an existing or overlapping index first` | — |
| `skills/dal-dev/references/schema-design.md` | 54 | `For large tables, build/rebuild with` | duplicate | sql-server § Indexes | `Build or rebuild large indexes` | — |
| `skills/dal-dev/references/schema-design.md` | 55 | `Avoid over-indexing — every index has write and storage cost` | migrated | sql-server § Indexes | `an index that is never used` | — |
| `skills/dal-dev/references/schema-design.md` | 61 | `Single source of truth` | duplicate | sql-server § Delivery | `source of truth is an SDK-style SQL database project` | — |
| `skills/dal-dev/references/schema-design.md` | 62 | `artifact. Run SQL code analysis during build` | duplicate | sql-server § Delivery | `with SQL code analysis on, so the rules above are checked by the build` | — |
| `skills/dal-dev/references/schema-design.md` | 64 | `Deployment is diff-based and idempotent` | duplicate | sql-server § Delivery | `Deploy with SqlPackage` | — |
| `skills/dal-dev/references/schema-design.md` | 65 | `Before production deployment, generate a change preview` | duplicate | sql-server § Delivery | `generate a preview with SqlPackage` | — |
| `skills/dal-dev/references/schema-design.md` | 66 | `Pass connection strings via secrets; prefer Entra/managed identity` | duplicate | sql-server § Delivery | `connect with a managed or Entra identity rather than a password` | — |
| `skills/dal-dev/references/schema-design.md` | 70 | `owns schema design end-to-end: table definitions, data types, constraints` | superseded | — | | The agent-boundary allocation named three agents the removal deleted; the section now names the architect for the design and the developer tier for the code (D4). |
| `skills/dal-dev/references/migration-scripts.md` | 18 | `fluentmigrator rollback` | migrated | data-access-layer § Completion | `only runs where the host has implemented` | — |
| `skills/dal-dev/references/migration-scripts.md` | 50 | `must be safe to re-run: check for existence before creating` | duplicate | sql-server § Migrations | `idempotent where the platform allows it` | — |
| `skills/dal-dev/references/migration-scripts.md` | 51 | `Every migration **must** implement` | superseded | data-access-layer § Migrations | `Down() is a host decision` | Superseded by D3: `data-access-layer` states that `Down()` is a host decision, and `sql` keeps its forward-only rule. |
| `skills/dal-dev/references/migration-scripts.md` | 52 | `must match exactly what FluentMigrator applies` | migrated | data-access-layer.rules § Approved schema | `confirm the approved schema: column names,` | — |
| `skills/dal-dev/references/migration-scripts.md` | 58 | `One migration per schema change` | migrated | data-access-layer § Migrations | `One migration per schema change` | — |
| `skills/dal-dev/references/migration-scripts.md` | 59 | `Never modify an already-applied migration` | migrated | data-access-layer § Migrations | `Never edit an applied migration; add a new one instead` | — |
| `skills/dal-dev/references/migration-scripts.md` | 61 | `For non-nullable column additions to existing tables` | migrated | data-access-layer § Migrations | `add a default first, then remove the default in a separate migration` | — |
| `skills/dal-dev/references/migration-scripts.md` | 60 | `for audit timestamp columns, not hardcoded values` | migrated | data-access-layer § Migrations | `for audit timestamp columns, never a` | — |
| `skills/dal-dev/references/migration-scripts.md` | 62 | `Schema-qualify all table references` | duplicate | sql-server § T-SQL authoring | `Schema-qualify every object reference` | — |
| `skills/dal-dev/references/migration-scripts.md` | 63 | `verify with the SQL database project dacpac that schema state matches expectations` | migrated | data-access-layer § Migrations | `After applying a migration, verify the result against the schema project's` | — |
| `skills/dal-dev/references/migration-scripts.md` | 71 | `Do not apply the migration` | migrated | data-access-layer.rules § Approved schema | `A script that would diverge from it is not` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 11 | `for request/response DTOs. The compiler generates` | duplicate | csharp § Types | `Request and response DTOs are` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 33 | `produces strongly-typed return values that are reflected in the OpenAPI schema` | duplicate | csharp § Stack | `TypedResults` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 54 | `Reject invalid input with structured` | duplicate | csharp § Errors | `not a bare string` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 87 | `Do not add Scalar as a second UI` | superseded | — | | One host's taste, not portable policy (D4). |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 118 | `with required properties non-nullable` | duplicate | csharp § Types | `Request and response DTOs are` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 119 | `never return domain entities directly` | duplicate | csharp § Stack | `never return a domain entity or persistence row from an action` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 120 | `returning a collection handle the empty-list case` | migrated | csharp § HTTP pipeline | `A collection endpoint returns 200 with an empty array, not 404` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 121 | `attributes match the actual` | migrated | csharp § Web API surface | `attributes match the` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 122 | `Cancellation token accepted and forwarded to service/repository calls` | duplicate | csharp § Async | `including controller actions — and pass it through` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 123 | `No business logic in controller — delegate to Application service` | migrated | csharp § Web API surface | `hold no business logic: they map the request` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 124 | `accessed directly — use action method parameters instead` | migrated | csharp § HTTP pipeline | `Actions do not access HttpContext directly; use action method parameters` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 125 | `not bare strings` | duplicate | csharp § Errors | `not a bare string` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 144 | `Use route constraints` | migrated | csharp § HTTP pipeline | `Use route constraints to prevent wrong-type requests from reaching action logic` | — |
| `skills/csharp-dev/references/aspnetcore-webapi.md` | 150 | `Always accept and forward` | duplicate | csharp § Async | `including controller actions — and pass it through` | — |
| `skills/csharp-dev/references/bff-yarp.md` | 32 | `The browser never sees or stores access tokens` | migrated | csharp.rules § Security floors | `Never expose access tokens to the browser` | — |
| `skills/csharp-dev/references/bff-yarp.md` | 97 | `do not restate the exact scope URIs here, they evolve independently of this skill` | migrated | csharp § Authorization, rate limiting and input | `Policy names, scopes and roles come from the host's auth design` | — |
| `skills/csharp-dev/references/bff-yarp.md` | 98 | `Azure App Configuration + Key Vault process — never via environment variables` | duplicate | csharp § Safety | `Secrets come from User Secrets locally and Key Vault` | — |
| `skills/csharp-dev/references/bff-yarp.md` | 99 | `Server-side in encrypted cookies (never exposed to browser)` | migrated | csharp § Backend-for-frontend | `Keep access tokens server-side in encrypted cookies` | — |
| `skills/csharp-dev/references/bff-yarp.md` | 120 | `for React HMR` | migrated | csharp § Backend-for-frontend | `Development may relax the CSP for hot reload.` | — |
| `skills/csharp-dev/references/bff-yarp.md` | 121 | `Pigment CSS is CSP-compliant` | superseded | — | | One host's taste (CSS choice), not portable policy (D4). |
| `skills/csharp-dev/references/bff-yarp.md` | 124 | `headers against an allowlist to prevent injection attacks` | migrated | csharp § Backend-for-frontend | `Validate incoming Host headers against an allowlist to prevent header injection` | — |
| `skills/csharp-dev/references/bff-yarp.md` | 129 | `No wildcard origins` | migrated | csharp.rules § Security floors | `use a wildcard CORS origin` | — |
| `skills/csharp-dev/references/bff-yarp.md` | 133 | `Fallback route serves` | migrated | csharp § Backend-for-frontend | `The BFF serves a fallback route for client-side routing` | — |
| `skills/csharp-dev/references/bff-yarp.md` | 138 | `MotorcycleRag.WebUI.BFF.csproj` | superseded | — | | Host project fact (project file name), not portable policy (D4). |
| `skills/csharp-dev/references/bff-yarp.md` | 139 | `Yarp.ReverseProxy` | superseded | — | | Host project facts (package version, .NET version, lines 139-141), not portable policy (D4). |
| `skills/csharp-dev/references/bff-yarp.md` | 178 | `Bypass YARP for direct API calls from the BFF` | migrated | csharp § Backend-for-frontend | `Do not bypass YARP for direct API calls from the BFF` | — |
| `skills/csharp-dev/references/bff-yarp.md` | 182 | `Forward Bearer tokens via YARP transforms` | migrated | csharp § Backend-for-frontend | `Forward Bearer tokens via YARP transforms on every proxied request` | — |
| `skills/csharp-dev/references/azure-ai-rag.md` | 67 | `is the sole index reference — do not hardcode a host-specific name` | migrated | csharp § Azure AI and retrieval | `Name the search index through options, never a literal` | — |
| `skills/csharp-dev/references/azure-ai-rag.md` | 97 | `Create new Azure AI Search indexes without approval` | migrated | csharp § Azure AI and retrieval | `Do not create an index without` | — |
| `skills/csharp-dev/references/azure-ai-rag.md` | 25 | `Do not introduce Semantic Kernel` | superseded | — | | Host project fact (framework choice), not portable policy (D4). |
| `skills/csharp-dev/references/azure-ai-rag.md` | 38 | `QueryPlannerAgent` | superseded | — | | Host agent-class name, not portable policy (D4). |
| `skills/csharp-dev/references/azure-ai-rag.md` | 53 | `AzureOpenAIClientWrapper` | superseded | — | | Host wrapper-class name, not portable policy (D4). |
| `skills/csharp-dev/references/azure-ai-rag.md` | 54 | `AzureSearchClientWrapper` | superseded | — | | Host wrapper-class name, not portable policy (D4). |
| `skills/csharp-dev/references/azure-ai-rag.md` | 61 | `text-embedding-3-large` | superseded | — | | Host tuning constant (embedding model choice), not portable policy (D4). |
| `skills/csharp-dev/references/azure-ai-rag.md` | 69 | `HNSW (m=4, efConstruction=400, efSearch=500)` | superseded | — | | Host tuning constants, not portable policy (D4). |
| `skills/csharp-dev/references/azure-ai-rag.md` | 92 | `Microsoft.SemanticKernel` | superseded | — | | Host project fact (same rule as :25), not portable policy (D4). |
| `skills/csharp-dev/references/azure-ai-rag.md` | 93 | `Use direct Azure SDK calls outside the persistence wrapper layer` | superseded | — | | Host wrapper-layer names, not portable policy (D4). |
| `skills/csharp-dev/references/azure-ai-rag.md` | 94 | `Hardcode Azure endpoints, keys, or connection strings` | duplicate | csharp § Safety | `Secrets come from User Secrets locally and Key Vault` | — |
| `skills/maui-dev/references/data-binding.md` | 11 | `faster than reflection-based bindings` | duplicate | maui § MVVM | `to the ViewModel type so bindings compile` | — |
| `skills/maui-dev/references/data-binding.md` | 27 | `this re-enables reflection and defeats compile-time checking` | migrated | maui § MVVM | `on a child element re-enables reflection and defeats` | — |
| `skills/maui-dev/references/collectionview.md` | 25 | `enables compiled bindings and catches typos at build time` | duplicate | maui § MVVM | `to the ViewModel type so bindings compile` | — |
| `skills/maui-dev/references/collectionview.md` | 69 | `Do NOT use both` | migrated | maui § CollectionView | `never both (the action runs twice per tap)` | — |
| `skills/maui-dev/references/collectionview.md` | 147 | `fires multiple times while the user scrolls through the threshold band` | migrated | maui § CollectionView | `The command fires repeatedly while the user crosses the threshold band` | — |
| `skills/maui-dev/references/collectionview.md` | 199 | `Compiled bindings skip reflection per-cell` | duplicate | maui § MVVM | `to the ViewModel type so bindings compile` | — |
| `skills/maui-dev/references/dependency-injection.md` | 50 | `Never register a ViewModel as Singleton` | duplicate | maui § Dependency injection | `AddTransient<LoginViewModel>` | — |
| `skills/maui-dev/references/dependency-injection.md` | 112 | `to prevent null dependency injection on unexpected platforms` | migrated | maui § Dependency injection | `always ends in an` | — |
| `skills/maui-dev/references/dependency-injection.md` | 120 | `retains stale data between navigations` | duplicate | maui § Dependency injection | `AddTransient<LoginViewModel>` | — |

## On-demand skills withdrawn

Decided 2026-12-30: Squad ships no on-demand skill. Each one's guidance was copied into the standard template
that listed it; the skill itself is unchanged apart from its name and stays in this repository for its own use.
The local build diagnostics of `dotnet-build-diagnostics` are in the C# standard only, not in `github-actions`.
A host's existing standards files are not rewritten: `kyber-weave docs standards diff` shows the added text.

| Withdrawn skill | Guidance now in | Kept here as |
|---|---|---|
| `aws-cli-queries` | `standards/aws/aws.standards.md`: Commands, Read-only inspection | `docs/standards/skills/dp-aws-cli-queries` |
| `azure-resource-inspection` | `standards/azure/azure.standards.md`: Commands, Inspecting resources | `docs/standards/skills/dp-azure-resource-inspection` |
| `dotnet-build-diagnostics` | `standards/csharp/csharp.standards.md`: Commands, Build diagnostics; the CI-failure part is also in `github-actions` | `docs/standards/skills/dp-dotnet-build-diagnostics` |
| `go-gates` | `standards/go/go.standards.md`: Commands and Cross-platform | `docs/standards/skills/dp-go-gates` |
| `maui-environment-doctor` | `standards/maui/maui.standards.md`: Commands, Environment diagnosis; the licence limits also in `maui.rules.md` | `docs/standards/skills/dp-maui-environment-doctor` |
| `pylance-tooling` | `standards/python/python.standards.md`: Pylance tooling | `docs/standards/skills/dp-pylance-tooling` |
| `rust-cross-build` | `standards/rust/rust.standards.md`: Cross-platform, the cross-build procedure | `docs/standards/skills/dp-rust-cross-build` |
| `sql-server-reference` | `standards/sql-server/sql-server.standards.md`: Coding standards: Ground and inspect first, Hand-off, Reference pages | `docs/standards/skills/dp-sql-server-reference` |
| `tauri-v2-reference` | `standards/tauri/tauri.standards.md`: Commands, Official documentation | `docs/standards/skills/dp-tauri-v2-reference` |

## Open follow-ups

- The Policy-line ledger covers every normative line in the six policy-bearing references
  and the three policy-bearing maui-dev references — not a representative sample. T4a–c edited
  every source line a ledger row names; no policy line was left behind with two homes.
- T3 created two headings that did not exist previously: `data-access-layer § Migrations` and
  `csharp § Backend-for-frontend`. Every `migrated` row above that targets one of them names
  the exact anchor text T3 writes. `bff-yarp.md:99` restates `:32`'s rule and targets the same
  anchor, so it adds no new anchor for T3 to write.
- `dal-dev/references/schema-design.md:18`, `:19`, `:33`, and `:40` quote their bold
  `**...**` markers literally in the Excerpt or Anchor column, because the line's own markdown
  does not leave 12 contiguous backtick-free characters outside them; the excerpt is still a
  verbatim substring.
- Two lines read as normative but are pointer/deferral prose rather than a stated rule —
  `bff-yarp.md:97` (defers to the host's auth design) and `azure-ai-rag.md:67`/`:97`
  (config-driven index naming, no index created without approval). All three are `migrated`
  to the templates' matching lines (`csharp § Authorization, rate limiting and input` and
  `csharp § Azure AI and retrieval`), since D2 was reversed and the technology skills were
  deleted.
- Outside the eleven policy-bearing files, `collectionview.md:69`/`:147`,
  `data-binding.md:27`, and `dependency-injection.md:112` are the clearest remaining
  "never"/"always"/"do not" lines in the three policy-bearing maui-dev references; each is
  `migrated` to `maui § CollectionView`, `maui § MVVM` and `maui § Dependency injection`.
  The surrounding XML/table-driven technique in those three files (binding-syntax examples,
  the Performance Tips and Lifetime Rules tables) is descriptive how-to rather than a
  "never/always/must/do not" rule and is not separately ledgered.
- No row is `retained`: the one Microsoft Learn verification line (`schema-design.md:10`)
  lives only in `sql-server.skills.md`, so it is `superseded`.
