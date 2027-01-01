---
id: docgraph/governance
title: Documentation governance gates
doc-type: governance
status: current
component: DocGraph
owner: dpalfery
last-reviewed: 2026-11-17
code-refs:
  - DocSpecValidator
  - DocDriftLinter
  - PlanInventoryValidator
  - TodoInventoryValidator
  - ArchiveCloseoutValidator
  - OpenWorkValidator
  - IGitChangeReader
---

# Documentation governance gates

Two gates keep the corpus worth querying. **Schema** checks that documents conform to
[the ontology](../documentation-ontology.md). **Drift** checks that what they claim about
code is still true.

```bash
kyber-weave docs validate .
kyber-weave docs drift .
kyber-weave docs catalog .
kyber-weave docs integrity-check .
```

Starting from an ungoverned tree? Run [`docs init`](onboarding.md) first — these gates
report against a schema and a catalog that have to exist before their findings mean
anything.

### Agents and the MCP gate surface

An agent with the `kw-docs` documentation MCP server bound to its checkout obtains the same
two gates through the read-only tools
[`docs_validate_governed_document_schema`](mcp-runbook.md#docs_validate_governed_document_schemamergeready--false-base--originhead-charbudget--12000-projectpath--null)
and
[`docs_detect_drift_between_documents_and_code`](mcp-runbook.md#docs_detect_drift_between_documents_and_codecharbudget--12000-projectpath--null).
Each tool runs the same Core
logic as the matching CLI command against the server's resolved repository root and returns
the findings in the response — it is not a separate rule set and introduces no new `KW-*`
id.

The CLI remains the path for humans, pull-request CI, and closeout commands that must exit
non-zero on failure. Calling the MCP tools does not grant `process.execute`; read-only gate
results are not a shell substitute.

A server key that is not migrated is a wiring finding rather than a gate finding:
`kyber-weave docs mcp-migrate` renames a proven old key and reports the rest — see the
[MCP runbook](mcp-runbook.md#docs-mcp-migrate).

A missing CodeGraph index is still one **critical** `KW-DOC-DRIFT-001` ("Drift cannot be
verified") through either surface, not a silent pass. See [Entity drift — `docs
drift`](#entity-drift--docs-drift) below.

## Schema conformance — `docs validate`

Needs no code index. Exits non-zero on any error.

| Rule | Fires when |
|---|---|
| `KW-DOC-SPEC-001` | No frontmatter block, or one that could not be parsed |
| `KW-DOC-SPEC-002` | `doc-type`, `status`, `last-reviewed`, or an undeclared `technology` outside its closed vocabulary or format |
| `KW-DOC-SPEC-003` | A required key is missing or empty for this doc-type |
| `KW-DOC-SPEC-004` | `component` or `owner` is not a row in [catalog.md](../catalog.md) |
| `KW-DOC-SPEC-005` | `source-root` names a path that does not exist |
| `KW-DOC-SPEC-006` | Duplicate `id`, or `decided-by` / `supersedes` referencing an unknown id |
| `KW-DOC-SPEC-007` | `technology` declared on a document that is not a coding standard, a rule or a skill; `role` on one that is not one of those three; or a scope that names a technology or role other than its folder |
| `KW-DOC-SPEC-011` | A standard or skills document names neither a technology nor a role |
| `KW-DOC-SPEC-012` | A declared technology, role or platform folder is missing one of its four files; a legacy `README.md` standard is a warning naming the migration command |
| `KW-DOC-SPEC-013` | A standard's headings are not the six the ontology requires, in order. During the warning period this is a warning naming `docs standards migrate`, not an error, so a host that renamed but has not reshaped still runs |
| `KW-DOC-SPEC-014` | `builds-on` names an undeclared parent, the standard itself, or a parent that already names a parent; or it sits outside a coding standard |
| `KW-DOC-SPEC-015` | A folder's rules or skills file exists but its frontmatter does not mark it as that file: the wrong `doc-type` (not `rule` / `skill`), or no `technology`/`role` line naming the folder. Task prompts cannot carry such a file until it is fixed, though the folder check reports it as present |
| `KW-DOC-TASKS-014` | A task file is in the JSON form an older release wrote (hint: `--convert`), or declares schema version 1 (hint: `--write`): either is read with a warning |
| `KW-DOC-TASKS-015` | A task file entry names a `Difficulty:` other than `easy`, `medium` or `hard` |
| `KW-DOC-TASKS-016` | A task file entry names a technology `ontology.technologies` does not declare |
| `KW-DOC-TASKS-017` | A task file entry names more than one technology, which must be split into one task per technology |
| `KW-DOC-TASKS-018` | Under the `tiered` worker roster, a developer task names no technology; a documentation or delivery task needs none |
| `KW-CONFIG-REG-001` | A configuration registry property names a path that does not exist |
| `KW-CONFIG-REG-002` | The registry properties rendered into the root `AGENTS.md` no longer match configuration. A block differing only in legacy `README.md` standard names is a warning naming `docs standards migrate`, not an error |
| `KW-DOC-LIFECYCLE-001` | A `plan` document sits in the plans folder but the plan index does not reach it |
| `KW-DOC-LIFECYCLE-002` | A `todo` document sits in the todo folder but the todo index does not reach it |
| `KW-DOC-LIFECYCLE-003` | A plan or specification still in its active folder — raised only by `docs validate --merge-ready` |
| `KW-DOC-LIFECYCLE-004` | An archived entry the change touches without closeout evidence (C0–C9) — raised only by `docs validate --merge-ready` |
| `KW-DOC-LIFECYCLE-006` | The plan index lists an open plan whose file is gone, or restates a plan's status in a sentence outside its table |

The `KW-DOC-TASKS` rules in this table read the task file beside a plan, or a specification's
`tasks.yml` beside its `tasks.md`. The file is YAML at schema version 2
([ADR 0086](../adr/0086-the-task-file-is-yaml.md)); the JSON form an older release wrote is read
for two minor releases with `-014` and converted with `docs tasks <plan> --convert`. A YAML file
that still declares schema version 1 is read too, and `-014` names `docs tasks <plan> --write` to
rewrite it at the current version. A task entry
carries an optional `Difficulty:` (`easy`, `medium` or `hard`, `medium` when omitted) and at most
one `Technology:`, checked against `ontology.technologies`; `-015` and `-016` name the bad value,
`-017` tells the author to split a task that names two, and `-018` names a developer task with no
technology under the `tiered` roster
([ADR 0085](../adr/0085-tasks-carry-a-difficulty-and-one-technology-and-a-hook-inserts-the-task-prompt.md)).

The two `KW-CONFIG-REG` rules fire only once a repository has adopted the registry — its
`AGENTS.md` carries the generated block, or it declared `config-reg` entries. A corpus that
predates the registry is silent rather than failing on a structure it never asked for. Both
are fixed by re-running `docs init`, which regenerates the block.

`KW-DOC-LIFECYCLE-001` and `KW-DOC-LIFECYCLE-002` (both Error) keep the plan and todo
inventories honest. A plan or todo is open while it sits in its active folder and closed once
archived, so a document in that folder that its index does not list is live to retrieval but
invisible to anyone reading the inventory. Listed means reachable: the index links a
document, and a document may link the documents it dispatches, so a task pack is listed
through its own README. Only links between documents inside the folder count — a canonical
page linking a plan or todo does not list it. Each index is a registry property (`plan-index`
and `todo-index`); a corpus without one reports nothing. Fix it by linking the document from
its index, or by archiving it.

`KW-DOC-LIFECYCLE-003` (Error, opt-in) is the merge gate. A plan or specification sits in its
active folder only while it is being built, and the change that finishes it archives it — so
a merge that still carries one either merges unfinished work or leaves finished work looking
live. Note that `KW-DOC-LIFECYCLE-003` is a mechanical location check verifying that no active
artifacts remain under the plans or specs folders; it is not semantic proof that durable
decisions were harvested into canonical documentation — that proof is `KW-DOC-LIFECYCLE-004`
below, and beyond the gate, the review council's `intent-alignment`
lens independently audits that durable decisions were migrated or carry explicit documentation
waivers. Open work is correct on a branch, so the rule runs only under
`docs validate --merge-ready`, which pull-request CI passes. Each plan file, and each folder
under the plans or specs folder, is one finding however many documents it holds. The folders
are those of the `plan-index` and `specification-index` registry properties, and an entry
counts only when it holds a `plan`, `spec` or `requirements` document, so an index pointed at
a shared folder does not flag its neighbours.

`KW-DOC-LIFECYCLE-004` (Error, opt-in via the same `--merge-ready`) is the archive-closeout
gate. Each archived entry the change touches is one finding when its closeout evidence is
incomplete. Scope is the working tree, not the last commit: `--base` (default
`origin/HEAD`) is resolved through `git merge-base` against `HEAD`, and the diff to the
files on disk selects the entries — staged renames, uncommitted edits, and untracked files
are all in scope. A newly archived entry (`Added`, `Renamed`, `Copied`, `Untracked`) is
always checked; a `Modified` entry is re-checked only when its frontmatter declares
`documentation-impact`, so a touch to someone else's legacy archive does not select it;
`Deleted` and `Unknown` paths carry no document to check. Entries the change does not touch
are never checked. Scope that cannot resolve fails closed as `C0` — an invalid `--base` or
an unresolvable merge base (shallow checkout, missing fetch) reports
`Archive closeout scope is unknown (C0)` with a fetch hint instead of a clean run.

| Condition | Fails when |
|---|---|
| `C0` | closeout scope is unknown: invalid `--base`, or no merge base resolves |
| `C1` | frontmatter `status` is not closed work (`archived`, `complete`, `superseded`) |
| `C2` | the body still reports a live implementation status |
| `C3` | no `Decisions` table, or no valid decision id |
| `C4` | no `Closeout mapping` table mapping every decision and harvest id |
| `C5` | `documentation-impact` names no authoring scale, a component scale names no components, or `no-design-change` records no waiver reason |
| `C6` | no `Design harvest` table (or no waiver section for `no-design-change`) |
| `C7` | a decision or harvest id is not mapped to a live governed document or a documentation waiver |
| `C8` | an impact component is not a catalog row, or no freshly reviewed mapped document carries it |
| `C9` | `RESIDUAL` links nothing in the todo-index folder |

The gate checks `C0`–`C9` structure only. Whether the mapped content truly describes the
shipped design, whether the harvest list is complete, whether the scale, component,
doc-type, and location are right, whether a waiver is valid, whether a `no-design-change`
outcome is justified, and whether the PR documentation section is present and true are
judged by the `intent-alignment` review lens, not the gate. The gate has no folder or
doc-type rules beyond the archive-container scope above.

`KW-DOC-SPEC-004` and `-006` carry a **nearest-match hint** computed by edit distance,
offered only when the distance is plausibly a typo rather than a different word. A
mistyped component says which one you probably meant.

When the configured managed glossary exists, `docs validate` also checks its table,
statuses, approved definitions, and component/code scopes as `KW-DOC-GLOSSARY-001`.

## Entity drift — `docs drift`

Requires a CodeGraph index and the `sqlite3` CLI on PATH.

| Rule | Severity | Fires when |
|---|---|---|
| `KW-DOC-DRIFT-001` | Error | A `code-refs` symbol resolves to nothing in the index |
| `KW-DOC-DRIFT-002` | Error | An `api-endpoints` route matches no indexed route |
| `KW-DOC-DRIFT-003` | Warning | `source-root` exists but nothing beneath it is indexed |
| `KW-DOC-DRIFT-004` | Error | The index is older than the code and the run found references it cannot resolve |

A missing index is reported once as **critical** rather than as a per-document error
storm, with the remedy: run `codegraph index` at the repository root, or restore the
cached index in CI.

`-004` replaces the findings above when the index lags the checkout. The index records the commit
it was built at and each file's time; when git reports an indexed source file changed (or a new one
added) since, the unresolved references are not listed one by one, because a renamed or new symbol
looks identical to documentation drift. The one finding names the fix: `codegraph sync .` or
`kyber-weave doctor --ensure .`. It appears only when there was something to explain, and
documentation-only changes never make an index stale.

`-003` is a warning rather than an error because the honest cause is ambiguous: either the
path is wrong, or the index is stale, and the tool cannot tell which.

### Why drift needs its own gate

This is the failure mode the ontology exists to prevent. After a rename, **prose still
reads correctly** — the sentence about `DocumentIndex` is as fluent as it ever was, and
nothing surfaces the break. No linter, reviewer, or test notices. Only resolving the
declared symbol against a real index does.

That is also why `code-refs` is a claim of ownership rather than a prose mention. A
mention cannot be checked. A claim can.

## Coverage — `docs catalog`

Reports doc-type coverage by component: which components have architecture documents,
which have runbooks, and which have nothing. Advisory; it gates nothing.

## Analysis — `docs integrity-check`, `docs review`, and `docs glossary`

Analysis identifies evidence; it never edits source documentation. Exact duplicates are
deterministic, while near duplicates, conflicts, and divergent term senses can be exported
for bounded agent review and imported as content-addressed verdicts.

```bash
kyber-weave docs integrity-check .                         # advisory by default
kyber-weave docs integrity-check . --fail-on warning       # gate warnings and errors
kyber-weave docs integrity-check . --base origin/main      # only what this change wrote
kyber-weave docs review export . --out candidates.json
kyber-weave docs review import . --in verdicts.json
kyber-weave docs glossary .                        # preview
kyber-weave docs glossary . --write                # merge proposals only
```

`--fail-on` accepts `none`, `warning`, or `error`; `none` is the default. Operational
errors always return non-zero regardless of that setting. Review import validates the
entire versioned bundle before one transaction. Glossary writes are confined to the
configured glossary and preserve reviewed/human-owned content.

| Rule | Severity | Fires when |
|---|---|---|
| `KW-DOC-ANALYSIS-001` | Info / Warning | Pending near duplicate, or exact/confirmed duplicate cluster |
| `KW-DOC-ANALYSIS-002` | Info / Error | Pending potential conflict, or high-confidence confirmed conflict |
| `KW-DOC-ANALYSIS-003` | Warning | One informative term has divergent unresolved senses |
| `KW-DOC-ANALYSIS-004` | Operational Error | Ignore markup is malformed or unsupported |
| `KW-DOC-ANALYSIS-005` | Warning | CodeGraph is unavailable; bounded lexical/document analysis continues |
| `KW-DOC-ANALYSIS-006` | Warning / Operational Error | Embeddings unavailable in `prefer` / `required` mode |
| `KW-DOC-ANALYSIS-007` | Operational Error | The lines changed since `--base` cannot be read from git |
| `KW-DOC-REVIEW-001` | Operational Error | Review verdict bundle is invalid, stale, or cannot be persisted safely |
| `KW-DOC-GLOSSARY-001` | Operational Error | Managed glossary structure or approved scope is invalid |

See [documentation analysis and review](analysis.md) for claim extraction, graph blocking,
cost modes, cache privacy, the review schemas, and glossary lifecycle.

## Wiring into CI

Both gates emit stable rule ids and render to SARIF for GitHub code scanning. See
[CI Pipelines](../ci-pipelines/architecture.md) for the diagnostic engine and
[the workflow runbook](../ci-pipelines/workflows-runbook.md) for a copy-ready gate.

## Related

- [The documentation ontology](../documentation-ontology.md) — the schema being enforced
- [DocGraph architecture](architecture.md) — how the code graph join works
- [Rule reference](../ci-pipelines/rule-reference.md) — every `KW-*` id in one table
