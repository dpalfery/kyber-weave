---
id: code-review/architecture
title: Review council architecture
doc-type: architecture
status: current
component: ReviewCouncil
source-root: src/KyberWeave.Application/Review
owner: dpalfery
last-reviewed: 2027-01-02
decided-by:
  - adr/0002-three-layer-review-council-verdict-engine
  - adr/0003-cross-file-duplication-and-prior-art-lenses
  - adr/0005-task-level-fast-review
  - adr/0053-kyber-arbiter-three-step-decision-gates
  - adr/0064-project-knowledge-lives-in-gates-and-standards-reached-through-tools
  - adr/0069-the-review-council-loops-until-approve-and-computes-its-verdict-from-seat-output
  - adr/0077-the-dispatching-session-seats-the-council-from-the-gate-runs-evidence
  - adr/0079-the-reviewer-starts-its-own-seats-where-sub-agents-can-dispatch
  - adr/0085-tasks-carry-a-difficulty-and-one-technology-and-a-hook-inserts-the-task-prompt
code-refs:
  - VerdictEngine
  - GateRunService
  - PathGlob
  - ReviewConfig
  - ReviewConfigParser
  - ReviewTaskGate
  - TaskGateSelectionService
  - GateCatalogueRenderer
  - ProjectRootDetection
  - ReviewBlockWriter
  - ReviewCatalogueCommand
  - SeatOutputParser
  - CitedLineCheck
  - ReviewEvidence
  - FixPacketWriter
sections:
  "#":
    keywords:
      - specialist lenses
      - parallel lenses
  council-gates:
    code-refs:
      - CouncilGateSelection
      - ReviewGatesPaths
---

# Review council architecture

Code review here is not one agent reading a diff. It is three layers with different failure
modes, deliberately kept apart:

| Layer | What it is | Who decides | Fails by |
|---|---|---|---|
| **Gates** | Repeatable commands — build, tests, coverage, analyzers | Nobody. They measure. | Not being run |
| **Council** | Specialist lenses reading the diff in parallel | A model, per lens, within its remit | Being confidently wrong |
| **Verdict** | Fixed rules over findings and gate results | Unit-tested code, no model | Being mis-specified |

The separation is the design. The judgement in a review is the council's; **the gate that
judgement passes through is not a model**. A verdict produced by the same model that produced
the findings cannot be audited, cannot be regression-tested, and can legitimately differ
between two runs over one diff. So the last step is arithmetic instead.

## The whole system

```mermaid
flowchart TD
    Cfg["review: section of .kyber-weave/kyber-weave.yml<br/>gates · coverage · policy · suppressions"]
    Gate["developer exit gate — task-gate skill<br/>review.task-gates · kyber-weave review gates --agent<br/>fix, then verify · deterministic, no model"]
    Caller["conductor"] --> Worker["dev worker"]
    Worker --> Gate
    Gate -->|"TASK_GATE: PASS · NONE_DECLARED · NONE_APPLICABLE"| TaskDone["task done to standard"]
    Gate -->|"FAIL or line missing · reject to the same worker"| Worker
    Gate -->|"3 reworks per task-gate key · circuit-breaker"| Findings["per-objective findings collection"]
    TaskDone --> Join["run join<br/>every task has cleared its gate<br/>findings collection drained"]
    Findings --> Drain["collection drain"]
    Drain -->|"residual findings"| Architect["architect — solution and plan"]
    Architect --> Approval{"plan approval"}
    Approval -->|"granted"| Worker
    Approval -->|"denied · stop"| PlanDenied["stop and ask — Draft plan not executable"]
    Drain -->|"collection empty"| Join
    Join -->|"end of run · the council's first cycle"| Scope
    HumanAsk["human asks for a review"] --> Scope

    subgraph CR["code-reviewer — orchestrator and adjudicator"]
        Scope["1. Scope<br/>diff · technologies · stated intent · touched paths"]
    end

    Scope --> GR
    Scope --> DG
    Gates -->|"evidence.md · diff · gate results<br/>seats started by code-reviewer"| Council

    subgraph Gates["LAYER 1 — Deterministic gates (no model)"]
        direction LR
        GR["kyber-weave review gates"] --> G1["build"] & G2["tests + coverage"] & G3["analyzers · scanners"]
        DG["kyber-weave review duplicates"] --> G4["CodeGraph body clusters"]
    end

    subgraph Council["LAYER 2 — The council (parallel, auto-skipping)"]
        direction LR
        RL["review-lens ×14<br/>model-profile: general"]
        RT["review-triage ×3<br/>model-profile: fast"]
    end

    Council -->|"seat files · one per lens"| Confirm["3. Adversarial confirm<br/>one refuter per KW-REVIEW-046 candidate, in parallel"]
    Confirm --> Adjudicate
    Gates -->|"gates.json"| Adjudicate

    Adjudicate["4. Adjudication<br/>quote verified · duplicates reconciled<br/>every removal through --drop id=reason"] --> VE

    subgraph VE["LAYER 3 — Verdict engine (unit-tested code)"]
        direction LR
        Drop["Drop findings:<br/>no evidence · low confidence · suppressed"] --> Rules["Apply rules 1-4<br/>in fixed order"]
    end

    VE --> Out["APPROVE · REQUEST_CHANGES<br/>+ risk grade + KW-REVIEW-* diagnostics"]

    Out -->|"APPROVE"| RunComplete["run complete"]
    Out -->|"REQUEST_CHANGES"| ObjRemed["review loop — owning workers fix critical, major<br/>and failed blocking gates, then verifier re-review until APPROVE"]
    ObjRemed --> Worker
    ObjRemed -->|"5-cycle cap · no-progress stop"| ObjFailed["hard stop — open findings listed in the PR<br/>as pending human review · delivery continues"]
    Worker -->|"fix round done"| ObjReview["verifier cycle<br/>fix delta · --prior cycle folder"]
    ObjReview --> Scope

    Cfg -.-> Gates
    Cfg -.-> VE
```

The gates run first, and the council starts from what they recorded. The council's gate run
writes `evidence.md` into the cycle folder beside `gates.json`: the base, the head, the diff
(`review-diff.patch`), the changed files and every gate's result. Every seat starts from that
file, so no seat re-runs a gate or rediscovers the change. Three lenses consume gate output:
`test-adequacy` the coverage report, `static-analysis-triage` the analyzer output, and
`duplicate-implementation` the duplicates report.

**No seat for what a gate already proves.** `static-analysis-triage` is not seated when every
build, lint, format and type-check gate passed, and `duplicate-implementation` is not seated when
no duplicate cluster names a changed file; the reviewer records each with `--not-seated` and the
report cites the gate instead. `test-adequacy` is always seated for a change with code or tests:
whether the tests would catch the change breaking is a judgement no gate makes.

**The reviewer starts its own seats.** The conductor (or `bug-crusher`) makes one review dispatch.
`code-reviewer` runs the gates, then starts every seat itself in one parallel batch, each with its
packet and the evidence path, and adjudicates and computes the verdict. A reviewer that holds a
tool to start agents never applies a lens itself; only one with none applies them itself and says
so. On a harness where a sub-agent cannot start sub-agents, the main session loads the
`kw-review-council` skill instead: the reviewer runs in hand-back mode and returns
`STATUS: COUNCIL_SEATS_NEEDED` with the `review seats` dispatch blocks, the main session starts them, each
seat writes its output to its own seat file, and the reviewer is re-invoked to adjudicate. The
render tells each harness which path it is on. The reasons are in
[ADR 0079](../adr/0079-the-reviewer-starts-its-own-seats-where-sub-agents-can-dispatch.md).

`review duplicates` is a second command rather than a declared gate entry because its input is
not a host command at all: it reads the repository's CodeGraph index and clusters symbols whose
normalized bodies are identical. Hosts still declare it under `review.gates` so its execution
is recorded like any other evidence, and it exits 0 whether or not it finds anything — what
"blocking" buys there is that it must have *run*.

## The parts, and where they live

| Part | Kind | Location |
|---|---|---|
| `task-gate` | Canonical skill — the developer exit gate, ahead of the council | `products/kyber-squad/skills/task-gate/SKILL.md` |
| `code-reviewer` | Canonical agent — orchestrates, adjudicates, holds the skeptic | `products/kyber-squad/agents/code-reviewer.md` |
| `review-lens` | Canonical agent — one judgement seat, spawned N times | `products/kyber-squad/agents/review-lens.md` |
| `review-triage` | Canonical agent — one triage seat, `fast` model profile | `products/kyber-squad/agents/review-triage.md` |
| `code-review` | Skill — the procedure, the lens catalogue, the report format | `products/kyber-squad/skills/code-review/SKILL.md` |
| Lens files | 17 reference files, one per concern | `products/kyber-squad/skills/code-review/references/lenses/` |
| Host review guidance | `REVIEW.md` at the repository root, bound as `<review-guidance>` in Config Reg. Recurring defect classes, a lens map, and the attestation format (see [Review guidance](#review-guidance)) | `REVIEW.md` |
| Technology checklists | 11 reference files, loaded as lens *modifiers*; each points at the host's `<technology>-coding-standard` and states no rule of its own | `products/kyber-squad/skills/code-review/references/` |
| `dp-code-reviewer` | Skill — modes and the re-review loop | `products/kyber-squad/skills/dp-code-reviewer/SKILL.md` |
| `kw-security-review` | Skill — invoked by the security lens, not duplicated | `products/kyber-squad/skills/kw-security-review/SKILL.md` |
| `GateRunService` | Runs declared gates, normalizes results | `src/KyberWeave.Application/Review/GateRunService.cs` |
| `DuplicateDetector` | Clusters symbols by normalized body, from the CodeGraph index | `src/KyberWeave.Application/Review/DuplicateDetectionService.cs` |
| `ICodeGraphSymbolEnumerator` | Optional CodeGraph port: every indexed symbol of one kind | `src/KyberWeave.Contracts/Repositories/ICodeGraphSymbolEnumerator.cs` |
| `VerdictEngine` | The rules. Pure — no clock, no filesystem, no process | `src/KyberWeave.Application/Review/VerdictEngine.cs` |
| `PathGlob` | Matches changed paths against reserved patterns | `src/KyberWeave.Kernel/Text/PathGlob.cs` |
| `ReviewConfig` | The `review:` host configuration | `src/KyberWeave.Domain/Configuration/ReviewConfig.cs` |

## Review guidance

A seat judges against rules the host owns, not against what the skill remembers about
failure. There are two sources, and neither copies the other.

- **Host guidance.** `REVIEW.md` at the repository root, bound as `<review-guidance>` in Config
  Reg. It holds the defect classes this repository has actually been caught on. Each rule is
  cited by id (`R2`–`R17`) or by section (`§N`, or the heading
  where a section has no number). A new rule needs the same class of finding in
  three or more reviews, across at least two PRs; otherwise it becomes an example bullet under an
  existing section. Section 15 is the seam rule: direct resource access outside an adapter, logic
  in `KyberWeave.Domain`, and a unit test that reaches a real resource are findings for the
  `correctness`, `di-composition`, `test-adequacy` and `test-infrastructure` seats. It is written
  guidance only; no build check or architecture test enforces it (decision D11,
  [ADR 0089](../adr/0089-every-behaviour-is-testable-through-a-seam.md)).
- **Technology checklists.** Eleven pointer checklists under
  `skills/code-review/references/`: C#, Python, React, SQL, Pulumi, Azure, GitHub Actions,
  TypeScript (Node), Rust, Tauri and Go. Each names the host's `<technology>-coding-standard`
  and states no rule of its own, so a host reverses a rule in its standard and the checklist
  follows. This repository declares Rust and Tauri standards at
  `docs/standards/rust/rust.standards.md` and `docs/standards/tauri/tauri.standards.md`. The shipped checklists keep the "no standard
  declared" fallback for host repositories that declare none, and invent no rules of their own.
  Tauri also loads the Rust checklist for `.rs` files and the
  React or TypeScript checklist for its WebView UI.

The lens map has two axes:

- **By lens**: each of the 17 catalogue lenses names the sections it takes. The three triage
  seats (`duplicate-implementation`, `static-analysis-triage`, `dependency-supply-chain`) take
  only the Ground rules and *What not to flag*, because they attribute tool output rather than
  judge code.
- **By technology present**: each checklist key lists the files that trigger it (for example
  `*.cs` selects `csharp`) and the sections it takes.

```mermaid
flowchart LR
    Host["REVIEW.md<br/>review-guidance"] --> Map["Lens map<br/>by lens · by technology present"]
    Map -->|"lens row + technology rows + Ground rules"| Seat["review-lens seat"]
    Map -->|"Ground rules + What not to flag"| Triage["review-triage seat"]
    Map -->|"same sections as the seat it refutes"| Refuter["refuter"]
    Seat -->|"guidance: ids · NO FINDINGS names sections"| Adj["code-reviewer adjudication"]
    Triage --> Adj
    Refuter --> Adj
    Adj -->|"guided seat, no attestation"| Gap["council-coverage gap in the report"]
    Adj -->|"findings, unchanged"| VE["VerdictEngine (no change)"]
```

Every council path receives this selection. Step 2 gives each seat its rows. The refuter (step 3)
gets the same sections as the seat it challenges. When a `code-reviewer` has no tool to start agents, it
applies each lens itself and uses the same selection, and the report says the council ran
in-process. The pre-push self-review gate, run when a person asks for it, walks the recurring defect
classes for the technologies present. If a host has no `REVIEW.md`, the reviewer reports that
rather than skipping guidance silently, and the portable checks in the skill still run.

**Attestation.** Each judgement finding carries `guidance:` with the REVIEW.md section ids it
derives from. A seat that finds nothing says so in its `NO FINDINGS` sentence and names the
sections it checked.

**Severity overrides.** A host grades a class of finding its own way in the `Severity overrides`
section of `REVIEW.md`: a table of `Id`, `Finding class`, `Severity` (`critical`, `major`, `minor` or
`nitpick`), `Applies to` (lens and technology names; empty for every seat) and `Why`. Precedence, as
seats and the reviewer read it: host override, then the lens's shipped severity guidance, then the
general definitions. An override changes the grade up or down. `SeverityOverrideRules`
(`src/KyberWeave.Application/Review/SeverityOverrideRules.cs`) is the one reader, and it fills `SeverityOverrides`
(`src/KyberWeave.Domain/Review/SeverityOverrides.cs`); an absent file or section is
no rows, and rows inside an HTML comment or a code fence are examples, not rows.

- **Delivery.** `review seats` writes into each packet only that seat's rows: unscoped rows, rows
  naming its lens, and rows naming a technology a changed file belongs to, by the globs in
  backticks in the `Technology map`'s `Files` column (a bare `*.cs` matches at any depth). A row
  naming a lens and a technology needs both. A technology with no glob there, or a change whose
  files git could not list, counts as present: an override that silently never reaches a seat is
  the worse error. This is the first code that reads the technology map; the lens map is still
  applied by the seat.
- **Citation.** A seat that applies a row grades the finding at the row's severity and writes
  `override: <id>` on it, a seat-schema key under the `KW-REVIEW-040` check.
- **Enforcement.** `review verdict` applies each cited row before the nitpick drop, so the
  overridden severity is the one every later step reads: the nitpick drop below fix level
  `nitpick`, the verdict rules, the `fix:`/`follow-up:` routing and the loop's fix counts. A
  finding the seat graded differently takes the row's severity. Each application is a
  `KW-REVIEW-057` line (`'<id>': severity set by host override SO-1 (minor → major; cited by the
  seat, which graded it differently).`), and `findings.json` records `override`, `overrideSource`
  (`seat` or `decision model`) and `seatSeverity` when it changed. A cited id that no row has is a
  `KW-REVIEW-057` warning and the seat's severity stands. With a decision model, each finding that
  cites no row is matched against the rows for its lens and file
  ([the decision model in the review commands](#the-decision-model-in-the-review-commands)).
- **Validation.** `docs validate` reports an unknown severity (`KW-REVIEW-058`), a duplicate id
  (`KW-REVIEW-059`), a lens or technology that does not exist (`KW-REVIEW-060`) and an empty finding
  class or a table without its `Finding class` and `Severity` columns (`KW-REVIEW-061`), all errors;
  at review time a bad row is left out, never a failure. `KW-REVIEW-062` is an advisory warning for
  a row that appears, by the wording of the shipped lens file, to lower a class that lens grades
  `critical`; the host owns that call.

**Coverage gap, not a verdict input.** When a seat was given guidance and returns no
attestation, `code-reviewer` records a council-coverage gap in the report and keeps that seat's
findings. The verdict engine reads no attestation and is unchanged. The attestation shows the
human reader what the seat claimed to check. It does not prove the seat applied the sections
correctly, so a claim that does not hold is a review problem, not an engine rule.

### Council hardening and contract verification

The review council enforces explicit contract verification disciplines across its lenses:
- **Cross-document and prompt-to-prompt contract parity (`documentation-accuracy`):** Verifies parity across modified markdown instructions, runbooks, and reference contracts. Invariants, schemas, and rejection rules must agree across modified documents, not only doc-vs-code.
- **Contract assertion rigor (`test-adequacy`, `R14`):** Flags bare single-word `Assert.Contains` checks that match common boilerplate, unguarded boolean `||` assertions where one branch matches unrelated text, and non-contiguous `foreach` loops over multi-line schemas; requires contiguous block assertions.
- **Operational lifecycle state-machine walks (`correctness`, `supportability`):** Walks the complete resource lifecycle from `create` → `execute` → `integrate` → `cleanup`/`remove`/`prune`, and verifies error paths including `conflict` and `rollback` for concurrency primitives, worktrees, locks, and temp-paths.
- **Literal prompt parsing (`correctness`, `R16`):** Prohibits charitable reading of agent prompt instructions; parses prompt directives literally as executed by language models, flagging any gate deadlock, self-contradiction, or missing recovery step.
- **Input-site table (`correctness`):** For every changed code file the seat writes "no input site" or one row per site where a value from outside the process is parsed, converted, or passed to a file or collection API, with what the code does today for each hostile input class (absent or null, a null element in a list, empty, wrong type, zero or negative, the largest value, characters the API rejects, repeated or contradictory markers). Every `THROWS` or `accepted wrong` cell is a finding. The seat closes with an `Input sites:` count, and a correctness seat that reported findings or `NO FINDINGS` without it draws `KW-REVIEW-047`, and a `SKIPPED` correctness seat is exempt.
- **Rule subjects and side-by-side statements (`documentation-accuracy`):** Who a rule applies to ("a seat", "every gate") is a claim checked at the call site that decides it, and each rule id or command the changed prose states is quoted side by side from every document that states it; a different subject, condition or flag list is a finding.
- **Hand-off of malformed inputs (`test-adequacy` to `correctness`):** Test-adequacy says what the code does today for each malformed input it names, and hands one it cannot show is refused to correctness as a `test-adequacy/out-of-scope` finding, rather than reporting only the missing test.
- **No reviewer hunt list:** The reviewer hands each seat its lens file and guidance sections, not a list of its own things to hunt for. A list of areas narrows a seat to those areas, and an area is not an input. Named focus files must each be accounted for by the seat.

## Why lenses are files, not agents

Seventeen concerns, but only **two** canonical agents carry them. The lens is a reference file;
the agent is the seat that reads it.

An agent per lens would multiply the canonical roster, clutter every harness's agent
picker, and produce near-identical descriptions that would collide under
`KW-AGENT-LINT-001` and `KW-SKILL-LINT-011`. As files, adding a lens is a Markdown file rather
than a deployment — which is exactly what adding `prior-art` cost.

The two seats exist because they do different work, not because one is cheaper:

```mermaid
flowchart LR
    subgraph J["review-lens — judgement · general"]
        direction TB
        J1["intent-alignment"]
        J2["correctness"]
        J3["security"]
        J4["authz-tenancy"]
        J5["di-composition"]
        J6["model-placement"]
        J7["test-adequacy"]
        J8["performance"]
        J9["blast-radius-revertibility"]
        J10["supportability"]
        J11["infra-workflow"]
        J12["prior-art"]
        J13["test-infrastructure"]
        J14["documentation-accuracy"]
    end

    subgraph T["review-triage — attribution · fast"]
        direction TB
        T1["static-analysis-triage"]
        T2["dependency-supply-chain"]
        T3["duplicate-implementation"]
    end

    Input1["Reads source code<br/>and forms a judgement"] --> J
    Input2["Reads a machine artifact<br/>and attributes it to the change"] --> T
```

A triage seat's input is something a tool already produced. Its job — deciding which of that
output *this change* is responsible for — is bounded and checkable, which is what makes it
safe to run on the `fast` model profile. Fourteen lenses are not that, and would produce worse
findings cheaply, which costs more than it saves.

`prior-art` and `duplicate-implementation` sit on opposite sides of that line while holding one
concern between them, and the split is by evidence rather than by topic. A body duplicated
verbatim is a fact a gate established, so attributing it is triage. A *type* that duplicates
another is a judgement about responsibility that needs both types read, so it is not.

**Every lens auto-skips.** Each lens file opens with an applicability predicate and returns
`SKIPPED: <reason>` when the diff holds nothing it owns. That is what makes seventeen lenses
affordable — and the skip is *recorded*, because a dimension that was deliberately skipped and
one that was quietly never looked at must not read the same in a report.

## The skeptic, as a schema

The reviewer's standing demand — *show me the logs or it didn't happen* — is enforced by data
shape rather than by tone. Every finding must carry:

```yaml
excerpt: |
  _client = new HttpClient();      # verbatim source — required
evidence: "src/Foo/Bar.cs:42"      # how the reporter knows — required
failure_scenario: "Socket exhaustion under load; no handler rotation."   # required
```

`VerdictEngine` drops any finding missing one of the three, under `KW-REVIEW-001`, and names
the lens that produced it — because a lens doing this repeatedly is the real defect. A finding
the engine would have to complete on the reporter's behalf is one the engine would be
inventing.

The same rule applies upward. Any claim that something was built, tested, or verified with no
corresponding entry in `gates.json` is itself a `critical` finding. The agent whose purpose is
refusing unverified claims is not permitted to make one.

## How a finding survives

Findings reach the verdict from **seat files**, not from a findings file the reviewer writes.
Each seat's output is saved unchanged as `<lens>.md` in the cycle's `seats` folder (a finding
the reviewer raises itself goes in `reviewer.md`), and `kyber-weave review verdict . --seats
<cycle>/seats --gates <cycle>/gates.json --out <cycle>/findings.json` parses them
(`SeatOutputParser`). The reviewer's only action on a finding is `--drop <id>=<reason>`: it
never edits a finding and never changes its severity, so every removal appears in the Dropped
list with its reason, and a bad `--drop` is refused (`KW-REVIEW-042`). Two checks run before
the policy below:

- **Lens coverage (`KW-REVIEW-041`).** Every catalogue lens needs a seat file, a
  `--not-seated <lens>=<reason>`, or coverage carried from the prior cycle through `--prior`;
  otherwise the command refuses to compute. An entry that cannot be a seat (a directory, a
  file named only `.md`, a dotfile, or a name that is not a lowercase lens id) is named under a
  `KW-REVIEW-041` warning and skipped, never parsed. A `--seats` path that is missing, a file, or a symlink loop is
  refused as "Seat folder not found" (`KW-REVIEW-023`); a seats folder that exists but cannot be
  listed is refused (`KW-REVIEW-040`). A file with a lowercase lens-id name that is not a catalogue lens
  (such as `prior-art-performance.md`) keeps its findings but covers no lens, and draws the same
  warning; `reviewer.md`, the reviewer's own seat, is exempt. An unreadable seat file is refused
  (`KW-REVIEW-040`), and so is one that declares `NO FINDINGS:` or `SKIPPED:` while a seat-schema
  key followed by a colon (`id:`, `severity:`, `file:` and the rest of the finding schema)
  appears anywhere else in it, in any letter case: in a list, a flow mapping, a fence, after
  prose or after a table's `|`. The check fails
  closed: such a file is never counted clean. Prose, a Markdown table, the closing lines and plain
  bullets with no such key are allowed.
- **Cited lines (`KW-REVIEW-043`, `CitedLineCheck`).** A finding whose cited line lies outside
  its file is moved to the one line that holds its excerpt, or dropped when no single line
  does. A line inside the file is never moved. A finding whose file is missing, outside the
  repository or unreadable is left as written and reported as unverified, one info line per file.

A seat file's `severity` must be one of the three names (`critical`, `major`, `minor`, in any
letter case) and its `confidence` a whole number from 1 to 10, or the seat is refused
(`KW-REVIEW-040`). A findings JSON file read through `--findings` or `--prior` is held to the same
values, checked on the raw JSON: a severity that is a number or not one of the names (matched in
any letter case, so `"MAJOR"` is accepted), or a confidence that is not a JSON whole number from 1
to 10 (a float such as `9.0` or `1e1`, or a numeric string such as `"9"`, is refused), refuses the
file (`KW-REVIEW-023`). So does a `null` element in any list the command binds, in a findings or
a gates document; a `null` inside a property the command does not know is tolerated. Two spellings
of one name in an object the verdict reads are refused too (`KW-REVIEW-023`), because the reader
would otherwise bind whichever came last: names match ignoring case, and a seat's
`failure_scenario` and the document's `failureScenario` count as one name. Objects inside
properties the command does not know are not walked.

A finding may also write `kind:` and `basis:`. The kind is exactly `defect`, `hardening` or
`plan-objection` (in any letter case), or the seat is refused (`KW-REVIEW-040`): a defect breaks a
stated acceptance criterion, a plan contract or base behaviour (any security, data-loss or
corruption risk is always a defect), hardening meets the request, the plan and base behaviour and
only makes the code sturdier, and a plan objection disagrees with an approved plan decision. The
basis is what the finding breaks, quoted: the acceptance criterion, the plan line or the base
behaviour. Both are optional, are recorded in `findings.json` under the same names for a finding
the verdict keeps, and a findings.json written before them still reads.

A findings or `NO FINDINGS` seat that wrote no `Discovery:` line, read files directly with no index lookup and no
`Index fallback:` line, wrote an `Index fallback:` value outside the three modes, or wrote two
different `Index fallback:` lines (the first is kept), draws a
warning (`KW-REVIEW-044`); a `SKIPPED` seat is exempt, and the warning is never a verdict input.
The `correctness` seat also closes with `Input sites: N traced, M files with none`, above its
`Discovery:` line, after a Markdown input-site table that the parser skips; a correctness seat that
reported findings or `NO FINDINGS` and wrote no readable `Input sites:` line draws a warning
(`KW-REVIEW-047`), never a verdict input; a `SKIPPED` correctness seat is exempt.
A seat file that repeats its `Discovery:` or `Input sites:` line, as a lens split across two spawns
does, is read as the sum of the lines; a malformed or overflowing line makes the count unreadable.

```mermaid
flowchart TD
    F["Finding reported by a lens"] --> E{"excerpt + evidence<br/>+ failure_scenario?"}
    E -->|"missing any"| D1["DROPPED · KW-REVIEW-001"]
    E -->|"complete"| C{"confidence ≥ min-confidence?"}
    C -->|"below floor"| D2["DROPPED · KW-REVIEW-002"]
    C -->|"at or above"| S{"active suppression?"}
    S -->|"suppressed"| D3["DROPPED · KW-REVIEW-003"]
    S -->|"none"| R{"refuted by the<br/>adversarial pass?"}
    R -->|"refuted"| D4["DROPPED — never downgraded"]
    R -->|"survives"| A["ACCEPTED · counts toward the verdict"]
```

Suppressions carry a **mandatory expiry date**. There is no "never" value: a permanent
suppression is how a review system quietly stops reviewing, the reason ageing out of memory
while the exemption stays. On the day after it lapses the finding returns on its own, and
`KW-REVIEW-004` says why.

### Adversarial confirmation and refutation guardrails

Step 3 sends every refutation candidate — the accepted `major` and `critical` findings the
verdict command lists under `KW-REVIEW-046` (`review verdict --candidates` lists them while other
seats still run) — to its own `review-lens` spawn, all of them in one parallel batch. Each spawn's
`REFUTE:` header names its finding and the body carries that finding's YAML; a refuter stopped by its
seat budget answers `SUPPORTED`, so an unfinished refutation never drops a finding. The reviewer
drops each refuted finding with `--drop <id>=refuted: <reason>` and computes the verdict once. A verifier cycle sends only the candidates no earlier cycle refuted.
However, to prevent adversarial refuters from invalidating verified standards through specious dismissals, the refutation pass enforces strict **refutation guardrails**:
- Refuters must adhere to Ground Rule 1: every finding stating a concrete failure scenario must be refuted with concrete proof of why that failure cannot occur, never an opinion or stylistic argument.
- Refuters cannot dismiss findings under 'repo-idiom' excuses or familiarity arguments.
- Refuters are strictly forbidden from dropping:
  1. Contract assertion rigor findings under `R14` (e.g., bare keyword substring checks, unguarded boolean `||` assertions matching unrelated text, or non-contiguous multi-line loops).
  2. Cross-document and prompt-to-prompt schema contradictions under `R16`.
  3. Missing operational lifecycle cleanup paths (unpruned worktree, orphaned temp-path, unreleased concurrency lock).

## How the verdict is computed

`VerdictEngine.Evaluate` is a pure function of (findings, gates, config, date, coverage). Same
inputs, same verdict, every time. The order is the contract:

```mermaid
flowchart TD
    Start["Accepted findings + gate results"] --> R1{"1 · A blocking gate failed?"}
    R1 -->|"yes"| RC["REQUEST_CHANGES · exit 1<br/>KW-REVIEW-005"]
    R1 -->|"no"| R2{"2 · Any critical finding?"}
    R2 -->|"yes"| RC2["REQUEST_CHANGES · exit 1<br/>KW-REVIEW-006"]
    R2 -->|"no"| R3{"3 · Majors ≥ major-count-blocks?"}
    R3 -->|"yes"| RC3["REQUEST_CHANGES · exit 1<br/>KW-REVIEW-007"]
    R3 -->|"no"| AP["APPROVE · exit 0"]
```

The properties of that order are load-bearing:

**Gate failures outrank findings.** A failing blocking gate forces `REQUEST_CHANGES` immediately;
clean code cannot pass with failed build, test, or analyzer evidence.

**A gate that time stopped is NOT RUN, not failed.** A gate whose outcome is `TimedOut` (its
own limit) or `DeadlinePassed` (the council deadline) reached no result. The engine reports it as
`KW-REVIEW-039`, a warning that what it checks is unverified; it never trips rule 1 and never
grades risk `HIGH`. A gate whose program never started still blocks, because approving past it
would read as a gate that ran and passed. That is the verdict's reading; the `review gates` exit code
treats a timed-out blocking gate as a failure unless the run passed `--deadline` (see
[Reaching a verdict in one pass](#reaching-a-verdict-in-one-pass)).

**Exit codes are binary.** `0` for `APPROVE` and `1` for `REQUEST_CHANGES`. Former rules
`KW-REVIEW-008`, `KW-REVIEW-009`, and `KW-REVIEW-011` are retired in place; review policy no longer
escalates to a separate human verdict or exit code `2`.

**Risk is graded from findings, never from diff size.** A twelve-line migration dropping a
column outranks a three-thousand-line regeneration of a generated client. A large clean diff stays `LOW`.

Coverage is reported (`KW-REVIEW-010`) and **never decisive**. A verdict driven by a coverage
number rewards padding that number — which is precisely the defect the `test-adequacy` lens
exists to catch.

## Permissions

The council's shape is enforced by the capability lattice, not requested by prose. See
[Kyber-Squad architecture](../kyber-squad/architecture.md) for how profiles lower onto each
harness.

| Role | Profile | read | search | write | execute | delegate |
|---|---|---|---|---|---|---|
| `code-reviewer` | `reviewer` | allow | allow | **ask** | **allow** | **allow** |
| `review-lens` | `read-only` | allow | allow | deny | deny | deny |
| `review-triage` | `read-only` | allow | allow | deny | deny | deny |

`process.execute` is what makes the gate real; before it, the blocking pre-merge gate the
skill declared was unexecutable, and the one agent whose job is refusing unverified claims was
structurally forced to make one. It is exercised through a single declared entry point,
`kyber-weave review gates`.

`filesystem.write` stops at `ask` rather than following execute to `allow`. The reviewer writes
one artifact — its findings — and on harnesses that cannot express `ask` the lattice safely
narrows it to `deny` and the findings come back in the response instead. `network.publish`
stays `deny`. **The role that judges a change never ships it.**

`delegate` on the reviewer is what lets it fan out the council; where a sub-agent cannot
dispatch, the `kw-review-council` skill starts its seats from the main session instead
([ADR 0079](../adr/0079-the-reviewer-starts-its-own-seats-where-sub-agents-can-dispatch.md)).
The grant is also what gives
`delegate: deny` on the other subagent profiles a meaning it previously lacked: delegation is a
per-role grant, not a property of being a subagent. The lens seats hold `deny`, so a council
seat cannot re-enter the council. They hold the `review-seat` profile: read-only plus one
write, their own seat file, which the `kw-review-council` path needs so their findings never pass
through the main session.

### Review evidence contract

Read-only council seats (`review-lens` and `review-triage`) have `process.execute: deny` and cannot execute `git diff`. Rather than granting git execution permissions across seventeen seats, the council's gate run (`ReviewEvidence`) writes `review-diff.patch`, the diff from the merge base to the files on disk, and `evidence.md` into the cycle folder, and prints `evidence: <path>`. Untracked files are not in the patch; `evidence.md` lists them as untracked, and a seat reads them whole. Each seat's packet names `evidence.md`, and seats read it and the diff via `view_file` (`filesystem.read: allow`) without executing git commands or mutating files. The files stay with the cycle folder until the run ends. This preserves the strict capability lattice, prevents `index.lock` contention, and avoids redundant diff subprocess invocations across parallel seats.

The evidence is written twice. `review seats` (`ReviewSeatsCommand`, seating in `CouncilSeating`) writes the diff and `evidence.md` with the gates marked as running, each changed file with its diff line range, and one packet per seat with the lens charter inside, so most seats start while the gates run ([ADR 0079](../adr/0079-the-reviewer-starts-its-own-seats-where-sub-agents-can-dispatch.md), decisions 6 to 9). Each packet also names the plan of the change under review: the changed Markdown file directly under the plan folder whose frontmatter declares `doc-type: plan`, found among the whole change's paths rather than the plan's status, because closeout marks a plan Completed before the review cycle runs. It says so when the change touches none or several, and the seat then classifies each finding's kind from the diff and the evidence; against one plan it classifies them against that plan's Request and Decisions. The council's gate run then replaces `evidence.md` in one rename with every gate's result, the coverage and the `review.coverage` floor, and writes `duplicates.json`. `test-adequacy`, `static-analysis-triage` and `duplicate-implementation` read a gate's output, so they are seated after the gate run, which prints the gate-proven skips.

## Configuration

Everything host-specific is one section of `.kyber-weave/kyber-weave.yml`:

```yaml
review:
  gates:
    - id: test
      run: [dotnet, test, -c, Release]     # argv, never a command line
      include: ["src/**/*.cs"]            # only changes touching these paths run this gate
      blocking: true
  coverage:
    file-line-percent: 85
  policy:
    strictness: balanced   # lenient | balanced | strict
    # major-count-blocks: 3               # optional; overrides the strictness preset
    # min-confidence: 7                    # optional; overrides the strictness preset
    fix-level: minor                       # critical | major | minor (default) | nitpick
    suppressions:
      - id: correctness/generated-nullable
        reason: Regenerated client, tracked separately.
        expires: 2026-11-18                # required
```

**Strictness.** `policy.strictness` selects a preset for the two numbers the verdict engine reads:
`lenient` (`min-confidence: 8`, `major-count-blocks: 5`), `balanced` (`7`, `3`, the default) or
`strict` (`5`, `1`, so one surviving major requests changes). An explicit `min-confidence` or
`major-count-blocks` in the same block overrides the preset. The code-review skill passes the
strictness to every lens so a strict host receives lower-confidence findings rather than having
them withheld at the source. Minor findings never block at any level, which keeps the
autonomous-gate rule that only critical and major findings gate a change.

**Fix level.** `policy.fix-level` decides what a fix round takes; each level includes the ones before it: `critical` (failed blocking gates and critical findings: data loss, a security hole, corruption, behaviour that breaks silently), `major` (also major findings: the change is wrong or fails under conditions a normal user reaches, a comment or document statement is wrong or misleading, or a file or type sits against the documented structure), `minor` (also minor findings: real but bounded, such as a narrow edge case, a missing test for a stated behaviour; the default) and `nitpick` (also nitpicks: purely stylistic points with no effect on how the application operates). The default is `minor`: quality first, speed second, so the loop runs until nothing at or above the level is left. Findings below the level are not fixed: the pull request lists them under pending human review, and a todo is created only when a person asks; a nitpick below the level is dropped and listed in the verdict report only. At `nitpick` the seats are told to raise nitpicks (`severity: nitpick`) and the decision model's nitpick step does not drop them. The fix level decides what is fixed, never what blocks: `strictness`, `major-count-blocks` and `min-confidence` decide that. The retired `minor-findings` key (never released) still reads: `follow-up` as `major`, `fix` as `minor`.

`run` is **argv, not a command line**, because `ProcessRunner` refuses a shell and refuses a
concatenated argument string. A host cannot express a pipeline or a redirect here — and neither
can anything that later edits this file, nor any value arriving from a diff, a finding, or a
lens prompt. That is the injection surface closed at the point the value is written.

### Task gates

`review.task-gates` is the developer exit gate's counterpart to `review.gates`: a map from an
agent slug to that agent's ordered gates, and `review.technology-gates` is the same map keyed by
the technology the task names, which is what the tiered developer roster uses. A change that is in no
plan names it with `--technology <name>`. `kyber-weave review
gates --agent <slug>` runs the first of those that resolves — the agent's own entry, then the task
technology's, then the entry of the technology agent the shipped map names, then the parent
technology's — against the files the agent changed. `--paths` repeats, and one value may list
several files separated by commas (`ReviewGatesPaths`); an empty value or empty comma segment is
refused (`KW-REVIEW-028`, exit `2`) before any gate starts. When `--paths` named files and no
task gate is admitted to run, the command fails with `KW-REVIEW-066` and exit `1`. Both gate
maps are optional; when no route declares a gate, `--agent` reports `KW-REVIEW-027`, naming
both keys, even if `--paths` was given. With `--task <id>` and no `--paths`, the
files and the test classes for `{tests}` come from the task in the plan in flight, or in this
checkout's plan that has moved into review, so a review rework re-runs the task's own gates and
resolves its technology; the report goes to the task's scratch folder, and each test gate prints a
short result (failing tests with their first error line) with the full output in a log beside it;
the plan is also read from another worktree of the repository when no plan here holds the task, so
a worker whose checkout does not hold the run's plan resolves the task the way `docs packet` does.
See the [command surface](../cli-command-surface.md).

The run's `TASK_GATE:` digest ends with `runs=<k>`, the number of task-gate runs for the task: each run with a
task id increments a counter file in the task's scratch folder (`.agent_scratchpad/<task>/task-gate-runs`) and the
digest and the RED line print it, so the third run prints `runs=3`. A run with no task id prints `runs=1`, and an
unreadable counter counts as zero and never fails the run.

```yaml
review:
  task-gates:
    csharp-dev:
      - id: format-whitespace
        include: ["**/*.cs", "**/*.csproj"]
        run: [dotnet, format, KyberWeave.sln, whitespace, --verify-no-changes, --include, "{changed}"]
        fix: [dotnet, format, KyberWeave.sln, whitespace, --include, "{changed}"]
      - id: dotnet-build
        include: ["**/*.cs", "**/*.csproj"]
        run: [dotnet, build, KyberWeave.sln, -c, Release, --artifacts-path, ".agent_scratchpad/{task}/artifacts"]
```

| Key | Required | Default | Meaning |
|---|---|---|---|
| `id` | yes | none | Lookup-name slug, unique within the agent |
| `include` | no | `[]`, which matches every changed file | Globs selecting the changed files the gate applies to |
| `os` | no | every platform | `windows` or `unix`; a gate on another platform is skipped (`KW-REVIEW-026`) |
| `run` | yes | none | The verifying command, argv |
| `fix` | no | none | The command `--fix` runs before `run`; when written it must not be empty |
| `blocking` | no | `true` | Whether a failure fails the run; `false` makes the gate [advisory](#advisory-task-gates) |
| `timeout` | no | `900` seconds | After this the runner kills the process tree; must be positive |
| `working-directory` | no | the repository root | Repository-relative directory the gate starts in; must exist and stay inside the root. A `run` or `fix` program written as a relative path, such as `./check.sh`, is found from here |
| `fail-on-output` | no | `false` | When `true`, the gate also fails if the command exits zero but writes anything other than whitespace to standard output; a non-zero exit fails as always. For tools that list problems and still exit zero, such as `gofmt -l` |

Both `run` and `fix` are argv for the same reason `review.gates` is. Three tokens expand, and only
in `TaskGateSelectionService`: `{changed}` must be an entire list element and becomes one argument per
changed file the gate's `include` matches; `{task}` is the `--task` slug and may sit inside an
argument; `{tests}` is the fully qualified test classes that cover the change, described under
[the tests a task gate runs](#the-tests-a-task-gate-runs). The program, the first element of
`run` or `fix`, is always a literal: a token there is refused, so a changed file or a task slug
can never choose what executes. A gate whose `include` matches no changed file is skipped, not
passed. The loader refuses an unknown or embedded token,
a token in the program, an empty list, an empty argument, a duplicate gate id, a non-slug agent
or gate id, and an unrecognised `os`, at the point the operator wrote it. At run time a changed
path that is absolute, leaves the repository, begins with `-`, or passes through a symbolic link
whose target lies outside the repository, and a `--task` that is not a slug, refuse the whole run
(`KW-REVIEW-028`) before any process starts.

A YAML anchor is the way to share a gate between entries: define it on the first and alias it
under the others. This repository's block below is still keyed by the retired agent slugs, which
the shipped technology map keeps resolvable for two minor releases, and
`kyber-weave review migrate-task-gates` rewrites it as `review.technology-gates`. Its gates are
anchored for:

- KyberDash C#: `dash-format-whitespace`, `dash-format-style`, `dash-build`, `dash-unit-application` and `dash-unit-domain`, anchored under the `csharp` entry after the KyberWeave gates and selected by the council's `dash-server-paths` include. A change under `dash/server` or `dash/server.tests` builds `dash/server/KyberDash.sln` and runs the Application and Domain test projects; the Data and Presentation test projects stay with the council's `dash-server-test` gate and CI, because they are the ones likely to need a database file or a test host. The KyberWeave gates' `include` is narrowed to `src/` and `tests/`, so a dash change selects no KyberWeave gate and a KyberWeave change selects no dash gate. The `csharp` entry also carries `test-policy` (`tests/KyberWeave.RepoPolicy.Tests`), so a C# task that edits configuration or a policy test runs the project that checks it.
- Developer tiers: `dev-easy`, `dev-medium` and `dev-hard` each hold an entry that aliases every gate of `review.technology-gates` once. The agent's own entry is read before any technology, so a task that names no technology (a `--paths` run with no plan task) would otherwise run no gate and report `NONE_DECLARED` for a change nobody checked; `include` still selects the gates a change needs, so a tier runs the same gates its task's technology would. `TaskGatesRepositoryConfigTests` fails when a technology gains a gate that a tier's entry lacks, so the union cannot go stale.
- .NET: `format-whitespace`, `format-style` and `dotnet-build`, anchored under the `csharp` entry (`csharp-dev` until the migration runs). `format-analyzers` was removed because `dotnet-build` immediately follows it and already runs all Roslyn analyzers under `AnalysisMode=all` with `TreatWarningsAsErrors=true` (D3), eliminating ~24s of redundant overhead per task completion with no loss of analyzer enforcement.
- TypeScript: `dash-typecheck` and `dash-lint`, anchored under the `react` entry (`react-dev`); `tray-ui-typecheck` is anchored there too.
- Tray Rust: `cargo-fmt` and `cargo-clippy`, anchored under the `tauri` entry (`tauri-dev`).
- SQL: `sql-format` (`sqlfluff lint`), declared under the `sql-server` entry (`sql-database-architect`). A migration or a schema file is frequently the one thing a build never touches, so a change to `*.sql` needs a gate of its own.
- Repository plumbing: `workflow-lint` (`actionlint`), `shellcheck` and `review-config` (`kyber-weave review catalogue .`), anchored under the `github-actions` entry (`github-devops`). `review-config` is aliased under `docs-dev` too, so a configuration change in either role selects it.

The three plumbing gates exist because `include` alone decides whether a gate is selected, and no
gate covered those file kinds: a task that edited only a workflow, a shell script or the review
configuration selected nothing and reported `NONE_APPLICABLE`, which a reader of a completion
digest cannot tell apart from a change that was checked and passed.

The `typescript` entry aliases the dash gates and the `rust` entry the cargo format and lint gates.
The retired testing agent ran the .NET format and build gates, the dash gates and the cargo format
and lint gates, because its tests spanned all three; a task whose files are all tests now runs the
gates of its own technology. The `go` and `python` entries declare no task gates, because this
repository has no Go or Python project for one to check. `cargo test` has no task gate: it runs in the council
only, because a whole-crate test run per task would fail on another worker's concurrent edit.

This repository's `docs-dev` task gates run `docs validate .` and `docs drift .` for
Markdown under `docs/`, including `docs/archive/`, and for the root `AGENTS.md`. Both
commands check the configured corpus, and the task report counts the gates that ran. A
configuration-only edit selects `review-config`. These paths are repository-local;
the shipped catalogue is configured separately by each host. Merge-ready validation runs at
closeout, after the active plan is archived.

The shipped Go format gate (`gofmt -l`, council and task) sets `fail-on-output: true`. `gofmt -l` exits 0
on every Go version even when it lists files, and `gofmt -d` exits 1 on a diff only from Go 1.26, so a
gate that judged the exit code alone could not fail on older toolchains; any listed file fails this one
on all of them.


#### RED mode

`review gates --agent <agent> --paths <files> --task <slug> --red` runs the agent's gates and judges them as a test-first
task's failing run instead of as a pass or fail; one worker writes the tests, runs this, implements, and runs the gates again
([ADR 0076](../adr/0076-test-first-is-one-worker-per-task.md)). The gates' output is classified by compiler diagnostic code, not
by anyone's prose: the run is RED when tests ran and at least one failed, or when every failing gate failed only on
missing-symbol errors (C# `CS0103`, `CS0117`, `CS0234`, `CS0246`, `CS1061`; TypeScript `TS2304`, `TS2305`, `TS2307`,
`TS2339`) in the files the task changed. A syntax or type error, a missing symbol in a file the task did not change, a
restore error, or tests that all pass reject it (`KW-REVIEW-052`). The accepted gates are reported as passed with the
reason, and `KW-REVIEW-051` carries the `RED_EVIDENCE:` summary; the report, not the line, is the proof.

**RED is not applicable when no selected gate runs tests.** A gate set with no test gate (a workflow or shell task's `github-actions` gates, the lint-and-typecheck gates of a React or TypeScript task, a docs task) cannot observe a failing test, so refusing it would block every such task. When none of the task's selected gates is a test gate and every gate exited 0, the run is accepted as `RED_EVIDENCE: not applicable — no selected gate runs tests; gates passed: <ids>` (`KW-REVIEW-051`). A task with any test gate still needs a failing test or a missing-symbol build, and a failing gate in a test-less set is judged as before. A compiler path printed relative to the gate's own folder (`npm run --prefix dash typecheck` prints `tests/foo.test.ts` for `dash/tests/foo.test.ts`) matches a changed file when the repository path ends with it on a path-segment boundary, so `dash/xtests/foo.test.ts` does not match `tests/foo.test.ts`. Without `--red`, the same classifier tells a
worker its build fails only on another task's tests' missing symbols (`KW-REVIEW-053`). Languages and test runners are records in
`RedLanguages`, so a new one needs no change to the classifier.

Once a build gate is accepted as RED on missing symbols, every later gate whose command runs tests is not run: the report records it as
not applicable with the reason `not run — RED build (missing symbols …)`, which never counts as failed, so the report corroborates a
`TASK_GATE: PASS` claim (`KW-ARB-GATE-REPORT-001`). A test gate that exits non-zero because tests failed is accepted as RED; zero tests
run (the filter matched nothing, with the project the host's `review.task-gates` do not cover named), a server that did not start, a
crashed runner or a collection error is rejected with that reason. The run ends with `TASK_GATE: PASS|FAIL …` and `RED_EVIDENCE: …` or
`RED_REJECTED: <reason>`, then a `next:` line: the passing-run command, or what to fix first.

| Runner | Tests ran and failed, read from | Zero tests | Infrastructure failures named |
|---|---|---|---|
| dotnet test (Microsoft.Testing.Platform and VSTest) | `total:`/`failed:` summary, `Failed!  - Failed: N` | exit code 8, "Zero tests ran", no test matches the filter | host crash, runner failure with no test |
| Playwright | `N failed` / `N passed` lines | "No tests found" | web server timeout, port in use, connection refused, browser missing |
| vitest, jest | `Tests  N failed`, `Tests: N failed` | "No test files found", "No tests found" | none |
| pytest | `N failed, M passed in Xs` | exit code 5, "no tests ran" | collection error |
| cargo test | `test result: FAILED. P passed; F failed` | `running 0 tests` | could not compile |
| go test | `--- FAIL: TestName` | `[no test files]`, `[no tests to run]` | none |

### The tests a task gate runs

A build that compiles is not evidence the change still passes its tests, and the product suite is too
slow to run per task. So a task gate can name the classes that cover the change instead, through the
third token. `{tests}` expands in the same step `{changed}` and `{task}` do, and becomes the
`--filter` value the runner takes:

```yaml
review:
  test-map:
    "src/KyberWeave.Application/Review/TaskGateSelectionService.cs":
      - KyberWeave.Tests.TaskGateSelectionTests
  task-gates:
    csharp-dev:
      - id: tests
        include: ["**/*.cs", "**/*.csproj", "**/*.props", "**/*.targets"]
        run: [dotnet, test, tests/KyberWeave.Application.Tests/KyberWeave.Application.Tests.csproj, -c, Release, --no-build, --filter, "{tests}", --artifacts-path, ".agent_scratchpad/{task}/artifacts"]
        timeout: 600
```

**`review.test-map` is the declaration, and the name convention is the fallback.** The map is a
source glob to the fully qualified test classes that cover it. A changed path is matched against the
declared globs first; a path no glob covers is tried as `<Stem>Tests`, the naming convention these
tests already follow. A candidate survives only when a test file of that name exists, and the name
emitted is the one the class declares itself — or the one its directory implies, for a file that
declares no namespace. A name assembled from a path is how a filter ends up matching nothing and
exiting success, which afterwards reads as a suite that ran and passed.

**Nothing mapped is a skip, never a pass.** A change no class covers skips the gate with
`KW-REVIEW-026`, which names the gate, rather than running a filter over nothing. The map is loaded
with the rest of the `review:` section, so a blank path pattern, an entry that lists no class, a blank
class name, and a name that is not dot-separated identifiers are each refused at the point the
operator wrote them.

**`{tests}` is refused in the program position** like the other two tokens, so a changed file can
never choose what executes. The `--no-build` in the example is deliberate: the gate is declared after
`dotnet-build`, which writes the per-task artifacts directory this gate then reuses, so the classes run
against the binaries the build produced.

### Advisory task gates

A task gate with `blocking: false` gives advice. When it fails, times out or cannot start, the run prints a
warning (`KW-REVIEW-022` or `KW-REVIEW-033`) and still ends with the passing digest: the worker is not told to
fix it, it uses up no fix cycle, and `failed=` lists blocking gates only. The gate report records the real
result, and the Arbiter accepts the `PASS` claim over it. Under `--red` a failed advisory gate that runs no
tests is left out of the judgement, unless it is a build that failed on the new tests' missing symbols. When that leaves nothing to judge and no selected gate runs tests, RED is not applicable and the status is `NONE_APPLICABLE`. The pull request's check line names it as an advisory finding, and one that
did not run to the end is listed as not verified.

At least one gate must still pass. A run whose only result is an advisory failure reports `NONE_APPLICABLE`,
never `PASS`, and the Arbiter accepts that claim.

### The suppression gate

`kyber-weave review suppressions [path]` fails a change that adds a warning suppression without saying
why. It judges added lines only — a `#pragma warning disable`, a `SuppressMessage` attribute, and the
`NoWarn` element of a project file are recognised — and each one needs `reason: <why>` on the same
added line or on the added line immediately above it. History is never re-litigated, so a committed
suppression passes untouched, and a change that adds none passes.

| Id | Severity | Meaning |
|---|---|---|
| `KW-REVIEW-036` | Error | A suppression the change added states no reason; the file, the line and the form are named |
| `KW-REVIEW-037` | Error | The change could not be read, so nothing was scanned — a failure, never a pass |
| `KW-REVIEW-064` | Warning | The change adds an AI-slop scanner ignore, or adds, edits or deletes a scanner's baseline or configuration. Never fails the command |
| `KW-REVIEW-065` | Warning | An untracked file is over the 10 MB scan budget or cannot be read, so its lines were not scanned. Never fails the command |
| `KW-REVIEW-028` | Error | The `--base` ref or the path is refused before anything is read (exit `2`) |

**Scanner ignores are listed for a reviewer, reason or not.** The AI-slop scanners accept any reason of the
right length, so an author can silence one with a comment. The command therefore lists every added
`slopwatch-ignore` comment, `[SlopwatchSuppress]` attribute, `slop-disable` comment and `@slop.ignore` (or `@ignore(reason=…)`)
decorator, and every changed file under `.slopwatch/`, `slop-scan.config.json`, `slop-scan.baseline.json` or `.slopconfig.yaml`. A
Markdown file is not searched for the ignore forms, because it can only describe them. slop-scan has no inline
ignore, so its configuration and baseline files are the only ways to silence it. In a review, pass `--base <merge base>`: the
default `HEAD` sees only uncommitted work.

`--base <REF>` is the ref the working tree is diffed against, and defaults to `HEAD`. A suppression
found on a context line satisfies nothing, and an empty change is a pass. The command needs no
`review:` section, so it runs in a host that declares none.

Every .NET authoring task runs it as a task gate, whichever developer tier takes it. A suppression
is the same defect wherever it is written, and a
test file is written by an author like any other. The gate's argv is bare — `review suppressions "."` —
and never carries `{changed}`: the command reads the change against its base itself, so a changed-file
list would scan those files twice and still miss a suppression added to a file the gate's `include` did
not list.

It is a task gate and not a `review.gates` entry, and that is deliberate rather than an omission. The
command measures the working tree against a base, so in a worker's tree the default `HEAD` is exactly the
change that worker made. A council gate runs inside a working tree the runner has already checked out and
usually committed, where the same default would compare `HEAD` with itself, find an empty change and pass
— a gate that always passes is worse than no gate, because it reads as a check that ran. Making it safe
there would mean a gate carrying an explicit `--base` per pipeline, and the task gate already covers the
author that adds the suppression.

The `csharp` family ships the same gate in its catalogue entry, so `docs init` scaffolds it into any host
that installs a .NET stack rather than leaving the check to this repository alone. Unlike the family's
three plumbing gates it carries no `os` restriction: a .NET authoring role writes a suppression on any
platform, and `kyber-weave` is a dotnet tool that resolves the way `dotnet` does, so restricting it would
leave a Windows host with every other csharp gate and not this one. Windows is not exercised. That entry
names the
five developers the catalogue's developer-slug vocabulary admitted; the retired planning agent was
not one of them, so a host scaffolded from the catalogue got the gate for the other five. The removal
closed that gap: the agent it named is deleted, and the
[record of the vocabulary question](../archive/todo/sql-database-architect-is-not-a-catalogue-developer-slug.md)
is archived.

### The AI-slop scanners

This repository runs two scanners that catch the shortcuts a model takes to get a check green. They cost
no model tokens. Both run at developer finish and in the review list.

| Gate | Finds | Developer finish | Review list | Blocks |
|---|---|---|---|---|
| `slopwatch` | C#: empty catches, skipped tests, warnings silenced with no restore, delays in tests | Changed files | Whole tree | Yes |
| `slop-scan` | dash TypeScript: empty or error-hiding catches, pass-through wrappers, duplicated test setup | All of `dash/`, new or worse findings only | The same | No |

- **Versions are pinned in the repository.** slopwatch is in `.config/dotnet-tools.json`; run `dotnet tool
  restore` once per machine. slop-scan is a dev dependency of `dash/`. A check never downloads anything.
- **slopwatch runs with `--fail-on warning`.** By default it passes a silenced warning or a test delay.
- **Changed files are passed as patterns (`-p`), not files (`-f`).** `-f` fails on a deleted file.
- **slopwatch keeps an empty baseline.** Accept a finding beside the code, with
  `// slopwatch-ignore: <rule> reason: <why>`. That one comment satisfies the suppression gate too.
- **slopwatch does not flag a `#pragma` that is later restored.** The suppression gate does, unless it states
  a reason, so the two run together.
- **slop-scan compares with `dash/slop-scan.baseline.json`.** After fixing a finding, or accepting one on
  purpose, run `npm --prefix dash run slop:baseline`.
- **An edit to either tool's baseline or settings is listed for the reviewer** by `kyber-weave review
  suppressions . --base <merge base>`. It is a warning, so a developer's finish check passes without showing it.
- **CI runs slopwatch only,** over the whole tree on Linux and Windows. `CI Summary` requires it.

AI-SLOP-Detector was tried and dropped. Its two noisy rules cannot be turned off for TypeScript, so it reports
hundreds of existing items. It missed an empty catch added on purpose, and none of its other findings was a
shortcut. The measurements are in the
[slop backlog](../todo/slop-cleanup-backlog.md#pilot-2026-12-27). `SlopScannerPolicyTests` pins the setup.

### Council gates

The council does not choose its own gates. They are declared in the `review.gates` list of the
repository's configuration, and the council runs the declared ones. What varies per review is which of
them *apply*: a gate whose `os` does not match the host is skipped, a gate whose `include` matches no
changed file is skipped (`KW-REVIEW-026`), a gate named by `requires-paths` whose paths are absent does
not start, and a `full-suite` gate is refused to any caller that is not the council or CI or a person at
a terminal (`KW-REVIEW-033`). Adding or removing a gate is an edit to the configuration, never a decision
the model makes during a review.

`review.gates` entries take `id`, `run`, `blocking` and `timeout-seconds` — and, since the
shipped catalogue, `include`, `os`, `working-directory`, `fail-on-output`, `full-suite`,
`requires-paths` and `concurrent`:

| Key | Required | Default | Meaning |
|---|---|---|---|
| `id` | yes | none | Lookup-name slug, unique across `review.gates` |
| `run` | yes | none | The verifying command, argv; never a shell line |
| `blocking` | no | `true` | Whether a failure fails the run |
| `timeout-seconds` | no | `900` | After this the runner kills the process tree; must be positive |
| `include` | no | `[]`, which matches every change | Globs selecting the changed files the gate applies to; a gate with no `include` runs on every change |
| `os` | no | every platform | `windows` or `unix`; a gate on another platform is skipped (`KW-REVIEW-026`) |
| `working-directory` | no | the repository root | Repository-relative directory the gate starts in; must exist and stay inside the root. A `run` program written as a relative path, such as `./check.sh`, is found from here |
| `fail-on-output` | no | `false` | When `true`, the gate also fails if the command exits zero but writes anything other than whitespace to standard output; a non-zero exit fails as always. For tools that list problems and still exit zero, such as `gofmt -l` |
| `full-suite` | no | `false` | When `true`, the gate runs the full product suite. It runs only for the review council or CI (`--council`) or from a terminal; otherwise it is refused (`KW-REVIEW-033`) and not run |
| `requires-paths` | no | `[]`, which requires nothing | Repository-relative paths the gate needs before it can start. When one is absent the gate does not start: it is reported under `KW-REVIEW-033` with `exitCode: -1`, `passed: false` and `outcome: "notStarted"`, at Error when the gate is blocking and at Warning otherwise, and its summary carries the install hint. Never a pass, and never `KW-REVIEW-022`. A `--council` or `--all` run refuses before any gate starts when a path is missing (below) |
| `concurrent` | no | `false` | When `true`, the gate starts at its place in the declared order and runs alongside the gates declared after it instead of holding them up. Its result keeps its declared place in the report, and it is still stopped at its own `timeout-seconds` and reported as timed out. Only for a gate that neither reads nor writes what later gates produce; the runner does not check that |

Gates run one after another in declaration order, except a gate marked `concurrent`. The runner cannot tell
whether two gates share build output or a lock file, so it never overlaps gates on its own: a host that knows
two gates are independent (a Node lint and a .NET test run, say) declares the first `concurrent`, ahead of the
longer gates it can overlap. `review.parallelism` (default `2`) bounds the gates running at one time,
`concurrent` or not, so marking several gates `concurrent` cannot pile them onto one machine's cores.
A gate waits for a free place before it
starts, and a gate the council deadline passed while it waited is reported as not started, exactly as before. The
report lists results in declaration order and the verdict reads the same results whatever the bound.

`CouncilGateSelection` plans the run against the changed set and the host OS: a gate
whose `os` does not match is skipped, a gate whose `include` matches no changed file is
skipped (`KW-REVIEW-026`), and a gate with no `include` runs on every change.

`requires-paths` names what a gate needs installed before it can measure anything. The dash
gates in this repository declare `dash/node_modules` (`ts-typecheck`, `ts-test`, `ts-lint`, `ts-reachable`),
and the three that resolve imports from the web app (`ts-typecheck`, `ts-test`, `ts-lint`) also declare
`dash/web/node_modules`, so a review that runs in a worktree where the dependencies were never
installed reports the missing dependency rather than a compiler error. The summary reads:

```text
required path 'dash/node_modules' is missing, so the gate did not start. Install the dependencies with 'npm install --prefix dash', then run the gate again.
```

A path whose last segment is `node_modules` names the install of the folder beside it
(`dash/web/node_modules` gives `npm install --prefix dash/web`); any other path gets the same first clause and
"Install whatever provides it". The gate
stays a blocking failure, because a check that never ran is not a check that passed; the
reviewer installs what the hint names and re-runs that one gate with `--gate`. The loader
refuses an empty list, an empty entry, an absolute path, and a `..` escape where the operator
wrote them, so an entry that could never name something inside the repository never reaches a run.

**Preflight on a whole-review run.** A scoped run reports a gate with a missing path as not started after the
earlier gates have run. A `--council` or `--all` run is the whole review, so it asks the gate runner first
(`IGateRunService.MissingRequirements`, which uses the same `applies-when` test and path resolution the runner
uses, so "listed" means "would have started") and, when any admitted gate lacks a path, refuses the run before
the CodeGraph index sync and before any gate starts. It exits `1` with one `KW-REVIEW-033` error per missing
path naming the gate, the path and its fix, and writes an empty report to `--out`. It writes no evidence and no
finished-cycle record, so after the fix a rerun with the same `--out` is the same cycle in the same mode.

A failed gate's summary says what failed rather than ending with the last lines the command
printed: the test totals and each failing test with the first line of its error, or the compile
errors, in the same short form a task gate prints (`TaskTestDigest`), capped at 10 items of 200
characters each. It reads the command's standard output and standard error together, so a test
host's logging cannot hide the runner's own summary. A passing gate's summary stays `passed`.

The changed set is `--paths` when given, else the diff from the merge base of `--base`
to the working tree. `--paths` repeats, and one value may list several repository-relative
files separated by commas; `ReviewGatesPaths` trims each segment, keeps the first occurrence
of a repeated path, and refuses an empty value or an empty comma segment (`KW-REVIEW-028`,
exit `2`) before any gate starts. `--base` and `--paths` scope the council gates too — they
are accepted without `--agent` (the default ref is `origin/HEAD`). The set is only computed
when at least one gate declares `include`. When git cannot list the changes, every gate
runs unscoped and the report says why (`KW-REVIEW-034`, Info): fetch the full history,
or name a base that exists with `--base`. When `--paths` named files and no gate is
admitted to run, the command fails with `KW-REVIEW-066` and exit `1` before any gate
process starts. A run whose changed set came from git may skip every gate
(`KW-REVIEW-026`) and still exit `0`.

Before any repository gate starts, the runner prepares the CodeGraph index of the tree it was
pointed at: `codegraph init` when the tree has none, `codegraph sync` otherwise, through the same
code path as `kyber-weave doctor --ensure`. A git worktree does not share another checkout's index,
so a review in a fresh worktree would otherwise have none and its lenses would fall back to raw
file reads or be answered from another branch. The result is `KW-REVIEW-038`: Info when the index was created
or synced; Warning, naming `kyber-weave doctor --ensure <tree>`, when it could not be prepared. The
gates still run either way: a review is a read-only run, and
[ADR 0061](../adr/0061-code-editing-runs-stop-on-unusable-tools.md) keeps those going without an
index. A repository without governed docs is not checked. `--agent` runs are not checked either: a task gate measures
one worker's change and consults no index.

For whole-repository audits and CI verification, `--all` executes all declared gates matching
the host OS unconditionally (`changed = null`), bypassing `include:` path filtering. Combining
`--all` with contradictory scoping options (`--agent`, `--base`, `--paths` or `--gate`) is refused
before any gate starts (`KW-REVIEW-028`, client-input error exit `2`).

#### Reaching a verdict in one pass

A review cycle runs its gates **once**, then reports one verdict. The command the council runs
is `kyber-weave review gates . --base <ref> --council --deadline --out <cycle>/gates.json`:
`--base` scopes the gates to the change under review, `--council` admits the gates marked
`full-suite`, `--deadline` bounds the run, and `--out` writes the report the verdict reads into
the cycle folder. Four behaviours make a single run enough, and each is a rule rather than a
timing accident.

**A refused full-suite gate ends an `--all` run at once.** Under `--all` there is no per-gate
scoping and no other evidence to collect, so a suite the caller may not have cannot be
delivered at all: the command reports the refusal, writes an empty gate report, and exits `1`
with no gate started. A scoped call without `--council` is the opposite case — the pre-push
self-review reads the other gates as its evidence — so it keeps running them and reports the
refusal beside their results. That is the whole of the distinction: `--all` stops, a scoped
call does not.

**`--gate <id>` re-runs exactly the gate named.** It repeats, so several ids can be named at
once. The named list replaces the declared list *before* anything reads it, so include
matching, applicability, the full-suite admission rule and the report all see the same set; a
full-suite gate named without `--council` is refused exactly as it would be anywhere else. An id
that names no declared gate is refused with `KW-REVIEW-028` and exit `1` instead of a report of
zero gates, which a reader could take as a pass. `--gate` is exclusive with `--all` and with
`--agent` — both combinations are refused with `KW-REVIEW-028` and exit `2` — and combines with
`--paths`, `--base` and `--council`. A reviewer that reads `artifacts/gates.json`, fixes one
thing and needs that one gate re-checked pays for one gate, not the suite.

**The council deadline bounds the council's run, and only when asked for.** `--deadline` turns
on the run-level deadline `review.council-deadline-seconds` (default `600`). At the deadline, every
gate still running is cut, a `concurrent` gate declared earlier included, and every gate not yet
started is not started; all of them are recorded as `DeadlinePassed`. A gate its own
`timeout-seconds` stopped is `TimedOut`. Under `--deadline` either one is reported NOT RUN (`KW-REVIEW-039`, a
warning) and left out of the exit code, so the council goes on to a verdict on the evidence it
has instead of waiting on a slow suite. Without `--deadline` nothing changes: CI, task gates,
`--gate` re-checks and the pre-push self-review have no run deadline, and a blocking gate stopped
by its own `timeout-seconds` fails `review gates` (`KW-REVIEW-022`, exit `1`) as it always has.
`--deadline` is refused with `--gate` and with `--agent` (exit `2`). `review verdict` reads a
`TimedOut` or `DeadlinePassed` result as NOT RUN either way, never as a blocking failure.

**A gate whose dependency is absent does not start.** `requires-paths` turns "the tool was
never installed" into its own reported fact instead of a code failure the reviewer has to
diagnose. The reviewer installs what the hint names and re-runs that gate with `--gate`.

```mermaid
flowchart TD
    Start["review gates . --base REF --council"] --> Select{"--gate named?"}
    Select -->|"yes, an id no gate declares"| Refuse["KW-REVIEW-028 · exit 1<br/>no gate started"]
    Select -->|"no, or every id declared"| Paths{"a requires-paths entry absent?"}
    Paths -->|"yes"| NotStarted["that gate notStarted<br/>KW-REVIEW-033 · exitCode -1<br/>never a pass"]
    Paths -->|"no"| Suite{"a full-suite gate refused?"}
    Suite -->|"no"| Run["every gate runs"]
    Suite -->|"yes, with --all"| Stop["empty report · exit 1<br/>no gate started"]
    Suite -->|"yes, scoped"| RunOthers["refused gate reported<br/>the other gates still run"]
```

Two facts about how the review is run complete the picture, and neither is enforced by the gate
command:

- **The reviewer starts its seats after its gates.** One `code-reviewer` dispatch runs the gates
  and then every seat in parallel. Only on the `kw-review-council` path does it report
  `COUNCIL_SEATS_NEEDED` after its gates, for the main session to start the seats and re-invoke
  it. Either way it adjudicates and owns the verdict, and gates are not re-run to seat a lens.
  Nor does the reviewer run tests, deploy scripts or end-to-end suites the gates ran: it reads
  `evidence.md`.
- **The review runs alone, last, and in the foreground.** No documentation work and no edits
  land in the reviewed tree while it runs, and the documentation-impact review and any edit it
  causes finish before the council starts. A review racing an edit reviews a tree that no longer
  exists by the time its verdict is read.

### Repository gate scoping in this repository

This repository configures `include:` globs on all 36 council gates in `.kyber-weave/kyber-weave.yml`,
partitioned by ecosystem:

- **Pure C# formatting and duplicate detection** (`format-whitespace`, `format-style`, `duplicates`): scoped to `&net-source-paths` (`["**/*.cs", "**/*.csproj", "**/*.props", "**/*.targets", "**/*.sln*", "**/NuGet.config", "**/.editorconfig"]`).
- **.NET build and test** (`build`, `test`): scoped to `&net-test-paths`, which extends C# source paths to cover tested non-C# repository assets and build/test configuration: `products/**` (tested by Squad canonical content, rendering, and preset tests, and verified by `KyberWeave.Core.csproj`'s pre-build SHA-256 hash guard), `REVIEW.md` (tested by review guidance council contract tests), `.kyber-weave/kyber-weave.yml`, `apm.yml`, `.apm/**`, `global.json`, and `scripts/**` — while strictly excluding `dash/**` and `docs/**`. When `net-test-paths` match, the full .NET test suite runs to preserve ADR 0005 guarantees across solution dependencies.
- **APM skill gates** (`skill-*`, 21 gates): scoped to their respective `.apm/skills/<skill-name>/**`, `src/KyberWeave.Cli/**`, `src/KyberWeave.Domain/Skills/**` and `src/KyberWeave.Application/Skills/**`.
- **Documentation gates**: `docs-validate` scoped to `["docs/**", "**/*.md", ".kyber-weave/kyber-weave.yml", "src/**"]`; `docs-drift` adds `"dash/**"` so `KyberDash` `code-refs` and `api-endpoints` drift is caught when `dash/` changes (~0.8s).
- **TypeScript gates** (`ts-*`): scoped to `["dash/**"]` (which also keeps `display-layer.test.ts` active when `dash/tray/**` changes).
- **Rust gates** (`cargo-*`): scoped to `["dash/tray/src-tauri/**"]`.

#### Test and build gates run their commands directly

Every gate declares its argv as the command itself — no process wrapper. The `.NET` gates (`build`,
`test`, `test-policy`) and the format checks run `dotnet` directly so Roslyn/MSBuild build servers
stay warm, and the KyberDash `ts-test` gate (`npm --prefix dash run test`) runs `npm` directly. The
retired watchdog (`scripts/proc-guard.sh`) used to wrap `ts-test` and reap its process tree; it went
away with the Node engine, which no longer spawns recursive children
([ADR 0047](../adr/0047-kyberdash-self-spawns-through-one-guarded-chokepoint.md)). A gate that runs
away is stopped by its own `timeout-seconds`, and the council reports it as any other non-zero exit.
`test`, `ts-test` and `cargo-test` keep `full-suite: true` so `kyber-weave review gates` still refuses dev
agents unless `--council` is passed. There is no `integration-test` gate: the integration suite is CI's
safety net, not a developer agent's run.

Gates run one after another unless marked `concurrent`, and `review.parallelism` bounds the ones
that do. There is no machine-wide slot: a gate that must not overlap another is ordered after it.

`ReviewGateFullSuiteConfigTests` pins the `full-suite` keys on the `test`, `ts-test` and
`cargo-test` gates, so a change to those entries has to change the test
with it. The
local commands and what a gate failure means are in the
[KyberDash runbook](../dash/runbook.md#running-tests-safely). Changing a `review.gates` entry in
`.kyber-weave/kyber-weave.yml` is a reserved-path change; it is reviewed as one.

Every file kind this repository's agents edit now selects at least one task gate: a workflow, a
shell script, the review configuration and a `*.sql` file each have a gate whose `include` matches
them (`workflow-lint`, `shellcheck`, `review-config` and `sql-format`, described under
[Task gates](#task-gates)), and `TaskGatesRepositoryConfigTests` pins the three plumbing kinds by
file kind rather than by agent, so the next file kind to appear is a failing test rather than a
silently unchecked change.

#### Fast test git repository fixture template

Review gate integration and command tests (`ReviewGatesAgentCommandTests`, `ReviewGatesCouncilCommandTests`, `DocsInitReviewGatesTests`) initialize test repositories using a shared, pre-seeded template (`TestGitRepositoryTemplate`). The template is seeded once per template key (agent, council, and docs-init variants). Individual test fixtures perform a sub-millisecond filesystem copy of the whole pre-seeded working tree including `.git` via `TestGitRepositoryTemplate.CreateRepositoryCopy` rather than spawning repeated `git init`, `git add`, and `git commit` child processes. Untracked test configuration files (`.kyber-weave/`) are excluded via `.git/info/exclude` only for agent and council templates; docs-init templates commit the host config (`.kyber-weave/kyber-weave.yml`) as part of the fixture.

Unknown keys are not silently dropped: any key outside the tables above loads anyway but
is reported as `KW-CONFIG-002` (Warning), naming the gate and the key. A duplicate gate
id, a non-slug id, a missing or empty `run`, a non-positive timeout, or an unrecognised
`os` is refused where the operator wrote it.

### The shipped gate catalogue

`kyber-weave docs init` does not invent per-technology gates. It renders them
(`ReviewBlockWriter`, planned from `GateCatalogueRenderer`) from five embedded families, one per
version-1 technology set:

| Family | Technologies | Root marker | Nesting | Notes |
|---|---|---|---|---|
| `csharp` | `csharp` | `*.slnx`, `*.sln` (fallback `*.csproj`) | each solution | The test form follows the repository `global.json` (`vstest` or `mtp`) |
| `typescript` | `typescript`, `react` | `tsconfig.json` + `package.json` (pair) | each root | Every gate declares `os: unix`: `npm` and `npx` are `.cmd` shims on Windows |
| `rust` | `rust`, `tauri` | `Cargo.toml` | outermost | A root under `src-tauri` takes the `tauri` technology's gates when `tauri` is declared, else the `rust` technology's; every other root takes `rust` |
| `go` | `go` | `go.mod` | each module | Council gates run with `working-directory` at the module root. `golangci-lint` is third-party: it ships commented out (`when: optional`), to be enabled by hand |
| `python` | `python` | `pyproject.toml` | outermost | `pytest` exit 5 (no tests collected) fails the gate on purpose |

Each family entry carries a `role` (`format`, `lint`, `typecheck`, `build` or `test`), an
argv `run` (plus an optional argv `fix` for task gates), `include` globs for the task
gates, and an optional `when` condition: a required `package.json` script, the absence
of one, a file under the root, the test runner, or `optional` (always commented out,
with its note as the reason). Conditions are evaluated per root, because two roots of
one repository can differ — one `package.json` may define a `lint` script while another
does not. Entries sharing an id pick one form per root. Every command is argv, and every
gate id has a source URL in its family file.

**What a host receives is pinned, not reviewed by eye.** Each family has an approved
`expected-review.yml` under `tests/fixtures/gate-catalogue/<family>/`, and `DocsInitWritesTheApprovedReviewBlock`
asserts that the `review:` section `docs init` writes equals it, version stamp aside. A hand edit to a
family file that changes what an installing repository gets therefore fails a test rather than shipping
quietly, and a gate added to a family is delivered by regenerating that fixture through the real
`docs init` path so the diff is the new entries and nothing else.

**A gate whose `role` is `test` is rendered with `full-suite: true`, and no other gate is.** The
role is the catalogue's own definition of a whole-suite run, so a family that later ships a second
one — a separate integration or end-to-end suite — carries the key without a row being added
anywhere, and a single check keeps running for a developer agent. The key is what makes
`review gates` refuse the gate for a caller that is not the council or CI
([ADR 0059](../adr/0059-full-test-runs-are-reserved-for-the-council-and-ci.md)), so a host
scaffolded by `docs init` cannot hand a developer agent the whole suite. The generated command is
**not** wrapped in a process supervisor: there is none to ship, and the key is the half that
travels; host repositories rely on the gate runner's
`timeout-seconds` rather than repository-specific process tree caps or slot queuing.
`GateCatalogueRenderTests` pins both
directions of the rule in one comparison, so a scaffold that marked every gate full-suite and one
that marked none both fail.

**Three of the entries cover repository plumbing rather than a language.** `workflow-lint`
(`actionlint` over `.github/workflows/*.yml`), `shellcheck` (over `**/*.sh`) and `review-config`
(`kyber-weave review catalogue .`, which fails when the configuration no longer loads) live in the
csharp family but are written for `devops` and `docs-dev`, the two roles that edit those
files. Those two agents map to the `github-actions` technology, so a host that declares it receives
their gates and a host that does not receives none of them. Each of the three carries `os: unix`,
and the family's `sources` map carries the download or install page for its tool; a gate skipped
outside that restriction is reported rather than read as a pass.

Root detection (`ProjectRootDetection`) skips dependency, build-output and ignored
directories, orders roots by ordinal path so the same tree always yields the same
output, and writes one copy of each root-bound gate per root: the id is the family
prefix plus the entry id plus a suffix derived from the root's path (empty for a single
root), and a written task gate's `include` globs are limited to files under that root.
Placeholders render per root: `{{root}}` is the repository-relative root directory
(`.` at the repository root), `{{root-glob}}` is that directory plus a trailing slash
for glob prefixes (empty at the root), and `{{marker}}` is the marker path the root was
found by.

With no root, every gate stays commented with the marker the host should point at;
with more than eight roots in one family, every gate of that family stays commented
with the root list to pick from. Either way the render names the reason per gate, and
`docs init` prints the written ids per technology, the commented-out ids with their
reasons, and the technologies with no gates shipped for them.

Developer task gates are written per agent slug: `csharp-dev`, `dal-dev`, `maui-dev`
and `pulumi-dev` from the csharp family; `github-devops` from that family's plumbing entries
(the workflow linter, `shellcheck` and the review-config load check); `docs-dev` from the
review-config entry alone; `typescript-dev` and `react-dev` from
typescript; `rust-dev` and `tauri-dev` from rust; `go-dev` from go; `python-dev` from
python; and the retired testing agent got a copy of every written format and lint gate. Eleven of
those thirteen slugs name agents the removal deleted: the block is written for a host that still
holds it, and `kyber-weave review migrate-task-gates` rewrites it as `review.technology-gates`. The written block
is host-owned from then on: re-running `docs init` never edits an existing `review:`
section, even with `--force` — it only lists catalogue ids missing from the host's
section, as information. `ReviewConfig.ProductDefaults` stays empty, so upgrading
Kyber-Weave never changes which gates a host runs. `kyber-weave review catalogue`
(`ReviewCatalogueCommand`) prints the same block to stdout without writing any file, so
gates shipped in a newer release can be copied in by hand.

Per-task gates take `include`, `os`, `fix`, `blocking` and `timeout`, as the table above describes.
Their timeout key is `timeout`, in seconds, with a default of 900. `timeout-seconds` is the council
key: written on a task gate it is an unknown key (`KW-CONFIG-002`), not a silent drop.

## Modes

The two principles this area answers to are stated in the
[review index](README.md#principles); this section is how they are implemented.

**One reviewer, and a deterministic gate ahead of it.** `code-reviewer` reviews the whole run
at the end, and again after each fix round of the review loop below — and one task only when a
human explicitly asks. There is no condition under
which a task summons the council: not a failed gate, not a reserved path, not a concern that
looks serious. Each of those would be a per-task council bill, and avoiding that bill is the
entire point of the split.

**Ahead of the council sits a layer with no model in it at all.** Each developer agent ends its
task with the `task-gate` skill: it runs the `review.task-gates` entry for that agent (formatting,
analyzer fixes, build and tests), fixes what a machine
can fix, and verifies. The worker reports a `TASK_GATE:` line in its digest. The conductor rejects
a missing or `FAIL` line back to the same worker; after three reworks for the same
`task-gate/<gate-id>` key the circuit-breaker trips and the failure enters the conductor's
per-objective findings collection, which `architect` plans against before the end-of-run review
runs. See [ADR 0005](../adr/0005-task-level-fast-review.md).

The council's own modes are owned by the `dp-code-reviewer` skill, which wraps the review
rather than performing it.

| Mode | Behaviour | When |
|---|---|---|
| `shadow` | Full review, verdict recorded, **gates nothing** | First rollout on a repository |
| `enabled` | The verdict gates | Normal operation |
| `verifier` | Re-checks only the prior findings and the fix delta | Every review cycle after the first |
| `full` | Forces a complete council re-scan | Selected by a person: a disputed verdict, or a stale prior review |

**The review loop.** The verdict prints what the fix round takes, one `fix:` line each (every
failed blocking gate and every finding at or above `review.policy.fix-level`), what becomes follow-up work (`follow-up:`: findings
below the fix level, and findings dropped as `pre-existing debt` or `pr note`), and a
closing `fix round:` line (`KW-REVIEW-056`). Each `fix:` line goes to the worker that owns its
scope, one dispatch per worker, after `REQUEST_CHANGES` and after an `APPROVE` alike. The council
re-reviews until the verdict prints `fix round: none`: `review clean: proceed to archive` when
nothing is left, or, when a cap stopped the loop, with the findings still to fix printed as
`open:` and sent to human review. The verdict computes the caps from the cycle folders: 5 cycles, or
3 cycles in a row in which the count of findings to fix (the `fix:` lines) does not fall, so a loop
that only ever finds minors still trips it. Three fix rounds are reachable without either cap.
Every cycle
after the first is a `verifier` cycle, a fact the council's own gate run (`review gates --council`) and the read-only `kyber-weave review cycle . --task <task-id>` query both read from the finished cycle folders (those holding the verdict's `findings.json`) rather than from how a dispatch is worded: it reviews the fix delta `git diff <prior head>...<head>`,
and `review seats` seats only the lenses that raised the findings the fix round took, plus
`correctness` and `test-adequacy` when the fix changed anything but Markdown; only a fix delta
of more than 300 changed lines seats every lens the delta's own files call for. It passes
`--prior <prior cycle folder>`, so the lenses it did not re-seat keep their coverage and each
prior finding the fix round did not take is carried into this cycle's `findings.json`. A fix round re-runs only the gates whose inputs the fix touched, because their result *is* the evidence; a gate the fix did not touch keeps the prior cycle's result. The council's gate run does this itself: in a later cycle it prints `cycle: <n> mode: verifier` with the `recheck:` findings and the `rerun:`/`carry:` gates at the top of its output, before the first gate starts, and repeats a one-line `cycle: … ran: … carried: … failed: …` summary as its last line; it runs only the `rerun:` gates, and writes each `carry:` gate's earlier passing result into `gates.json` as carried (`KW-REVIEW-048`), so the report is complete (`--full` runs every gate). `review cycle` ends with the exact command (`run:`); `--gate` runs written to one `--out` file merge into it, so gates run one at a time still add up to one report. A carried gate is one that passed and whose inputs are unchanged; the verdict applies the same rule to a gate missing from the report and refuses one whose inputs changed (`KW-REVIEW-049`). CI is the full re-check. A finding is FIXED only
when the fix refuses its whole class: the verifier states the class in one sentence, names at
least three other inputs of that class that the original failure scenario did not name, and
traces each through the fix. A fix that refuses only the input the finding named leaves the
finding open.

**Fix packets.** When a round continues, `review verdict` writes one packet per owning group into the
cycle's `fix-packets/` folder through the file-system seam and prints one dispatch block for each, after
the `fix:` lines. The groups are the plan's tasks: a finding goes to the task whose `files` scope names
its file, by exact path or by a listed directory prefix, and when two tasks list it the first in plan
order keeps it while that packet names the other. A fix that must change files of more than one task —
a finding whose evidence cites another task's file, or findings that touch the same file — is one
group, owned by the first of those tasks in plan order. The packet's `## Scope notes` names the other
tasks' files the fix may edit (`This fix may also edit task <id>'s files: <files>`), and its dispatch
repeats them for the Arbiter (`Also in scope (task <id>): <files>`), so the DTO and the controller
beside it change together instead of each half failing to compile alone. A finding on a `*.md` file goes
to `docs`; a file no task lists, and every failed blocking gate, go to `unassigned`. Each packet is named for its group,
sanitized to letters, digits, dot, underscore and dash, with `task-` before a plan task's group so a task
called `docs` cannot take the documentation packet's name and a `-2`, `-3` suffix when two names still
collide; packet files this round does not write are deleted first. Each packet carries, in one place,
the rules a fix worker follows, the full record of its findings, and, for the packet's own files
together with the other tasks' files its scope notes name, every earlier cycle's finding on those
files (`## Earlier cycles' findings on these files (line numbers are from that cycle's commit; not
necessarily still open)`) and the commits already made there since the first cycle it could read
(`git --literal-pathspecs log --oneline <that cycle's head>..HEAD -- <files>`). The block
names the plan, the task, the `docs-dev` agent for `docs`, or who must assign `unassigned`, and the
packet's absolute path. The `docs` block is printed last and, when the round has other blocks, carries
`After: every other fix block of this round is integrated`, so the documentation fix describes the
fixed code; the packet's rules include that a test the fix adds or changes is deterministic. The conductor sends that block unchanged, so a fix worker reads the findings
themselves rather than a paraphrase of the `fix:` lines; `FixPacketWriter` is the one writer. When the
round continues but no cycle folder can be named, it writes no packet and warns instead, so the
conductor dispatches from the `fix:` lines and `findings.json`; every degraded path — a change git could
not list, no plan or several, a missing or unreadable task file, an unreadable earlier cycle, a packet
that could not be written — is a warning beside the packets that were written.

The loop has a hard stop: 5 review cycles, or 3 cycles in a row in which the count of
findings to fix (the `fix:` lines, whatever the fix level makes fixable) does not fall; `review verdict` applies it and prints
the rest as `open:`. The findings still open are then listed in
the pull request as pending human review, and delivery continues — a loop that is not
converging is not going to, and the usual cause needs a person. A finding whose rework tripped
the circuit-breaker stays open and counts toward the stop. The loop runs on the open pull
request: ready stays decided by required CI alone.

Each cycle keeps its record in `.agent_scratchpad/<task-id>/review/cycle-<n>/` — the `seats`
folder, `gates.json`, the `findings.json` the verdict command writes, and `cycle.json` — until the run
ends.

**Kind routing.** Before any kind is read, a finding whose `claim` starts `Pre-existing debt:` is
dropped as pre-existing debt (`pre-existing debt: <the rest of the claim's first line>`), in every
cycle, so it reaches the pull request notes even when the reviewer passed no `--drop` for it.
The verdict then routes each finding by its `kind:` as well as its severity. A
`defect`, and a finding whose seat wrote no kind (read as a defect, with a `KW-REVIEW-063` warning
per finding), follows the severity and fix-level rules above; a finding from the `security` lens is
always a defect whatever kind it carries. A `plan-objection` never takes a fix round: it is dropped
with the reason `pr note: plan objection: <basis or "no basis quoted">`. A `hardening` survives only
inside the cycle schedule: cycle 1 keeps a major or critical one the fix level would take, cycle 2
keeps only a critical one, and cycle 3 and later keep none; every other hardening is dropped with
`pr note: hardening outside the cycle <n> schedule`. Such a dropped finding is follow-up work, never
a `fix:` line or a fix count, and it is not written to `findings.json`, so the next cycle's recheck
never re-checks it. The cycle number is the `cycle-<n>` folder the `--out` or `--gates` path sits in,
else the cycle after the `--prior` folder; when none names one, the verdict routes as cycle 1 and
reports that (`KW-REVIEW-063`).

**A recorded cycle is prior only when it belongs to this change.** The scratchpad is git-ignored, so
a reset or clean leaves the folders of an earlier run behind, and a brand-new change could otherwise read
another run's `cycle-2` as its own prior and carry most of its gates. `cycle.json` holds the `branch`, the
`base` (the merge-base commit of the base ref and `HEAD`, so it names where the change forked) and the `head`
the cycle reviewed. The gate run writes it when `--out` is in a cycle folder, and `review verdict --out` writes
it into a cycle folder that has none; the older `head` file is read only when `cycle.json` has no head. A
finished cycle counts as prior when it recorded all three, its `branch` equals the current branch, its `base`
equals the current base, and its `head` is `HEAD` or an ancestor of it (`git merge-base --is-ancestor`). Any
other cycle is ignored, listed as `ignored: <folder> — <reason>` in the output of `review gates --council`
and `review cycle`, and the run is cycle 1 and a full review. A current branch, base or head that git cannot
name (a detached head, no base ref) ignores every cycle, which is the safe answer. The base ref is `--base`,
else `origin/HEAD`, else `origin/main`, `origin/master`, `main` or `master`. `review verdict --prior` applies
the same rule to the folder it is given and refuses a foreign one (`KW-REVIEW-050`).

**The review folder belongs to the worktree the command was run against.** `review gates`, `review cycle` and
`review verdict` find the git work tree that contains their path argument (a linked worktree's `.git` file counts)
and read `.agent_scratchpad` there, so a run in a worktree never reads the canonical checkout's folders. The
folder is printed as an absolute path (`folder:`), and so are `prior:` and `findings:`, so the reviewer
never resolves a relative path against a different working directory. Run from the repository's canonical checkout
while a live run (the records `run start` writes under the operator's home, as `KW-ARB-RUN-001` reads them) works
in a worktree of its own, the output carries one `worktree:` line naming that worktree and its review folder. A verdict-command refusal (`KW-REVIEW-040`, `-041`, `-042`) is the reviewer's to fix in
the same cycle and never counts as one.

## Quick review, sibling sweep and seat confidence

**Review only on request.** No code review of a finished change runs before its pull request is
opened unless a person asks for one or the host turned on the end-of-run council
(`review.council.enabled`, off by default). Otherwise the declared deterministic gates are the
check. The `code-review` skill's description says the same, because a harness offers a skill by
its description: with the council off, one benchmark run still loaded the skill unprompted and
started 74 review helpers.

**Quick review.** The lighter review a person can ask for, meant for a change of at most 300 changed
lines (added plus removed, from `git diff --numstat <base>...HEAD`). It is one pass by the session that
made the change: no seats, no gates beyond what the root `AGENTS.md` requires before a pull
request, and no verdict engine. It walks a fixed checklist (intent against the description, the
changed lines' correctness, the sibling sweep below, contract-assertion strength under `REVIEW.md`
R14, and the pre-push defect-class checklist), fixes every major-or-worse finding first, and puts
one line in the pull request description: `Quick review: <n> findings, <m> fixed, open: <ids or
none>`.

**Sibling sweep.** When a diff changes a rule's wording in one file, the `documentation-accuracy`
seat lists every other file carrying the same rule text, checks each one, and reports each sibling
the diff left stale. It finds them with Grep and `docs_find_duplicates_conflicts_ambiguous_terms`,
and names the siblings it checked in its `NO FINDINGS` sentence. The quick review walks the same
sweep.

**Seat confidence.** Every seat reports at or above the effective `min-confidence` its invocation
names (strict 5, balanced 7, lenient 8), and 7 when none is named; the rubric bands describe
certainty, not a cut-off. The reviewer never drops a finding for confidence itself, because the
verdict engine does. The security lens is the one exception: it keeps its own floor of 8, tuned in
the `kw-security-review` skill against false positives.

## Gate applicability and Arbiter review gates

A gate may declare the paths it applies to, so a gate like `ts-typecheck` does not run on
a .NET-only change:

```yaml
- id: ts-typecheck
  run: [npm, run, --prefix, dash, typecheck]
  blocking: true
  applies-when:
    paths: ["dash/**"]
```

With `review gates --base <ref>`, a gate whose patterns match no changed path is not
executed and is reported with `KW-REVIEW-026` (Info) rather than omitted. The verdict
engine counts such a gate as neither passed nor failed, so a verdict with not-applicable
gates equals the verdict without them. Without `--base`, every gate runs. The Arbiter
evaluates the match through `KW-ARB-GATE-001`; code-reviewer passes `--base` so the
changed paths — recorded in the gate report — are the same ones lens-spawn facts reuse.

Where Arbiter hooks are installed, the council's fan-out is itself gated. Before spawning
lenses, code-reviewer carries `LENS: <name>` routing headers and the hook judges each lens's
applicability to the change: a lens that does not apply is recorded as `SKIPPED` with the
reason. Before the refutation pass, `REFUTE: <finding-id>` headers route each finding to
claim verification against its quoted code; a verified finding keeps its refutation
recorded as skipped. Quote fabrication and pre-existing code arrive as annotations that feed
the existing quote check. The Arbiter drops a finding only through the nitpick filter, and only
for a confident nitpick once that rule is enforced (see [Nitpick filter, duplicates and the review run](#nitpick-filter-duplicates-and-the-review-run-phase-3)).
A failed refutation, an unrun check or a shadowed rule never drops a finding. code-reviewer runs `kyber-weave arbiter audit --plan <PLAN_FILE>` at the end of a run and
cites the result. See the [Kyber Arbiter architecture](../kyber-arbiter/architecture.md).

### Hunk-level lens skipping (KW-ARB-LENS-002)

Where the Arbiter hook is installed, a lens spawn is judged against the change's hunks before the
lens starts. `KW-ARB-LENS-002` skips a lens only when the change has no code for that lens to judge,
and the skip needs positive evidence:

- every changed path is one of three kinds: **comment-only** (every hunk holds only comments in the
  file's language), **rename-only** (a rename at 100% similarity), or **Markdown** (`*.md`);
- the changed set is non-empty. An empty or unreadable set is `undecidable`, which allows, so the
  lens runs.

Comment-only is judged per file, and a file is comment-only only when every one of its hunks is. A
single code line in one hunk makes the file code, even when its other hunks are comments. The
comment syntax per extension is in the [Kyber Arbiter architecture](../kyber-arbiter/architecture.md#hunk-comment-syntax).
Untracked files count as one whole-file hunk.

The rule names six lenses that cannot find anything in such a change: `correctness`,
`test-adequacy`, `performance`, `di-composition`, `duplicate-implementation` and `model-placement`.
Every other lens is never skipped by this rule. In particular it never skips:

- `security`: a secret can be added in a comment;
- `documentation-accuracy`: comments are documentation;
- `blast-radius-revertibility`: a rename moves callers.

The rule is enforced, not shadowed. Its skips appear in the decision log like any other enforced
answer. The rule only applies where the hook runs, and the `LENS:` headers are what let it judge each
spawn, whether code-reviewer or, on the `kw-review-council` path, the main session dispatches it.

### Nitpick filter, duplicates and the review run (phase 3)

Every lens and refutation dispatch of one review carries `REVIEW_RUN: <id>` in its routing header
block, with the same id on every seat. The id keys the review's findings in a run store under
`<arbiter-dir>/stores/`, so a later decision in the same review can read them back.

The nitpick, duplicate and claim questions are no longer asked by the hooks: the review commands ask
them on the seat files' own text (next section).

## The decision model in the review commands

The review commands ask the Arbiter's decision model (Jev, [the decision model](../kyber-arbiter/jev-decision-model.md))
six narrow questions, through the same client, rules and provider configuration the Arbiter uses
([ADR 0079](../adr/0079-the-reviewer-starts-its-own-seats-where-sub-agents-can-dispatch.md), decision 10).
It is optional: with `arbiter.provider.kind: none`, `--no-decision-model`, no key, or an unreachable
model, nothing is asked and both commands print exactly what they printed before. A configured model
with no key prints `decision model: not configured (...)` once. The first fault stops every later call
of that command run. None of it needs the Arbiter's hooks or `arbiter.enabled`.

| Step | Command | Rule (floor) | Effect of a confident answer |
|---|---|---|---|
| Lens applies | `review seats`, after the file-pattern step | `KW-ARB-LENS-001` (`noul`, P(applies) < 0.1) | Not seated, reason `decision model: not applicable (confidence x)`. `correctness`, `test-adequacy` and the lenses that read a gate's output are never asked. |
| Duplicates | `review verdict` and `--candidates` | `KW-ARB-DUP-001` (≥ 0.9) | Findings on one file within 20 lines that name one defect are merged; the highest severity, then confidence, then evidence is kept and the merged ids are listed. |
| Nitpicks | `review verdict` | `KW-ARB-NITPICK-001` (≥ 0.85) | A `minor` finding is dropped from the counted set and listed under "Dropped as nitpick". `major` and `critical` are never asked. |
| Claim check | `review verdict` and `--candidates` | `KW-ARB-CLAIM-001` (≥ 0.9) | Before a refuter: the excerpt must be at the cited lines; the model reads the claim, the quote, the cited lines and the lines the evidence cites, all from the tree. `supports` → no refuter; `contradicts` or unsure → refuter as before. |
| Severity | `review verdict` | `KW-ARB-SEVERITY-001` (≥ 0.8) | Advisory note only; the verdict keeps the seat's severity. A finding a host override graded is not asked. |
| Severity override | `review verdict` and `--candidates`, before the nitpick drop | `KW-ARB-OVERRIDE-001` (≥ 0.85) | For a finding that cites no override, one question per `REVIEW.md` severity-override row that applies to its lens and file: does it belong to the row's class? A confident `belongs` grades it at the row's severity (`KW-REVIEW-057`, `matched by decision model, confidence x`); the most confident row wins, a tie goes to the row first in the table. Findings a host override graded are exempt from the nitpick filter. |

Every question is one decision-log entry under `artifacts/arbiter`, and every effect is a
`KW-REVIEW-055` line plus one summary line. Each question goes in its own request, four at a time: in
a live replay two similar questions sharing one request came back near 50/50, and alone at 1.0.
`--candidates` keeps its answers in `decision-model.json` beside the seat folder, so the verdict run
agrees with it without asking again. `shadow: true` on `KW-ARB-NITPICK-001` or `KW-ARB-DUP-001` under
`arbiter.rules` makes that step log only. Both are enforced by default: the question now reads the
finding's own text, and every drop or merge is printed with its confidence.

## Current limitations

All thirteen declared targets have a registered renderer. On the twelve native targets these permissions lower to their native representations and are enforced; `warp` is a fallback target whose deployed skills carry no capability enforcement, so there the council and the narrowing are instruction-only. On `devin` a subagent cannot delegate, so a dispatched `code-reviewer` hands its seats back to the session that dispatched it, as on every other target — see
[rendering](../kyber-squad/architecture.md#8-rendering).

There is no cost measurement and no per-repository ceiling yet. The adversarial confirmation
pass in particular is unmeasured and may exceed the council itself on a findings-heavy diff.

## Related

- [Rule reference](../ci-pipelines/rule-reference.md) — every `KW-REVIEW-*` id
- [Kyber-Squad architecture](../kyber-squad/architecture.md) — how agents and skills deploy
- [Agent harness governance](../context-hygiene/agents.md) — capability profiles and parity
- [The review council plan](../archive/plans/2026-08-20-code-review-council.md) — why it is shaped this way
- [ADR 0002](../adr/0002-three-layer-review-council-verdict-engine.md) — three-layer review council and verdict engine
- [ADR 0003](../adr/0003-cross-file-duplication-and-prior-art-lenses.md) — cross-file duplication and prior art
- [ADR 0064](../adr/0064-project-knowledge-lives-in-gates-and-standards-reached-through-tools.md) — why a repository's checks live in its gate configuration and its standards, and never in a portable agent or skill
