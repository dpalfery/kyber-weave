---
id: ci-pipelines/rule-reference
title: Rule reference
doc-type: reference
status: current
component: CI Pipelines
owner: dpalfery
last-reviewed: 2027-01-02
---

# Rule reference

Every rule id Kyber-Weave emits. Ids are stable and suitable for suppression and SARIF
baselines — see [CI Pipelines architecture](architecture.md) for why they never change.

## Documentation — [DocGraph](../docgraph/governance.md)

### Schema — `docs validate`

| Id | Severity | Meaning |
|---|---|---|
| `KW-DOC-SPEC-001` | Error | No frontmatter block, or unparseable YAML |
| `KW-DOC-SPEC-002` | Error | `doc-type`, `status`, `last-reviewed`, or an undeclared `technology` outside its vocabulary or format |
| `KW-DOC-SPEC-003` | Error | Required key missing or empty for this doc-type |
| `KW-DOC-SPEC-004` | Error | `component` or `owner` absent from the catalog |
| `KW-DOC-SPEC-005` | Error | `source-root` path does not exist |
| `KW-DOC-SPEC-006` | Error | Duplicate `id`, or reference to an unknown id |
| `KW-DOC-SPEC-007` | Error | `technology` on a document that is not a coding standard, or naming a different technology than its folder |
| `KW-DOC-SPEC-015` | Error | A folder's rules file exists but its frontmatter does not declare it as that file: `doc-type` other than `rule`, or no `technology` / `role` line naming the folder. The task prompt cannot carry it until `docs standards migrate` (or a hand edit) sets those lines |

### KW skills — `docs validate`

A KW skill is on-demand guidance an agent loads with the kw-docs `load_skill` tool: a folder
`<docs-root>/standards/skills/<name>/SKILL.md`, listed in a technology's or role's `<scope>.skills.yml`. The corpus
does not load the pool, so these rules are the only check on it. The ids are permanent; see
[the Squad architecture](../kyber-squad/architecture.md#13-kw-skills-the-on-demand-pool) and
[ADR 0093](../adr/0093-kw-skills-load-on-demand-through-kw-docs.md). `KW-DOC-SPEC-012` expects
`<scope>.skills.yml` in every standards folder.

| Id | Severity | Meaning |
|---|---|---|
| `KW-DOC-SKILL-001` | Error | `<scope>.skills.yml` is not a YAML list of skill-name strings (a map, a scalar, or a list holding a non-string). `[]` is valid. The catalog then treats the file as listing nothing |
| `KW-DOC-SKILL-002` | Error | A listed name has no folder in the repository pool or in the shipped pool. A name only the shipped pool has is not reported |
| `KW-DOC-SKILL-003` | Error | A pool `SKILL.md` has no `name`, or no `description` |
| `KW-DOC-SKILL-004` | Error | A pool skill's `name` differs from its folder name |
| `KW-DOC-SKILL-005` | Warning | A legacy `<scope>.skills.md` remains beside the list. Move any real guidance into a KW skill, list it, then delete the file. `docs standards migrate` leaves it for this warning |
| `KW-DOC-SKILL-006` | Error | A technology or role is named `skills`, which is the pool folder's name |
| `KW-DOC-SKILL-007` | Error | A pool skill folder holds no `SKILL.md`, or holds one behind a symbolic link, which is not followed |
| `KW-DOC-SKILL-008` | Warning | A listed name is an on-demand skill Kyber-Weave no longer ships, and neither pool has it. The standard template now states its guidance: compare with `kyber-weave docs standards diff`, then remove the name |

### Configuration registry — `docs validate`

Reported only once a repository has adopted the registry: its `AGENTS.md` carries the
generated block, or it declared `config-reg` entries of its own.

| Id | Severity | Meaning |
|---|---|---|
| `KW-CONFIG-REG-001` | Error | A registry property names a path that does not exist |
| `KW-CONFIG-REG-002` | Error; Warning during the standards warning period | The properties the rendered `AGENTS.md` block publishes no longer match configuration. A block differing only in legacy `README.md` standard names is the warning period, and names `docs standards migrate` |

### Plan and todo lifecycle — `docs validate`

Reported only when the `plan-index` or `todo-index` registry property names a document in the corpus.

| Id | Severity | Meaning |
|---|---|---|
| `KW-DOC-LIFECYCLE-001` | Error | A `plan` document in the plans folder that the plan index does not reach by links inside that folder |
| `KW-DOC-LIFECYCLE-002` | Error | A `todo` document in the todo folder that the todo index cannot reach through links inside that folder |
| `KW-DOC-LIFECYCLE-003` | Error | A plan or specification still in its active folder — raised only by `docs validate --merge-ready` |
| `KW-DOC-LIFECYCLE-004` | Error | An archived entry the change touches without closeout evidence (`C0`–`C9`) — raised only by `docs validate --merge-ready` |
| `KW-DOC-LIFECYCLE-005` | Error | A task file (`<plan>.tasks.yml` beside a plan, `tasks.yml` in a specification folder) is left behind, under the active folders or under the archive — raised only by `docs validate --merge-ready` |
| `KW-DOC-LIFECYCLE-006` | Error | The plan index claims an open plan that does not exist: a table row with a Draft, Ready, In progress, Blocked or Review required status whose plan file is gone, or a sentence outside the table that restates a plan's status, such as `` `Plan` (Draft) `` |

### Plan closeout — `docs closeout`

| Id | Severity | Meaning |
|---|---|---|
| `KW-DOC-CLOSEOUT-001` | Error | The path is not an active plan: it does not exist, is not a `.md` file directly under the plans folder, or is the plan index |
| `KW-DOC-CLOSEOUT-002` | Error | The archive already holds a file with the plan's name |
| `KW-DOC-CLOSEOUT-003` | Error | The plan index is missing. (A missing archived plan inventory, or one without the `Plan / Status / Date / Archive Date / Canonical Docs / Goal` table, is created or completed by `--archive` instead of refused.) |
| `KW-DOC-CLOSEOUT-004` | Info / Warning | A step the command took or, without `--archive`, would take. Warning: `git add` could not stage the touched files |
| `KW-DOC-CLOSEOUT-005` | Error | `--date` is not `yyyy-MM-dd` |
| `KW-DOC-CLOSEOUT-006` | Error | The plan's `## Tasks` section still has unchecked numbered tasks (`- [ ] <id>`). Prose checklists elsewhere and fenced examples do not count. The documentation developer ticks every completed task before archiving, so an archived plan never records unfinished work as done |
| `KW-DOC-PLANREF-001` | Error | A plan or specification argument (to `docs closeout`, `docs tasks` or `arbiter plan`) matches more than one active file; the finding lists the candidates |

### Plan finalize — `docs finalize` and `docs_finalize_approved_plan_and_write_task_file`

| Id | Severity | Meaning |
|---|---|---|
| `KW-DOC-FINALIZE-001` | Error | The path is not an active plan file directly under the plans folder |
| `KW-DOC-FINALIZE-002` | Error | The plan's body status is neither Draft nor Ready |
| `KW-DOC-FINALIZE-003` | Error | No usable approval: missing, more than one line, over 300 characters, or an autonomous approval of a plan whose frontmatter says `autonomy: supervised` |
| `KW-DOC-FINALIZE-004` | Error | The plan has no `## Decisions` table, or a decision is still `OPEN`, or (supervised) `RECOMMENDED`; under autonomy a `RECOMMENDED` decision is accepted |
| `KW-DOC-FINALIZE-005` | Error | The task file cannot be written from the plan, or the finalized plan, index or task file fails validation (every change is undone); also a Ready plan whose task file is not current |
| `KW-DOC-FINALIZE-006` | Info / Warning | A step taken. Warning: `git add` or the commit of the plan, its task file and the plan index failed |
| `KW-DOC-FINALIZE-007` | Error | `--date` is not `yyyy-MM-dd`, or `--approval-mode` is not `autonomous` or `supervised` |
| `KW-DOC-FINALIZE-008` | Error | Files other than the plan, its task file and the plan index are staged, so they cannot be committed alone |

### Run delivery — `run deliver` and `docs_push_run_branch_and_open_draft_pull_request`

Every Error refuses before anything leaves the machine and changes nothing, except `-006` and `-007`, which come after the push or the commit of a staged plan archive; calling again is safe after either. See [ADR 0081](../adr/0081-the-conductor-delivers-a-run-through-one-docs-tool.md).

| Id | Severity | Meaning |
|---|---|---|
| `KW-DELIVER-001` | Error | No summary, a summary over 1,000 characters, or a title that is not `<type>(<scope>): <summary> [<harness>]` with the run's harness once, at the end |
| `KW-DELIVER-002` | Error | Not a run branch: detached `HEAD`, a branch not named `[<owner>.<agent>.]<harness>/<type>/<slug>`, no run record naming its base, the base or default branch itself, or no history shared with the base |
| `KW-DELIVER-003` | Error | Uncommitted changes outside the plans and archived-plans folders (the scratch folder is ignored), or the commit of a staged plan archive failed |
| `KW-DELIVER-004` | Error | A plan this branch added is not archived yet, the branch archived several plans and none was named, or the named plan is not one it archived |
| `KW-DELIVER-005` | Error | The origin remote is not on github.com (Azure DevOps included), or the GitHub CLI is missing or not signed in. The conductor's fallback keys on this id: dispatch the delivery agent with the `kw-create-pull-request` skill |
| `KW-DELIVER-006` | Error | The push was refused; it is never forced |
| `KW-DELIVER-007` | Error | `gh` could not list, create, update or read back the pull request, or an open pull request from the branch targets a different base (left for a person) |
| `KW-DELIVER-008` | Info / Warning | A step taken. Warning: the pull request read back with a different title or description than was sent |

A plan whose closeout evidence is incomplete is reported with `KW-DOC-LIFECYCLE-004` and nothing is moved. One run reports every missing condition (`C1`–`C10`) as its own finding, with every unmapped id named and an example row or line as the hint, together with any index problem. `C10` is the archived plan's own `## Tasks` section: a numbered task still unticked means the plan records undelivered work, and the merge gate reads the archived copy so an archive moved by an older build is still caught.

### Plan task files — `docs validate` and the docs MCP validate tool

A plan's task file is the tracked file `kyber-weave docs tasks <plan> --write` derives at finalization so the conductor can
dispatch without reading the plan: `docs/plans/<plan>.tasks.yml` beside the plan. The command writes the schema version, plan path, execution digest and every task entry (kebab-case `id`, `capabilities`, `depends-on`, `files`, `session`, `prompt`, and `role` only when the plan task carries an explicit `Role:`, `Agent:` or `Specialist:` line); `capabilities` is the task's `Capabilities:` line, or an older plan's `Skills` names; `--check` exits `1` and names each difference. Nobody writes the file by hand, and every finding below names the command that fixes it, or the plan line to add first. (The merge-time rule
`KW-DOC-LIFECYCLE-005` also covers `<spec-folder>/tasks.yml` inside a specification.) The plan stays the
authority, so every rule here is a disagreement between the file and the plan it sits beside, or a prompt
that cannot be acted on, or a leftover copy of the file. All seven run in `docs validate` and in `docs_validate_governed_document_schema`, not
behind a flag, because the orchestrator has the docs tools and no shell. Rules `-001` to `-006` also check a specification's `<spec-folder>/tasks.yml` against its `tasks.md`; its `plan` field holds that path, and a specification is Ready for `-006` when `tasks.md` carries the spec Ready line.

| Id | Severity | Meaning |
|---|---|---|
| `KW-DOC-TASKS-001` | Error | The file is not the JSON this build reads, or declares a schema version it does not read |
| `KW-DOC-TASKS-002` | Error | The file's plan, tasks, files or dependencies disagree with the plan's or specification task list's |
| `KW-DOC-TASKS-003` | Error | The execution digest is stale: the plan moved after the file was written. A status or Decisions edit does not move it; a task edit does. Run `kyber-weave docs tasks <plan> --write` after the last plan edit (or on `<spec-folder>/tasks.md` for a specification); never type a digest |
| `KW-DOC-TASKS-004` | Error | A prompt carries no command, or no acceptance criteria. `docs tasks` also reports it, for the plan task, naming the line to add (`Command: ` backticked program and argument, `Acceptance criteria: ...`, or `Capabilities: ...` when the task says neither what abilities it needs nor which agent runs it) |
| `KW-DOC-TASKS-005` | Error | A prompt tells the worker to open a plan, specification or todo — the authoring-time half of `KW-ARB-PLANREAD-001` |
| `KW-DOC-TASKS-006` | Warning | A Ready plan or specification task list has no task file beside it. Advisory: it never fails a merge, because every plan or specification task list sits in that state until its architect or product-owner writes one. A plan whose frontmatter says `task-file: none` never raises it; a task file that exists beside such a plan is still checked by the other rules |
| `KW-DOC-TASKS-007` | Error / Warning | A copy of a task file left in the plans folder under another name, such as `<plan>.tasks.yml.new` or `.tmp`, with or without its plan beside it. The name selects the file and its content decides: its top-level YAML keys must include the task file's `execution-digest`, or `schema-version` beside `plan` or `tasks` (a file that cannot be read is reported). Error for a copy. Names ending in `.tasks.yml` are `KW-DOC-LIFECYCLE-005`'s. Warning, same code, when `plan-index` names no plans folder (a root-level file), because nothing was checked, and when a plans subfolder cannot be read |
| `KW-DOC-TASKS-008` | Warning | A task's packet cannot carry content it depends on: it cites a decision with no row in the plan's Decisions table, refers to the test contract with no row for the task, or cites more plan content than the 6,000-character packet budget (the finding names what was left out). The hint gives an example row to add |
| `KW-DOC-TASKS-009` | Warning | A task says "see above", "as described in the plan" or the like without naming a decision, contract row or section the packet carries. A worker cannot open the plan, so the detail must be stated in the task or cited by id or heading |
| `KW-DOC-TASKS-010` | Retired | Formerly: a test-authoring task ordered before the task that creates the production file its tests name. Retired 2026-11-13: one worker writes a test-first task's tests and code ([ADR 0076](../adr/0076-test-first-is-one-worker-per-task.md)) |
| `KW-DOC-TASKS-011` | Warning | `docs tasks --check` only, when a model key is configured (skipped with an info line otherwise): the Arbiter model, asked once per packet, answers with at least 0.8 confidence that a developer reading only the packet lacks the files, behaviour, tests or command. The finding names the missing element |
| `KW-DOC-TASKS-012` | Info | `docs tasks` (write and check): an entry in a task's files that is not a repository path (a URL, a call such as `page.goto('/')`, a route like `/api/drivers`, or a pattern with no folder name before its wildcard) was left out of the task's file scope. The message lists what was dropped. The overlap check and diff attribution use the kept entries only. The entry's text alone decides: whether the path or its folder exists yet makes no difference, so the same plan always gives the same file list |
| `KW-DOC-TASKS-013` | Error | `docs tasks` (write, check and preview) and the finalize step: a task's files name a path under the scratch folder `.agent_scratchpad/`. That folder is git-ignored and every worker may write there, so it is never a task's file scope, and no task file is written. The message lists the entries to take out of the task's Files list |
| `KW-DOC-TASKS-014` | Warning | The task file is in the JSON form an older release wrote (hint names `--convert`), or declares schema version 1 (hint names `--write`). It is read for two minor releases. |
| `KW-DOC-TASKS-015` | Error | A task entry's `Difficulty:` is not `easy`, `medium` or `hard`. |
| `KW-DOC-TASKS-016` | Error | A task entry's `Technology:` names a technology `ontology.technologies` does not declare; the finding names the declared list. |
| `KW-DOC-TASKS-017` | Error | A task entry's `Technology:` names more than one technology; split it into one task per technology with a dependency between them. |
| `KW-DOC-TASKS-018` | Error | Under the `tiered` worker roster, a developer task has no `Technology:` line; a documentation or delivery task, and a task that names an agent the removal deleted, needs none. |
| `KW-DOC-TASKS-019` | Warning | The task file records a `worker-roster` value that is not `tiered`: the retired `technology`, or a value this build does not know. There is one roster, so the file is read as `tiered` and needs a `Technology:` line on every task a developer agent will do; `kyber-weave docs tasks <artifact> --write` rewrites it under the roster in use. |
| `KW-DOC-TASKS-020` | Error | `docs tasks --write` only, with a decision model configured: the model, judging the task by the shipped rubric in `products/kyber-squad/shared/difficulty-rubric.md`, answered `not-agreed` at 0.8 confidence or more about the difficulty the architect wrote. The rating is never changed; the finding names the task and the hint says to re-rate it by the rubric, or to keep the rating and add a Decisions row `<task id> difficulty` that says why. A plan whose Decisions table already has that row gets no finding, so the architect answers each disagreement once. `--write` prints one info line per task, `<task id> difficulty <value>: agreed\|not-agreed (confidence x)\|unchecked`. |
| `KW-DOC-TASKS-CLI-002` | Error | `docs packet` with no `--plan`: several plans are Ready or In progress (the finding lists each; pass `--plan <one of them>`), or none is in this checkout and no other git worktree of the repository has an active plan with the task (the finding names the directory searched), or several worktrees do (the finding lists each `cd <worktree> && kyber-weave docs packet <id>`). A worker with none reports the finding and stops |
| `KW-DOC-TASKS-CLI-003` | Error | `docs packet`: the task id matches no task, or several. The finding lists the plan's task ids. Ids are accepted as `T1`, `t1`, `task 1`, `Task-1` or `1` |
| `KW-DOC-TASKS-CLI-004` | Error | `docs packet`: the task file is missing or no longer matches its plan (the stale-digest and difference findings are printed with it). No packet is printed; run `kyber-weave docs tasks <plan> --write` and again |
| `KW-DOC-TASKS-CLI-005` | Error | `docs packet --prior-results <file>`: the file cannot be read |

`KW-DOC-TASKS-007` walks the plans folder recursively, skips any `archive` folder, and reads the file system rather than git, so an untracked or git-ignored copy counts.

`KW-DOC-LIFECYCLE-005` in the table above is the merge-time half: the commit that archives a plan
removes the file, and the walk looks under the archive too, so a specification folder that carried
its `tasks.yml` into the archive is caught rather than kept as dead weight.

### Drift — `docs drift`

| Id | Severity | Meaning |
|---|---|---|
| `KW-DOC-DRIFT-001` | Error / Critical | `code-refs` symbol unresolved. Critical when the index itself is missing. |
| `KW-DOC-DRIFT-002` | Error | `api-endpoints` route matches no indexed route |
| `KW-DOC-DRIFT-003` | Warning | `source-root` exists but nothing beneath it is indexed |
| `KW-DOC-DRIFT-004` | Error | The CodeGraph index is older than the code; unresolved references are reported once instead of one by one. Run `codegraph sync .` |

### Analysis — `docs integrity-check`

| Id | Severity | Meaning |
|---|---|---|
| `KW-DOC-ANALYSIS-001` | Info / Warning | Duplicate cluster. Pending near duplicates inform; exact or high-confidence confirmed duplicates warn. |
| `KW-DOC-ANALYSIS-002` | Info / Error | Potential conflict. Only a high-confidence imported conflict verdict errors. |
| `KW-DOC-ANALYSIS-003` | Warning | Ambiguous terminology not fully explained by approved scoped senses. |
| `KW-DOC-ANALYSIS-004` | Operational Error | Malformed, nested, unknown, or cross-boundary ignore markup. |
| `KW-DOC-ANALYSIS-005` | Warning | CodeGraph unavailable; document relationships and bounded lexical search continue. |
| `KW-DOC-ANALYSIS-006` | Warning / Operational Error | Embeddings unavailable: warning in `prefer`, error in `required`. |
| `KW-DOC-ANALYSIS-007` | Operational Error | The lines changed since `--base` cannot be read from git: unknown ref, shallow checkout, or no git. |

### Review and managed glossary

| Id | Severity | Meaning |
|---|---|---|
| `KW-DOC-REVIEW-001` | Operational Error | Verdict bundle is invalid/stale, or safe atomic persistence is unavailable. |
| `KW-DOC-GLOSSARY-001` | Operational Error | Configured managed glossary has invalid structure, status, definition, or scope. |

Analysis findings respect `docs integrity-check --fail-on`; operational errors always return
non-zero. See [analysis and review](../docgraph/analysis.md) for classifier and lifecycle
details.

### MCP wiring — `docs init`, `docs mcp-wire`, `docs mcp-unwire`, `docs mcp-migrate`

Emitted by the wiring check `docs init` runs, by the two repair verbs, and by the rename
migration. `001`–`004` report a repository's wiring state and never change `docs init`'s exit
code; `005` and `006` are refusals of an operation an operator explicitly requested, and exit 1.
`007` reports a proven old server key the migration can rename, `008` reports an old key that is
not provably this product's and is therefore left alone, and `009` is the migration's refusal.
See the [MCP runbook](../docgraph/mcp-runbook.md#checking-and-wiring).

| Id | Severity | Meaning | Hint |
|---|---|---|---|
| `KW-MCP-WIRE-001` | Warning for a `required` server, Info for a `recommended` one | A declared server is not wired for an in-play harness, or its file could not be read — including a configuration that is a symbolic link, which is not read at all, and one this process may not inspect, which is reported as a gap because a denied file cannot be told from an absent one | `kyber-weave docs mcp-wire --target <harness>`; for a server still wired under a retired key, `docs mcp-migrate` — the wire command would refuse that file rather than add the entry beside the old one; for a harness the repair does not write, a linked configuration, or a file this process may not inspect, the file to fix, the link to replace, or the permission to grant — by hand, because a repair would be refused the same way |
| `KW-MCP-WIRE-002` | Warning for a `required` server, Info for a `recommended` one | A wired entry's launch command differs from the declaration, once the harness's own spelling of the repository root (`${workspaceFolder}` for VS Code, `.` elsewhere) is allowed for; the line names both. Never fixable, so it is never offered as a repair | The edit that makes the entry run the declared command. On a writable harness the hint also quotes the wire command with the caveat that it refuses an entry that already exists, so the entry is edited — or deleted and re-added — by hand |
| `KW-MCP-WIRE-003` | Warning for a `required` server, Info for a `recommended` one | The wired entry's launch binary is not resolvable: a command name is looked up along `PATH` in order, and a command that names a path is resolved against the repository under inspection rather than the working directory | First-party: `kyber-weave update`, because the installation is broken. Third-party: the declaration's `install` text verbatim, or a manual pointer when it carries none — never an installation |
| `KW-MCP-WIRE-004` | Info | The harness is not in play, has no marker to detect it, or its configuration is repository settings rather than a file | `No action unless this repository uses <harness>`; where the repair may write it, the wire command, otherwise the Copilot settings and workflow-step pointer |
| `KW-MCP-WIRE-005` | Error — `docs mcp-wire` only | The target was refused and nothing was written to it: malformed or foreign document, an entry with the same server name already present, a harness the repair does not write, an absent binary, a configuration that is a symbolic link — refused before the read, so not one byte of the target is opened — a configuration this process may not inspect, a configuration that still holds a proven retired MCP server key, and a receipt record that could not be persisted | The file and the reason, plus the snippet to paste for a snippet-only harness, the install repair for an absent binary, or the receipt path and its write failure; a file that still holds a proven retired key is pointed at `docs mcp-migrate`, because the rename is what the file needs, not a second entry |
| `KW-MCP-WIRE-007` | Warning | A proven old MCP server key is present: the entry launches the shipped binary with the argument it needs, so the rename is mechanical. Emitted by the wiring check and by `docs mcp-migrate`, which renames the key's bytes and leaves every other byte as it stands; when the new key is already present with the same launch, the old member is removed byte-exact and reported as a removed duplicate | `kyber-weave docs mcp-migrate` |
| `KW-MCP-WIRE-008` | Info | An old key is present but not provably this product's — no launch proof, another program's binary, or the right binary with the wrong argument — so it was left exactly as it stood. Also the report for a harness no tool writes: Codex, ZCode, and the Copilot repository settings, whose configuration is either snippet-only or repository settings | The manual edit, or the snippet to paste, naming the key and the command it should carry |
| `KW-MCP-WIRE-009` | Error — `docs mcp-migrate` only | The target was refused and zero bytes were written: a slug the catalog does not know, a configuration that is a symbolic link (refused before the read), one this process may not inspect, a malformed or foreign document, an old and a new entry present whose launches differ, a root that is the operator's home directory (refused before the first read, so not one byte of the file is opened), or a receipt record that could not be persisted. The two differing entries are both shown | The file and the reason, both conflicting entries where that is the cause, the repository root to name instead of the home directory where that is the cause, or the receipt path and its write failure |
| `KW-MCP-WIRE-006` | Error — `docs mcp-unwire` only | Removal was refused: no receipt record for the file, a file that is gone, a current digest that differs from the receipt's post-write digest, a file that is a symbolic link — refused ahead of the receipt lookup — or a file this process may not read. A file still holding the receipt's pre-write digest is the other case, an interrupted write rather than drift, and is reported without a refusal | The receipt path, both digests, and the choice to make by hand — the removal never restores over a later edit; for a denial, the permission to grant |

`docs init` prints the hint beneath a finding so it can be copied, with one exception: a
not-detectable line is advice about a harness nobody claimed to use, so its hint is withheld.
The Copilot coding agent is the exception to that exception — its configuration is repository
settings rather than a file, so its hint *is* its report and is printed, while every other
undetectable harness still reports one `info` line and nothing more.

## Skills — [Skill governance](../context-hygiene/skills.md)

| Id range | Tier | Meaning |
|---|---|---|
| `KW-SKILL-SPEC-001`…`-012` | Spec | Agent Skills open-format conformance. Mostly errors; `-007` and `-009` warn, `-010` informs. |
| `KW-SKILL-LINT-001`…`-006` | Routing | Description quality dimensions that reduce routing reliability |
| `KW-SKILL-LINT-007` | Routing | Description is an action summary rather than a trigger specification (Warning) |
| `KW-SKILL-LINT-008` | Routing | Description contains excessive filler phrases or unrouted verbosity (Warning) |
| `KW-SKILL-LINT-010` | Routing | **Name collision** — the only error in this tier |
| `KW-SKILL-LINT-011` | Routing | Description overlap between two skills |
| `KW-SKILL-REVIEW-001` | Review | Skill/agent review verdict payload is malformed or invalid (Error). Emitted by the review exchange; no CLI verb invokes it today. |

### Skill security — `skill scan`

| Id | Meaning |
|---|---|
| `KW-SKILL-SEC-001` | Ignore-previous-instructions |
| `KW-SKILL-SEC-002` | Disregard-guidelines |
| `KW-SKILL-SEC-003` | System-prompt override |
| `KW-SKILL-SEC-004` | Persona hijack |
| `KW-SKILL-SEC-005` | Exfiltration phrasing |
| `KW-SKILL-SEC-006` | HTML comment concealment |
| `KW-SKILL-SEC-007` | Base64 blob |
| `KW-SKILL-SEC-008` | Sandbox bypass |
| `KW-SKILL-SEC-010` | `curl \| sh` |
| `KW-SKILL-SEC-011` | `wget \| sh` |
| `KW-SKILL-SEC-012` | `eval` of base64 |
| `KW-SKILL-SEC-013` | Destructive command |
| `KW-SKILL-SEC-014` | Bundled script could not be read, so it was not scanned |
| `KW-SKILL-SEC-020` | AWS key |
| `KW-SKILL-SEC-021` | GitHub token |
| `KW-SKILL-SEC-022` | Private key |
| `KW-SKILL-SEC-023` | Slack token |
| `KW-SKILL-SEC-024` | OpenAI key |
| `KW-SKILL-SEC-025` | Password assignment |
| `KW-SKILL-SEC-030` | Missing author |
| `KW-SKILL-SEC-031` | Missing version |
| `KW-SKILL-SEC-032` | Missing license |

## Agents — [Agent harness governance](../context-hygiene/agents.md)

| Id | Severity | Meaning |
|---|---|---|
| `KW-AGENT-SPEC-001` | Error | Missing name |
| `KW-AGENT-SPEC-002` | Error | Missing description |
| `KW-AGENT-SPEC-003` | Error | Missing instructions |
| `KW-AGENT-SPEC-004` | Error | Broken file reference |
| `KW-AGENT-SYNC-001` | Error | Role not present in every harness |
| `KW-AGENT-SYNC-002` | Error | Instruction drift between harness copies |
| `KW-AGENT-LINT-001` | Info | Routing score too low (< 50/100) |
| `KW-AGENT-LINT-002` | Warning | Agent description is an action summary or lacks trigger conditions |

### Agent security — `agent scan`

`KW-AGENT-SEC-001`…`-008`, `-020`…`-025`, `-030`…`-032` mirror the skill security codes
above, one-for-one. Both come from the same
[instruction-surface engine](../context-hygiene/security-scanning.md); the prefixes differ
only so hosts can gate the two artifact classes at different severities.

## Code review — [the review council](../code-review/architecture.md)

The verdict tier is the one place in the product where a rule decides something a model
proposed. `review verdict` computes the outcome from the council's findings and the gate
results by fixed rule, so the same inputs produce the same verdict every time and each
decision names the id that made it.

### Verdict — `review verdict`

| Id | Severity | Meaning |
|---|---|---|
| `KW-REVIEW-001` | Warning | A finding arrived without an excerpt, evidence, or a failure scenario, and was dropped |
| `KW-REVIEW-002` | Info | A finding fell below the configured confidence floor |
| `KW-REVIEW-003` | Info | A finding was removed by an active suppression |
| `KW-REVIEW-004` | Warning | A suppression passed its expiry and no longer applies |
| `KW-REVIEW-005` | Error | A blocking gate failed |
| `KW-REVIEW-006` | Error | A surviving critical finding |
| `KW-REVIEW-007` | Error | Surviving major findings reached the blocking threshold |
| `KW-REVIEW-008` | Retired | Formerly: A changed path is reserved for human review by policy. Retired 2026-11-02. |
| `KW-REVIEW-009` | Retired | Formerly: The diff exceeds the reviewable size ceiling. Retired 2026-11-02. |
| `KW-REVIEW-010` | Warning | Measured coverage is below the declared floor |
| `KW-REVIEW-011` | Retired | Formerly: No reserved paths are declared, so nothing can escalate on path alone. Retired 2026-11-02. |
| `KW-REVIEW-012` | Warning | A coverage floor is declared but no coverage report was produced |

The Review Council verdict is strictly binary: `0` (`APPROVE`) or `1` (`REQUEST_CHANGES`).
Former rules `-008`, `-009`, and `-011` are retired in place and no longer escalate to a
human review verdict. `-010` and `-012` never block — a verdict driven by a coverage number
rewards padding that number, and a missing report is the same class of signal rather than a
failed gate.

### Gates — `review gates`

| Id | Severity | Meaning |
|---|---|---|
| `KW-REVIEW-020` | Warning | No gates are declared, so the review has no executed evidence |
| `KW-REVIEW-021` | Info | A gate passed |
| `KW-REVIEW-022` | Error / Warning | A gate failed. Error when blocking, warning otherwise. |
| `KW-REVIEW-023` | Error | A findings or gate document could not be read: missing, empty or blank, malformed, an object the command reads that spells one name twice ignoring case (`severity` and `Severity`, or `failure_scenario` and `failureScenario`) or repeats a name exactly (the object's path and both spellings are named; an exact repeat is refused by the JSON parser, which names the file only), a `null` element in any list at any depth (a `null` inside a property the command does not know is tolerated), a finding whose `severity` is a number or not one of the severity names (matched in any letter case, so `"MAJOR"` is accepted) or whose `confidence` is not a JSON whole number from 1 to 10 (a float such as `9.0` or `1e1`, or a numeric string such as `"9"`, is refused), or a finding with no `id`, `lens` or `file` (or a gate result with no `id` or `summary`); the file is named. `review verdict` also reports here a path-taking argument given an empty value (`[path]`, `--config`, `--seats`, `--findings`, `--gates`, `--prior`, `--out`), `--seats` with `--findings`, and a `--seats` path that is missing, a file, or a symlink loop ("Seat folder not found"; a folder that exists but cannot be listed is `KW-REVIEW-040`) |
| `KW-REVIEW-024` | Info / Error | The computed verdict. Info on approve, error otherwise. |
| `KW-REVIEW-025` | Error | A review report could not be written (`--out`) |
| `KW-REVIEW-026` | Info | A gate does not apply to this change: no changed path matched its `applies-when.paths` or `include`, or its `os` does not match the host, so it was not executed |
| `KW-REVIEW-027` | Error / Warning | No task gate resolves for the named agent: the task's technology and its parent declare nothing under `review.technology-gates`, and the agent and the technology agent the shipped map names declare nothing under `review.task-gates`, so its change has no executed evidence (`--agent`). Error when the task names a technology, warning when it names none. |
| `KW-REVIEW-028` | Error | The changed set, `--task` slug, or a `{changed}`, `{task}` or `{tests}` expansion was refused or could not be resolved; nothing ran. Council refusals (`--base`, `--paths`) exit `1`; `--task` or `--fix` without `--agent` is a client-input error (exit `2`) |
| `KW-REVIEW-029` | Warning | A task gate's `fix` command failed. The verify command still decides the gate (`--agent --fix`) |
| `KW-REVIEW-033` | Error / Warning | A gate never started: its program could not start, its working directory does not exist, or a full-suite gate was refused without `--council` outside a terminal (the other gates still run; exit `1`). Error when blocking, warning otherwise. |
| `KW-REVIEW-034` | Info | The changed set is unknown, so gates with `include` ran unscoped. Fetch the full history, or name a base that exists with `--base`. |
| `KW-REVIEW-038` | Info / Warning | The CodeGraph index of the tree under review, prepared before any gate starts. Info: it was created or synced. Warning: it could not be prepared; run `kyber-weave doctor --ensure <tree>`. The gates still run, because a review is a read-only run. A repository without governed docs is not checked. |
| `KW-REVIEW-039` | Warning | A gate was NOT RUN to a result: its own `timeout-seconds` stopped it, or the council deadline (`review.council-deadline-seconds`) stopped it or passed before it started. What it checks is unverified. `review gates` reports it only under `--deadline`, and then leaves it out of the exit code; without `--deadline` a timed-out gate is `KW-REVIEW-022` as before. `review verdict` always treats a timed-out or deadline-cut gate as NOT RUN: it neither requests changes nor raises the risk grade for it. Re-run it alone with `--gate <id>` |
| `KW-REVIEW-040` | Error | The `review verdict --seats` folder could not be listed, a seat output file in it could not be read, or a seat file declares `NO FINDINGS:` or `SKIPPED:` and also holds a seat-schema key followed by a colon anywhere else in the file: at any indent, after any prose, inside or outside a fence, in any letter case, bare or quoted, at a line start after an optional `- `, or after `{`, `,` or a table's `|`. Fail closed: a false refusal costs a re-run, a dropped finding is never acceptable. Prose, a Markdown table, the closing lines and bullets naming no schema key (`- **Checked:**`, `- note: x`) stay allowed. The file, the reason, and the line and column are named; nothing is computed (exit `1`) |
| `KW-REVIEW-041` | Error / Warning / Info | Lens coverage. Error: a catalogue lens has no seat file, no `--not-seated <lens>=<reason>` and no `--prior` coverage; the lenses are named (exit `1`). Error: a `--not-seated` value names no catalogue lens or has no `=<reason>` (exit `1`). Info: a lens was not seated, with its reason, or was carried from the prior cycle. Warning: a seat file that is not a catalogue lens (its findings are kept; `reviewer.md`, the reviewer's own seat, is exempt), or a folder entry that cannot be a seat (a directory named `<x>.md`, a file named `.md`, a dotfile, or a name that is not a lowercase lens id), which is named and ignored |
| `KW-REVIEW-042` | Info / Error | `--drop <id>=<reason>`. Info: the finding was dropped by the reviewer, and the reason is recorded. Error: `--drop` names no finding, or its value has no `<id>=<reason>` form (exit `1`). No option changes a severity or confidence; only a host severity override does (`KW-REVIEW-057`) |
| `KW-REVIEW-043` | Info / Warning | A finding cites a line that is not in its file: beyond its end, or below 1. Info: it was moved to the one line equal to its excerpt's first non-blank line, or its file is missing, outside the repository or unreadable, so the line was not checked (one line per file). Warning: no single line matches, so it was dropped. A line inside the file is never moved |
| `KW-REVIEW-044` | Warning | A seat that reported findings or no findings wrote no `Discovery:` line, read files directly with no code index lookup and no `Index fallback:` line, named an `Index fallback:` mode the seat contract does not define, or wrote two different `Index fallback:` lines (both named; the first is kept). Never a verdict input |
| `KW-REVIEW-045` | Warning | `review verdict --findings` read a hand-built findings file, which skips the lens coverage check. Use `--seats` |
| `KW-REVIEW-046` | Info | The accepted critical and major finding ids, the refutation candidates. Listed only when no blocking gate that ran to a result failed |
| `KW-REVIEW-047` | Warning | The `correctness` seat reported findings or `NO FINDINGS:` and wrote no readable `Input sites: N traced, M files with none` line, so its tracing of hostile inputs per parse site is unrecorded. A `SKIPPED` seat is exempt. Raised whenever that seat reported findings or `NO FINDINGS:`, because the seat folder carries no changed paths. A coverage note: never a verdict input |
| `KW-REVIEW-048` | Info | `review verdict --prior`, or a verifier-cycle `review gates --council` run, carried a gate's earlier passing result because this cycle's gate report had none and no file matching its inputs changed since that cycle's `head` |
| `KW-REVIEW-049` | Error | `review verdict --prior` found a blocking gate missing from this cycle's gate report that cannot be carried: it had not passed, or a file matching its `include` or `applies-when` paths changed since the cycle that last ran it. The message names every outstanding gate and the one `review gates --council --out <this cycle's gates.json>` command that runs them all |
| `KW-REVIEW-050` | Error | `review verdict --prior` was given a cycle folder that does not belong to this change: it recorded no branch, base and head (`cycle.json`), its branch or base is not this change's, or its head is not an ancestor of `HEAD`. Carrying its gate results or lens coverage would let a folder from another run stand in for this review. Pass the folder this review's own gate run wrote, or leave `--prior` out for a first cycle |
| `KW-REVIEW-051` | Info | `review gates --agent --red` accepted the task's gate runs as RED evidence: tests ran and failed, or every failing gate failed only on missing-symbol compiler errors in the task's own files (a path the compiler prints relative to the gate's folder matches on a path-segment boundary), or no selected gate runs tests and every gate passed (`not applicable`). The message is the `RED_EVIDENCE:` summary, listing the missing symbols or the failing tests and the assertion; the report is the proof, and the line does not go into the completion digest |
| `KW-REVIEW-052` | Error | `review gates --agent --red` rejected the runs: a gate failed for a reason other than a missing symbol in the task's files (the message quotes up to three errors, each with its file; an unused-using style error beside a missing symbol is a consequence of it and does not count), or every test passed, or no gate ran a failing test while at least one selected gate runs tests. The hint names the two valid RED shapes |
| `KW-REVIEW-054` | Warning | `review verdict`: a seat file carries `Budget reached, not examined: <what>`, so that seat stopped at its `arbiter.seat-budget` and the named part of its lens was not examined. A coverage note for the report's Council coverage: never a verdict input |
| `KW-REVIEW-055` | Info | `review verdict` and `review verdict --candidates`, with a decision model configured: a finding merged as a duplicate (`KW-ARB-DUP-001`), a `minor` finding dropped as a nitpick (`KW-ARB-NITPICK-001`), a refutation candidate whose claim the cited code confirmed (`KW-ARB-CLAIM-001`, so no refuter is listed for it), an advisory severity note (`KW-ARB-SEVERITY-001`, not asked of a finding a host override graded), and one `decision model:` summary line; a severity override the model matched (`KW-ARB-OVERRIDE-001`) is a `KW-REVIEW-057` line. Never printed without a configured model |
| `KW-REVIEW-056` | Info | `review verdict`: what the fix round takes and what becomes follow-up work, one line each. `fix:` names every failed blocking gate and every finding at or above `review.policy.fix-level` (default `minor`; each level includes the ones before it); an APPROVE with a `fix:` line still gets a fix round, and the loop repeats with a verifier cycle until a cycle has none. `open:` replaces `fix:` when a cap (5 cycles, or 3 in a row without a drop in the findings to fix) stopped the loop; those go to human review. `follow-up:` names each finding below the fix level and each finding dropped as `pre-existing debt` or `pr note`, including a plan objection and a hardening outside its cycle schedule (`KW-REVIEW-063`); the conductor lists them in the pull request and creates a todo only when a person asks. A closing `fix round:` line names the fix level and says `fix these, then run a verifier cycle`, `review clean: proceed to archive`, or which cap stopped the loop. |
| `KW-REVIEW-053` | Warning | `review gates --agent` (without `--red`): a gate failed only on missing-symbol compiler errors in files the task did not change, so sibling RED tests name symbols no task has created yet. The message is the exact `NOT VERIFIED: <command> — sibling RED tests reference symbols no task has created yet: <symbols>` line to report |
| `KW-REVIEW-057` | Info / Warning | `review verdict`: a host severity override (a row of the review guidance's `Severity overrides` table) applied to a finding. Info: `'<id>': severity set by host override <row> (<seat severity> → <row severity>; cited by the seat …` or `matched by decision model, confidence x)`; the overridden severity is the one the verdict rules, fix-level routing and loop counts read, and `findings.json` records `override`, `overrideSource` and `seatSeverity`. Warning: a seat cited an id no row has; the seat's severity stands |
| `KW-REVIEW-058` | Error | `docs validate`: a severity-override row's severity is not `critical`, `major`, `minor` or `nitpick` (a finding is suppressed through `review.policy.suppressions`, not here). The row is left out at review time |
| `KW-REVIEW-059` | Error | `docs validate`: two severity-override rows share an id (ignoring case); the first is kept |
| `KW-REVIEW-060` | Error | `docs validate`: a severity-override row's `Applies to` names something that is neither a review lens nor a technology (a shipped review reference or a row of the guidance's technology map). The row is left out at review time |
| `KW-REVIEW-061` | Error | `docs validate`: a severity-override row has no finding class, or the table has no `Finding class` or no `Severity` column. Such rows are left out at review time |
| `KW-REVIEW-062` | Warning | `docs validate`: advisory. A severity-override row grades below `critical` a class whose wording matches a sentence in a shipped lens file that grades it `critical`. A word-overlap match, so it can miss or over-match; the row applies either way, because the host owns the grading |
| `KW-REVIEW-063` | Info / Warning | `review verdict` kind routing. Warning: a finding's seat wrote no `kind`, so it is read as a defect. Info: a finding was dropped by its kind and this cycle's schedule — a `plan-objection` (`pr note: plan objection: <basis or "no basis quoted">`), or a `hardening` outside the schedule (cycle 1 keeps a major or critical one the fix level would take, cycle 2 only a critical one, cycle 3 and later none; `pr note: hardening outside the cycle <n> schedule`). A `security` lens finding is always a defect. A drop is follow-up work (`KW-REVIEW-056`), never a fix round or a fix count. Info: the cycle number could not be read from `--out`, `--gates` or `--prior`, so findings were routed as cycle 1 |
| `KW-REVIEW-066` | Error | `review gates` was given `--paths` and no gate would execute: every selected gate was skipped because none of those files matched its `include` or `applies-when.paths`, the host declares no `review.gates`, or no gate applies. Exit `1`, before any gate process starts. When `--out` names an existing report, a refusal updates that file through the same writer as a successful run: it drops stale results for every gate the caller requested (every `--gate` id on a recheck, every admitted gate on a broader refusal, or every result when no gate was admitted) and keeps unrelated results; a relative `--out` resolves against the invocation directory. A refused `--agent` run with explicit `--paths` clears every report path it would write: a custom `--out` (with or without `--task`), and the canonical passing report when `--task` names a slug and that path is not the same file as `--out`; each path gets the same `.trust.json` sidecar and empty-report rewrite as a council refusal before the file is trusted again (`KW-REVIEW-067` when a stale pass stays). An empty catalog with explicit `--paths` applies the same council rule. A run whose changed set came from git may skip every gate (`KW-REVIEW-026`) and still exit `0`. An empty `--paths` value or empty comma segment is `KW-REVIEW-028` (exit `2`); a comma always separates, so a file whose name holds a comma cannot be named with `--paths`. An `--agent` run whose agent resolves no task gates is `KW-REVIEW-027` |
| `KW-REVIEW-067` | Error | `review gates` explicit-scope refusal (`KW-REVIEW-066` on agent runs, or a council recheck refusal) emitted when the report rewrite failed, or the report still shows a pass that this or an earlier refusal invalidated. The hint says when the `.trust.json` sidecar beside the report could not be written either; that alone is no finding, because the rewritten report shows no stale pass. The sidecar lists the invalidated gate ids, and an empty list stands for every gate. A later retry that cannot write the sidecar leaves the prior refusal state intact. Delivery, `gate.report.agrees`, `review verdict --gates` and the next review cycle treat a present unreadable or refused sidecar as untrusted (not absent). The sidecar is removed after a **verified** report write, when every pass it covers comes from the run that wrote the report. A run never removes an unreadable sidecar: remove it by hand after a good run. When neither the sidecar nor the report can be updated, consumers fail closed only if the sidecar was written earlier — there is no other durable invalidation channel |

### Duplicates — `review duplicates`

| Id | Severity | Meaning |
|---|---|---|
| `KW-REVIEW-030` | Warning | No CodeGraph index was read, so duplicate detection did not run |
| `KW-REVIEW-031` | Warning | A set of symbols shares one normalized body |
| `KW-REVIEW-032` | Warning | The CodeGraph index disagrees with the working tree, so its clusters are stale |

### Suppressions — `review suppressions`

| Id | Severity | Meaning |
|---|---|---|
| `KW-REVIEW-036` | Error | A warning suppression the change added states no reason. The file, line and form are named, and `reason: <why>` on the same or the immediately preceding added line clears it |
| `KW-REVIEW-037` | Error | The change against the base ref could not be read, so no line was scanned. A failure rather than a pass, because a gate that cannot see the change has no evidence either way |
| `KW-REVIEW-064` | Warning | The change adds an AI-slop scanner ignore (`slopwatch-ignore`, `[SlopwatchSuppress]`, `slop-disable`, `@slop.ignore` or `@ignore(reason=…)`), or adds, edits or deletes a file under `.slopwatch/`, a `slop-scan.config.json`, a `slop-scan.baseline.json` or a `.slopconfig.yaml`. Listed whether or not a reason is given, for a reviewer to judge; it never changes the exit code |
| `KW-REVIEW-065` | Warning | An untracked file is larger than 10 MB or cannot be read, so none of its lines was scanned. The file may be a large binary, so it never changes the exit code |

### Structure rules and the skeptic — `review rules`, `review skeptic`

Described in [Code Skeptic](../code-review/code-skeptic.md).

| Id | Severity | Meaning |
|---|---|---|
| `KW-REVIEW-074` | Error / Warning / Info | A place breaks one of the project's structure rules. Error for a rule graded `critical` or `major`, a warning for `minor`, info for `nitpick`. Also info while the rule was made from the review guidance and its file is not committed yet. `--all` lists old breaches too, and then none of them fails the run |
| `KW-REVIEW-075` | Error | A rule file cannot be used, so none of its rules was checked. The message names the field. A rule that cannot be used is never skipped |
| `KW-REVIEW-068` | Warning / Info | Something for the person who keeps the rules: an exception that nothing needs, a rule that covers no file, a file that was not checked, no rules at all, a place in `review.skeptic.rule-sources` without a file, or guidance that changed since rules were made from it |
| `KW-REVIEW-069` | Warning | The change edits the rules, the settings or the guidance that it is judged by. With `--pull-request` the version of the base branch counts |
| `KW-REVIEW-070` | Error | The change against the base could not be read, so nothing was checked |
| `KW-REVIEW-071` | Blocks | The project has tests, and nothing proves that they passed on exactly this code. No model ran. Run the command in the message |
| `KW-REVIEW-072` | Blocks | The review could not start or go on: nothing changed, no intent was given and `--no-intent` was not either, a file it was given cannot be read, or the code changed since the review started |
| `KW-REVIEW-073` | Incomplete | A part of the review was not done. The line names the part |
| `KW-REVIEW-028` | Error | The `--base` ref or the path was refused before anything was read (client-input error, exit `2`) |

Only added lines are judged, so a committed suppression is never re-litigated. A suppression on a
context line clears nothing, and an empty change passes.

## Arbiter — [Kyber Arbiter](../kyber-arbiter/architecture.md)

All Arbiter rule and diagnostic ids are permanent: hosts tune shipped rules by id, and
receipts and logs key on them, so an id is never reused or renumbered.

### Shipped rules — `default-rules.yml`

| Id | Trigger | Step | Meaning |
|---|---|---|---|
| `KW-ARB-PLAN-001` | `delegate` | 0, then 1 | The dispatch names the plan or specification its work comes from. Step 0 allows a plan read with tasks; only a confident model `no-plan` escalates |
| `KW-ARB-SCOPE-001` | `delegate` | 0, then 1 | The work is one of the plan's tasks. Step 0 answers the file-scope answers, all allow; only a confident model `not-in-plan` escalates. The question is given the target's capability profile and reads a documentation closeout or impact review sent to a documentation-profile target as the plan's own closeout (`in-plan`) |
| `KW-ARB-SCOPE-002` | `delegate` | 0, then 1 | Delegation asks only for work the task describes, writing and running the task's own tests included; not asked when no plan task was found |
| `KW-ARB-READY-001` | `delegate` | 0, then 1 | Dependencies complete; files clear of work in flight. The in-flight overlap escalates at step 0, and an earlier served evaluation of the same plan task is never counted as overlap (a served decision is advisory); only a confident model `waiting` escalates for dependencies |
| `KW-ARB-OWNER-001` | `delegate` | 0, then 1 | Target is the specialist the task names in an older plan's Skills line; only a confident model `not-owner` escalates. A current plan names capabilities, so it answers `no-mapping` and allows ([ADR 0080](../adr/0080-plan-tasks-name-capabilities-and-the-conductor-chooses-the-agent.md)) |
| `KW-ARB-OWNER-002` | `delegate` | 1 | Roster specialist owning this task; shipped disabled, never blocks (the conductor chooses the agent, ADR 0080) |
| `KW-ARB-MODE-001` | Retired | — | Formerly: failing tests exist before an implementation dispatch in test-first mode. Retired 2026-11-13 with the RED/GREEN task split; see `KW-ARB-MODE-002` ([ADR 0076](../adr/0076-test-first-is-one-worker-per-task.md)) |
| `KW-ARB-MODE-002` | `delegate.returned` | 0 | In test-first mode the task gate's accepted `--red` report sits, older, beside the passing report the `TASK_GATE:` line claims. Every answer allows and is logged: `no-failing-run` (none, or only a later one) is recorded for monitoring, not a stop; standard mode, a documentation target, a task whose files are all test files and a `Not applicable` contract row answer `not-required`. A host may override the effect to `escalate` |
| `KW-ARB-ROSTER-001` | `delegate`, `investigate` | 0 | Target is in the caller's `delegates-to`. Judged only for a caller the catalog names with a `delegates-to` list; any other caller answers `no-roster`, which allows |
| `KW-ARB-RUN-001` | `delegate`, `delegate.planner`, `investigate` | 0 | A run is live for the repository before an orchestrator hands a specialist that writes files (`worker`, `documentation`, `architect`, `architect-copilot`, `architect-devin`, `product-planning`, `product-planning-devin`, `root-fixer`, or `root-fixer-copilot`) any work. `not-started` escalates and names `kyber-weave run start`; the run-start dispatch, `devops` and read-only targets are exempt, and unreadable evidence allows |
| `KW-ARB-PLANREAD-001` | `delegate` | 0, then 1 | The dispatch does not tell the worker to open a plan, specification or todo file; a documentation-profile target is exempt, and only a confident model `names-plan` escalates |
| `KW-ARB-DIFF-001` | `delegate.returned` | 0, then 1 | Delegation changed only files of its task's work, after the files of sibling dispatches in flight in the same working tree are set aside; what cannot be attributed allows. `out-of-scope` escalates at step 0; only a confident model `outside-task` escalates otherwise |
| `KW-ARB-GATE-REPORT-001` | `delegate.returned` | 0, then 1 | The worker ran the task gate. A report that contradicts the `TASK_GATE` claim (`disagrees`) escalates at step 0; a host that declares no `review.task-gates` entry for the returning agent gets a non-escalating `no-gates-declared` at step 0 (the documentation developer has no task gate); an unreadable line otherwise goes to the model, and only a confident `missing` escalates |
| `KW-ARB-PLANNER-001` | `delegate.planner` | 0, then 1 | The dispatch asks the planner for planning work. Step 0 recognises an exact marker with an in-directory or absent `PLAN_FILE`; only a confident model `malformed` escalates. The retired `plan-file-invalid` and `plan-file-outside-planning-dirs` answers are no longer produced (ADR 0072) |
| `KW-ARB-PLANNER-DIFF-001` | `delegate.planner.returned` | 0 | Planner wrote only plan, spec, and todo directories, after the files of sibling dispatches in flight in the same working tree are set aside; what cannot be attributed answers `unattributed`, which allows |
| `KW-ARB-CHECKOUT-001` | `delegate.returned`, `delegate.planner.returned`, `investigate.returned` | 0 | Did a dispatch to a specialist that writes files leave paths in the repository's canonical checkout while a live run works in a worktree of its own. Machine fact: git's diff of the canonical checkout against a snapshot taken at dispatch. `stray` escalates, lists the paths and asks for them to be moved into the run worktree and restored in the canonical checkout; no snapshot (no such run, or git unreadable) allows |
| `KW-ARB-READONLY-001` | `investigate.returned` | 0 | Read-only dispatch left the tree unchanged, after the files of sibling dispatches in flight in the same working tree are set aside; what cannot be attributed answers `unattributed`, which allows. An `implementation`- or `planner`-class target answers `not-read-only` (allow), except the `RUN-START: true` dispatch |
| `KW-ARB-LENS-001` | `lens.spawn` | 0, then 1 | Lens applies to this change; `correctness` and `test-adequacy` skip only on a non-empty, positively Markdown-only changed set. The step-1 question is asked by `review seats` before dispatch; the hook answers `asked-by-review-seats` from step 0 |
| `KW-ARB-QUOTE-001` | `lens.returned` | 0 | Finding excerpt present at its `file:line` |
| `KW-ARB-PREEX-001` | `lens.returned` | 0 | Excerpt inside a changed hunk; reads `finding.changed-lines`, so it answers `in-hunk` or `outside-hunk` (annotate) |
| `KW-ARB-CLAIM-001` | `refute.spawn` | 1 | Quoted code supports the finding's claim. Asked by `review verdict` before a refuter is sent; a confident `supports` sends none. The hook answers `asked-by-review-verdict` from step 0 |
| `KW-ARB-GATE-CORROBORATED-001` | `refute.spawn` | 0 | A failed gate already corroborates the finding |
| `KW-ARB-GATE-001` | `gate.select` | 0 | A changed path matches the gate's `applies-when.paths` |
| `KW-ARB-LENS-002` | `lens.spawn` | 0 | Is this lens one with nothing to judge in a change with no code in it? Answers: `no-code-change`, which skips the lens; any other result is `undecidable`, which allows. Every changed path must be comment-only, rename-only or Markdown, and the changed set must be non-empty. Names six lenses: `correctness`, `test-adequacy`, `performance`, `di-composition`, `duplicate-implementation`, `model-placement`. Never names `security`, `documentation-accuracy` or `blast-radius-revertibility`. Enforced, not shadow. See [hunk-level lens skipping](../code-review/architecture.md#hunk-level-lens-skipping-kw-arb-lens-002) |
| `KW-ARB-DIFFICULTY-001` | `delegate.model` | 1 (`choice`, ≥ 0.8) | How hard the task is: `easy`, `standard` or `hard`. Each answer retargets the dispatch to its `model-targeting.difficulty-profiles` profile; an answer below 0.8 is `undecidable` and keeps the model. It applies only on a first attempt or after a pass: after a failed attempt that `KW-ARB-LADDER-001` does not step up, its answer is not applied and no `model` block is written. Shadow state comes from `model-targeting.mode` |
| `KW-ARB-LADDER-001` | `delegate.model` | 0 | Did the previous attempt fail below the top of the ladder: `step-up` retargets one rung higher; `returns-unobservable`, `first-attempt`, `profile-unrecorded` and `top-of-ladder` keep the model. Shadow state comes from `model-targeting.mode` |
| `KW-ARB-NITPICK-001` | `lens.returned` | 0, then 1 | Is a lens finding a nitpick or a substantive defect. A `Critical` finding or one a failed gate corroborates is substantive without a question; any other is asked once (≥ 0.85). Asked by `review verdict` of each `minor` seat finding only; a confident `nitpick` drops it from the counted set with a `KW-REVIEW-055` line. The hook answers `asked-by-review-verdict` from step 0 |
| `KW-ARB-NITPICK-002` | `refute.spawn` | 0 | Did the nitpick filter drop this finding: a refutation of a dropped finding is skipped (`verify`). Follows the filter's shadow state, so shipped in shadow |
| `KW-ARB-DUP-001` | `refute.spawn` | 1 | Does an earlier finding of this review name the same defect at the same place (≥ 0.9). The candidates are earlier findings of the review in the same file within 20 lines, at most three, oldest first. Asked by `review verdict` for each pair of seat findings on one file within 20 lines; a confident `same-defect` merges them, keeping the higher severity. The hook answers `asked-by-review-verdict` from step 0 |
| `KW-ARB-TRIAGE-001` | `triage.shortcut` | 1 | Is the defect a trivial single-site fix (≥ 0.9). `trivial` answers the investigator with the substitute `VERDICT: TRIVIAL` digest; `needs-architect` keeps the investigate. Shipped in shadow |
| `KW-ARB-INTAKE-001` | `intake.shortcut` | 1 | Does the request call for a plan or a spec (≥ 0.9). Either answer returns the substitute `INTAKE_RECOMMENDATION` digest and withholds the planner. Shipped in shadow |
| `KW-ARB-DOCIMPACT-001` | `docs-impact.shortcut` | 0, then 1 | Does the change need no documentation change. A change that touches a governed path keeps the dispatch and is never asked; `no-doc-change` (≥ 0.9) answers the review with the substitute digest. Shipped in shadow |
| `KW-ARB-FAILURE-001` | `delegate.failure` | 0, then 1 | Is this rework failure the same failure as the previous attempt of its cluster (≥ 0.85). The first failure of a cluster is only recorded; `same` returns the advisory `ARBITER_SAME_FAILURE` and never denies. Shipped in shadow |
| `KW-ARB-TRIM-001` | `sections.select` | 1 | Does this section bear on the task (≥ 0.9). Only a confident `not-relevant` trims the section (`advise`); any unsure answer keeps every section. Shipped in shadow |
| `KW-ARB-SEVERITY-001` | `review.verdict` | 1 | Does a finding's stated severity match its stated impact (≥ 0.8): `too-high`, `about-right` or `too-low`. Asked by `review verdict`; advisory only, the verdict keeps the seat's severity |
| `KW-ARB-OVERRIDE-001` | `review.verdict` | 1 | Does a finding that cites no host severity override belong to the class a `REVIEW.md` severity-override row describes (≥ 0.85): `belongs`, `does-not-belong` or `unsure`. Asked by `review verdict` once per row that applies to the finding's lens and file; a confident `belongs` grades the finding at the row's severity (most confident row wins; a tie goes to the first row) |
| `KW-ARB-COMMENT-001` | `comment.triage` | 1 | Is this bot review comment `real`, a `nitpick`, or `already-fixed` in the current code (≥ 0.85). Only `real` keeps the comment as a fix target; `nitpick` and `already-fixed` are advised. Summary-table rows from a configured bot are classified one by one, at most 50 per call, and every other row stays `real`. Shipped in shadow, so the caller is handed `real` and the class the model gave is reported as `wouldClass`. |

### Hook guards

A hook guard is a stateless check that runs in the harness hook before a tool call, beside the
shipped rules. It is not a rule.

| Id | Harness and tool | Caller | Effect | Meaning |
|---|---|---|---|---|
| `KW-ARB-CHECKOUT-001` (worker guard) | Copilot CLI `edit`, `create`, `bash` and `powershell`; Claude `Edit`, `Write`, `MultiEdit`, `NotebookEdit` and `Bash`; Factory `Edit`, `Create`, `ApplyPatch` and `Execute`, user scope (`kyber-weave-arbiter worker-guard`, which runs on every tool call) | Any Squad subagent; never a root agent | Deny before the write or command runs | A write's path, or a shell command's working directory or the target of a `cd`, `pushd` or `git -C` it runs, is inside the repository's canonical checkout while a live run of it works in a worktree of its own. A command's working directory does not count when none of its steps runs there: a `cd` or `pushd` into a directory moves the shell before every later step, and a `git` step that names its own directory with `-C` runs there, so the guard judges those directories instead. The walk follows the shell: a `cd` inside `( … )` ends at the closing `)`, a pipeline stage starts in the directory the pipeline did, so a `cd` in an earlier stage does not carry, and a step after `||` may run in the directory the previous step started in, because the left side may have failed. A `cd` or `pushd` the guard cannot place (a bare `pushd`, `cd -`, a variable such as `$WT`) and any other step run in the working directory, so it is judged on that. A write's reason names the same path in the run worktree; a command's names the canonical checkout and the run worktree and tells the agent to start the command with `cd <run worktree> && `. Paths outside the repository and inside a linked worktree are allowed, reads through view and grep tools carry no command and are allowed, and so is any event the guard cannot read |
| `KW-ARB-BUDGET-001` (worker guard) | Every Copilot CLI, Claude and Factory tool call, user scope (`kyber-weave-arbiter worker-guard`) | A Squad developer or `docs-dev` subagent (`worker` or `documentation` profile), or a review council seat (`review-seat` profile) | Deny every call once the dispatch is past `arbiter.dispatch-budget` (a seat: `arbiter.seat-budget`, default 3 minutes or 30 tool calls, and its seat-file write is still allowed) (default 15 minutes or 150 tool calls, counted from the first call of its current turn); deny once the call after a gap past `call-minutes` (default 5) since the previous call when that call started a process or waited on a running shell, which tells the worker to stop the hung process and record `NOT VERIFIED` | The reason tells the worker to stop and return `STATUS: BUDGET_EXCEEDED` with what is done and what is not. The conductor treats that as a failed attempt: the ladder (`KW-ARB-LADDER-001`) reads it as `fail`, so the rework climbs one rung where the harness takes a per-dispatch model |
| `KW-ARB-SECRET-001` (worker guard) | Copilot CLI `bash`, `powershell` and `view`; Claude `Bash` and `Read`; Factory `Execute` and `Read`, user scope (`kyber-weave-arbiter worker-guard`, which runs on every tool call) | Any Squad subagent, every capability profile; never a root agent | Deny before the call runs | The call would put a secret into the transcript, which is sent to the model: it reads a secret file (a name that holds a secret fragment when the file has no extension or a configuration or data extension, a `.env` file other than an example, a private directory such as `~/.ssh/` or `~/.aws/credentials`, a `*.pem`/`*.key`/`*.pfx`/`*.p12` file, through a reading command, a single `<` redirect, a one-line script or the harness's read tool); prints a secret from a store (`dotnet user-secrets list`, `docker inspect` without a non-environment `--format`, `env` or `printenv`, a secret-named variable echoed, `env:` listings, keychain and cloud token lookups, `kubectl get secret -o yaml|json|jsonpath`, `/proc/*/environ`, an `os.environ`/`process.env` one-liner); or carries a literal secret (`NAME=value`, `Password=`/`Pwd=`, `sqlcmd -P`, `mysql -p`, `curl -u`, `Authorization: Bearer`). A value passed by reference (`"$VAR"`) is allowed, listing a directory and testing a file are allowed, the whole text is matched including nested `bash -c`, `sh -c` and `pwsh -Command` strings, and a command it cannot read is refused |
| `KW-ARB-SHELL-001` | Claude `Bash` and `PowerShell`, project and user scope | `architect` | Deny before the command runs | A shell command outside the architect's documented command set: a command not on the list, a substitution, a redirect other than `2>&1` or `2>/dev/null`, a heredoc, a subshell, a loop, or a `touch` outside the plan, spec and todo directories |

Hook guards are not rules: hosts cannot tune a guard by id, but `arbiter.enabled: false` turns the whole Arbiter off, and with it the guard. Each guard decision writes a hook-log line, not a ledger event.

### Configuration, key, log, binary, guard, parse — `arbiter validate`, `setup`, `status`, `doctor`, `plan`

| Id | Severity | Meaning |
|---|---|---|
| `KW-ARB-CONFIG-001` | Error | The `arbiter:` section or the user override is malformed; the file is named |
| `KW-ARB-CONFIG-002` | Error | A rule reads a fact its trigger does not supply |
| `KW-ARB-CONFIG-003` | Error | Unknown lens in `instructions-from` |
| `KW-ARB-CONFIG-004` | Error | An answer with no effect |
| `KW-ARB-CONFIG-005` | Error | Duplicate, retired, or reserved-prefix id, or a non-overridable field on a shipped rule |
| `KW-ARB-CONFIG-006` | Warning | Model rules switched off: provider is `none` |
| `KW-ARB-CONFIG-007` | Warning | Configured model is not in an enabled step-1 rule's `tuned-for`, or has no known budget |
| `KW-ARB-CONFIG-008` | Error | Effect not allowed for the rule's trigger family, or a remapped `undecidable` |
| `KW-ARB-CONFIG-009` | Error | User override holds a key other than `provider` |
| `KW-ARB-CONFIG-010` | Error | Non-loopback endpoint uses `http` |
| `KW-ARB-CONFIG-011` | Error | `arbiter.global` is declared in a project config; user-level `arbiter.global.targets` is the only valid global schema |
| `KW-ARB-CONFIG-012` | Error | `model-targeting.mode` is not `off`, `shadow` or `enforce`, or the host sets `model-targeting.difficulty-profiles` or `model-targeting.ladder`. The shipped developer tiers fix the table (`easy` to `fast`, `standard` to `general`, `hard` to `dev-hard`) and the ladder (`fast`, `general`, `dev-hard`), so both keys are refused and the message names the key |
| `KW-ARB-CONFIG-013` | Error | Retired: no configuration emits it. A host `model-targeting.ladder` is refused with `KW-ARB-CONFIG-012` |
| `KW-ARB-CONFIG-014` | Error | `shadow` is set on `KW-ARB-DIFFICULTY-001` or `KW-ARB-LADDER-001`, whose shadow state `model-targeting.mode` owns |
| `KW-ARB-CONFIG-015` | Error | A savings value is out of range or in a forbidden place: `stores.max-item-bytes` outside 1 to 1048576, `stores.retain-days` below 1 (a value above 3650 is clamped, not refused), a blank `comment-triage.bot-logins` entry, a `dispatch-budget` value below 1, a host rule using `for-each`, or a host rule mapping an answer to an effect only shipped rules may use |
| `KW-ARB-CONFIG-016` | Warning | The provider timeout in force (after the user override) plus two seconds of evaluation does not fit the hook timeout rendered from the repository's `timeout-ms` |
| `KW-ARB-CONFIG-017` | Error | A role or technology folder's `<name>.arbiter-rules.yml` cannot be read, or holds a rule the Arbiter cannot use. The file and rule are named, and the shipped rules are used for that folder |
| `KW-ARB-CONFIG-018` | Warning | A technology standard's `builds-on` names a parent whose standard does not exist. The parent's Arbiter rules are not read |
| `KW-ARB-CONFIG-019` | Error | Technology standards name each other as `builds-on` parents in a cycle. The chain stops where it repeats |
| `KW-ARB-CONFIG-020` | Info | A host folder declares a shipped rule id and so replaces or disables it. No rule is locked, so the declaration takes effect and the finding makes it visible |
| `KW-ARB-CONFIG-021` | Warning | One folder file declares a rule id more than once. The last declaration wins, as it does across files |
| `KW-ARB-CONFIG-022` | Warning | A folder rules file has a top-level or rule key the Arbiter does not know. The key is ignored, and the name and file are reported |
| `KW-ARB-MODEL-001` | Warning | Model targeting is not `off`, a hooked global target is installed, and its `model-targets.<harness>.json` is missing, unreadable, or not the table the last Squad update wrote. Remedy: `kyber-weave squad update`. Reported by `arbiter doctor` |
| `KW-ARB-INSTALL-001` | Error | `--global` and `--project` were used together, or the target-scope input is otherwise invalid for the CLI; the install defaults to global and project scope is opt-in |
| `KW-ARB-KEY-001` | Warning | Remote provider configured and no key resolves for its origin |
| `KW-ARB-PROJECT-001` | Warning | The project enables Arbiter but a harness is not gated: no project hook, and no live global hook that evaluates under the project. Raised once per ungated harness, naming it; hint is its fix command (`kyber-weave arbiter install --project --target <token>`, or `kyber-weave arbiter install --target claude` for Claude). Reported by `arbiter doctor` |
| `KW-ARB-GLOBAL-001` | Warning | The global Squad receipt owns a hook block, or a harness's own shim hook file, for a harness missing from `arbiter.global.targets`, so `kyber-weave update` never refreshes it. Agent and skill files do not count, nor does a Copilot hook file written with the Arbiter off, while the user configuration leaves the Arbiter off. Hint: `kyber-weave arbiter install --target <token>`. Reported by `arbiter doctor` |
| `KW-ARB-LOG-001` | Warning | `artifacts/arbiter/` is not ignored by git |
| `KW-SQUAD-SHADOW-001` | Warning | A project skill folder repeats an installed squad skill's name with different content, so a worker may read the project copy. Remedy: delete the project copy, or re-run `squad install`. Reported by `squad doctor` |
| `KW-ARB-BIN-001` | Warning | `kyber-weave-arbiter` missing from `PATH`, or version differs from the CLI's. `squad doctor` checks it when the Arbiter is on, a project dispatch hook that Squad installed runs it, or any user-level hook or plugin runs it |
| `KW-ARB-GUARD-001` | Warning | No plan, spec, or todo index declared, so the Read guard protects nothing |
| `KW-ARB-PARSE-001` | Warning | A dependency names no task in the artifact |
| `KW-ARB-PARSE-002` | Info | A task lists no files, so its file-scope checks are skipped |
| `KW-ARB-PARSE-003` | Warning | A task's difficulty is not one the roster recognises |
| `KW-ARB-PARSE-004` | Warning | A plan has no Tasks section, or no task in it parsed, so readiness answers `no-tasks` |
| `KW-ARB-PARSE-005` | Error | The plan file is missing, unreadable, or not a file the command reads (a symbolic link, or outside the documentation roots) |
| `KW-ARB-AUDIT-001` | Warning | Ledger event with no decision: the hook was killed, timed out, or crashed after recording the event |
| `KW-ARB-AUDIT-002` | Warning | Unmarked dispatch to a Squad agent with an unidentified caller |
| `KW-ARB-AUDIT-003` | Warning | Unpaired event: a `pre` with no `post`, or a `post` with no `pre` |
| `KW-ARB-AUDIT-004` | Warning | Dispatch to an implementation specialist whose packet body names a planning path |
| `KW-ARB-AUDIT-006` | Warning | A decision model is configured and dispatches went to implementation agents, but no rule asked the model anything; silent with provider `none` (ADR 0082) |
| `KW-ARB-AUDIT-007` | Warning | The ledger or the decision log is longer than the window one read looks at (its newest 8 MiB), so its older records were not read and the report covers only the newest; also reported by `arbiter tune` |
| `KW-ARB-HOOK-001` | Error | Internal hook or evaluator error; the dispatch is allowed and the error is logged. A project config file that does not load denies a task dispatch instead (ADR 0072, decision 3) |

## Shared

| Id | Severity | Meaning |
|---|---|---|
| `KW-PARSE-000` | Error | An artifact could not be parsed |
| `KW-CONFIG-001` | Error | `kyber-weave.yml` invalid or unreadable |
| `KW-CONFIG-002` | Warning | A `review.gates` or `review.task-gates` entry carries an unknown key. The key is ignored and the configuration still loads. |

## Related

- [CI Pipelines architecture](architecture.md) — severity gating and output formats
- [Workflow runbook](workflows-runbook.md) — wiring these into GitHub Actions
