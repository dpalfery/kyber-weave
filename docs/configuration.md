---
id: configuration
title: Configuration
doc-type: reference
status: current
owner: dpalfery
last-reviewed: 2026-11-25
code-refs:
  - KyberWeaveConfig
  - KyberWeaveConfigDiagnosticCodes
  - OntologyConfig
  - SquadConfig
  - ArbiterConfigLoader
  - ReviewConfigParser
  - ConfigRegConfig
  - ReviewConfig
  - TaskGateResolver
  - TaskPromptService
  - WorkerRosters
---

# Configuration

Kyber-Weave is opinionated, not rigid. Every default in
[the ontology](documentation-ontology.md) and every harness capability assumption is
overridable per repository from one file.

## Location

```
.kyber-weave/kyber-weave.yml
```

Config lives in a dot-folder so the repository root stays clean. A legacy root
`kyber-weave.yml` is still read when the dot-folder file is absent, and `--config <path>`
overrides both — an explicit path that does not exist is an error rather than a silent
fallback to defaults.

Absent any file, product defaults apply. A malformed file fails as **`KW-CONFIG-001`**
with the parse error, not a stack trace.

## Shape

```yaml
ontology:
  docs-root: docs
  excluded-segments: [archive, node_modules, obj, bin]
  excluded-files: []
  doc-types: [architecture, onboarding, requirements, adr, plan, spec,
              runbook, reference, rule, governance, index, coding-standard]
  statuses: [current, draft, needs-review, superseded]
  technologies: [csharp, test, typescript]
  base-required-keys: [id, title, owner, last-reviewed, doc-type, status]
  required-keys:
    architecture: [component]
    onboarding: [component, source-root]
    coding-standard: [technology]
  catalog:
    component-column: 1
    owner-column: 6

config-reg:
  auth-design: docs/reference/auth-design.md

autonomy: supervised
onboarding: done
stop-on-tool-failure: true
worktree-index-hook: true

squad:
  bundle: full
  version: 1.2.3
  targets: [codex, cursor]
  exclusions: [warp]
  translation: best-effort

mcp:
  required-servers:
    kw-docs:
      command: [kyber-weave-mcp, --repo-root, .]
      provenance: first-party
      level: required

harness:
  profiles:
    cursor:
      directory-name: .cursor
      supports-native-parent-agents: false
      mapped-role-skill-overrides:
        reviewer: code-review

docs-analysis:
  statuses: [current]
  glossary-path: docs/glossary.md
  verdict-confidence: 0.80
  search:
    mode: hybrid
    min-claim-tokens: 5
    lexical-candidate-threshold: 0.45
    lexical-duplicate-threshold: 0.90
    semantic-candidate-threshold: 0.78
    semantic-duplicate-threshold: 0.92
    terminology-context-threshold: 0.30
    max-neighbors-per-claim: 10
    max-code-neighbors: 50
    max-candidates: 500
  embeddings:
    mode: off
    endpoint: http://127.0.0.1:1234/v1/embeddings
    model: configured-model-name
    dimensions: 768
    batch-size: 64
    timeout-seconds: 60
    api-key-env: LOCAL_EMBEDDING_TOKEN
```

## Ontology keys

| Key | Default | Effect |
|---|---|---|
| `docs-root` | `6-Docs` | Where the governed corpus lives. One directory, or a list of them |
| `catalog-path` | `<first root>/catalog.md` | The one catalog, when it lives somewhere else |
| `excluded-segments` | `archive, node_modules, obj, bin` | Path segments never scanned |
| `excluded-files` | five `DevOps/*` paths | Individual files to skip, relative to a docs root |
| `doc-types` | the 13 defaults | The closed doc-type vocabulary |
| `statuses` | the 4 defaults | The closed status vocabulary |
| `technologies` | empty | The stacks this repository has a coding standard for |
| `base-required-keys` | 6 keys | Required of every document |
| `required-keys` | per-type matrix | Extra keys required by doc-type |
| `catalog.component-column` | `1` | Index of the Component cell in a catalog row |
| `catalog.owner-column` | `6` | Index of the Owner cell in a catalog row |
| `intake` | `false` | Whether this repository opted in to the intake assessment; publishes `<intake-assessment>` in the configuration registry |

### Catalog path containment

The `catalog-path` string is normalized at configuration load to reject absolute paths and `..`
segments. At read time, the catalog is skipped silently when it, or any directory between it and
the innermost docs root containing it (the repository root when none does), is a symbolic link.
Symlinks under a docs root are skipped during the walk itself — no file inside a symlinked
directory is ever reached. These checks apply to symlinks encountered below the configured root.
A docs root or repository root that is itself a symlink is the host's choice and outside this
guarantee (see [issue #124](https://github.com/dpalfery/kyber-weave/issues/124)).

### Merge semantics

Overrides **replace**, they do not append. Listing one doc-type in `doc-types` gives you a
vocabulary of exactly one. An empty list is a real value and clears the default — which is
how this repository drops the inherited `DevOps/*` exclusions:

```yaml
ontology:
  docs-root: docs
  excluded-files: []
```

Omitting a key entirely leaves the default in place. Under `required-keys`, a doc-type
mapped to an empty value clears that type's extra requirements; unlisted types keep
theirs. An unknown doc-type name there is a configuration error, so a typo cannot silently
disable a requirement.

### Technologies drive three things at once

`technologies` is the list of stacks this repository declares a coding standard for (what a
standard holds, as opposed to a rule, is in
[Rules and standards](documentation-ontology.md#rules-and-standards)). It is
empty by default, because no repository has a standard until it says what it writes code in,
and a seeded list would scaffold standards for stacks a host does not have. This repository
declares C#, test, and TypeScript standards.

Declaring one and re-running `docs init`:

1. creates `<docs-root>/standards/<technology>/` with a standard to fill in;
2. publishes `<technology-coding-standard>` in the configuration registry;
3. legalizes `technology: <technology>` in that standard's frontmatter.

Passing `--kyber-standards` to `kyber-weave docs init` seeds all 16 Kyber Squad technology
templates (`aws`, `azure`, `csharp`, `data-access-layer`, `github-actions`, `go`, `maui`,
`pulumi`, `python`, `react`, `rust`, `sql`, `sql-server`, `tauri`, `test`, `typescript`), merges
them into `ontology.technologies`, and registers their paths in Config Reg. `--standards
<name,name>` installs exactly the folders named, from the same 16 technologies plus the four
role folders (`conductor`, `architect`, `reviewer`, `devops`) and four platform folders
(`github`, `azure-devops`, `gitlab`, `jira`), and declares each role in `ontology.roles`.

One list, so the three cannot disagree — a standard whose folder, registry property and
frontmatter came from separate sources is one that drifts the first time a name changes. A
value is a slug: lowercase letters, digits and single hyphens, because it becomes a directory
name.

## The configuration registry

`config-reg` publishes repository paths under stable names, rendered by `docs init` into the
generated block of the repository root `AGENTS.md`. A portable skill resolves
`<component-catalog>` rather than embedding `../../docs/catalog.md`, so it stays correct in a
repository that puts its documentation somewhere else.

Everything `docs init` creates is **derived**, not stored: the docs root and the declared
technologies produce `<docs-root>`, `<documentation-index>`, `<component-catalog>`,
`<standards-root>`, `<plan-index>`, `<specification-index>`, `<todo-index>`, `<adr-index>`,
`<rules-index>`, `<reference-index>`, and one property per technology. A stored copy would go
stale the day `docs-root` moved, and the operator would be repairing values they never wrote.

Name only what is yours:

```yaml
config-reg:
  auth-design: docs/reference/auth-design.md
  azure-naming-standard: docs/reference/azure-naming-standards.md
```

An addition may reuse a built-in name, which replaces that entry in place — a repository that
keeps its ADRs elsewhere says so here. What it cannot do is remove a name, because a skill
resolving properties by name cannot tell a missing one from a typo. Paths are
repository-relative and must stay inside it; property names are slugs, since a skill types
them by hand.

### Autonomy

A top-level `autonomy:` key tells agents how far they may go without stopping to ask:

```yaml
autonomy: autonomous
```

The values are `supervised` and `autonomous`; anything else is a configuration error. Agents
are portable text and can only read the generated block of the repository root `AGENTS.md`,
so when the key is set `docs init` renders it there as `- **<autonomy>**: \`autonomous\``,
the same shape as the path properties. When the key is absent nothing is rendered, and agents
treat the setting as `supervised`.

It is a value, not a path, so `docs validate` never resolves it as one
(`KW-CONFIG-REG-001`), but a missing or wrong `<autonomy>` line is a stale block
(`KW-CONFIG-REG-002`). The name is reserved: declaring `autonomy` under `config-reg:` is
rejected.

`docs validate` reports a property pointing at nothing as `KW-CONFIG-REG-001` and a rendered
block that no longer matches configuration as `KW-CONFIG-REG-002`, but only once a repository
has adopted the registry — see [governance](docgraph/governance.md).

### Stop on tool failure

A top-level `stop-on-tool-failure:` key decides what a code-editing run does when a required
tool — CodeGraph, or the docs server's CodeGraph read — cannot be repaired:

```yaml
stop-on-tool-failure: false
```

- **Absent means stop.** A repository that says nothing is the strict case: the run stops before
  dispatching workers. Continuing past a broken code index has to be asked for explicitly.
- **The values are `true` and `false`.** Anything else is a configuration error naming the
  setting and the two values it accepts, the same treatment `autonomy:` gets — not a binding
  failure naming a type an operator cannot see. A file that cannot be loaded at all leaves the
  doctor's default in place, which is stop: a broken configuration must not be the thing that
  weakens the rule.
- **`false` warns and continues.** The failure is reported and the work proceeds, with code joins
  possibly missing.
- **Who reads it.** `kyber-weave doctor --ensure` reads it and applies it to its own exit code, so
  no agent has to judge a degraded result, and the docs MCP tool
  `docs_run_tooling_check_and_repair_code_index` reports that same exit code; the docs MCP server reads it at each refresh to decide
  between `STATUS: TOOL_FAILURE` and a `warning:` line; the conductor and `bug-crusher` instructions
  route the exit code rather than interpreting it. `kyber-weave run start` reads it for the index of
  the tree it places the branch in.
- **What stops a run.** Only machine evidence: a non-zero `doctor --ensure` exit, or the literal line
  `STATUS: TOOL_FAILURE` in a tool response or worker report. A worker's note that it fell back to direct
  reads is a warning, not a failure.
- **What it never covers.** A read-only run is never stopped by it. A repository with no governed
  docs skips the check. `doctor --check` ignores it, because a caller that asked for a verdict gets
  one. And a missing `codegraph` binary is exit `3` under either value: installing it is the user's
  decision.

It is not published in the `AGENTS.md` Config Reg block, so a portable instruction file cannot read
it directly; the CLI and the MCP server are the readers. See
[the run-start rule](kyber-squad/architecture.md#run-start-documentation-check) and
[ADR 0061](adr/0061-code-editing-runs-stop-on-unusable-tools.md).

### Worktree index hook

A top-level `worktree-index-hook:` key controls the git post-checkout hook that indexes each new
worktree in the background, so a `git worktree add` tree is not left without a CodeGraph index:

```yaml
worktree-index-hook: false
```

- **Absent means on.** A repository that says nothing gets the hook when `kyber-weave doctor --ensure`
  runs, which is the default the index relies on.
- **The values are `true` and `false`.** Anything else is a configuration error (`KW-CONFIG-001`) that
  names the setting and both values, the same treatment as `stop-on-tool-failure:`. A file that cannot
  be loaded at all counts as on, so a broken configuration never removes the hook.
- **`false` removes the block.** `kyber-weave doctor --ensure` takes the marked block out of the shared
  post-checkout hook, keeping every other line, and deletes the file when nothing else remains. With
  the setting off, a background run started by the hook exits at once and starts no index.
- **Where it applies.** Only a repository with governed docs gets the hook. `doctor --check` and
  `--provision` only report whether the block is present; they never add or remove it.

The hook's behaviour, the `githook.post-checkout` check and its warnings, and how to remove it by hand
are in the [MCP runbook](docgraph/mcp-runbook.md#the-worktree-index-hook). The decision is in
[ADR 0068](adr/0068-doctor-owns-a-marked-block-in-the-shared-post-checkout-hook.md).

### Intake assessment

An `intake:` key under `ontology:` opts a repository in to the intake assessment:

```yaml
ontology:
  intake: true
```

It publishes a second **mode** property, the way `autonomy` publishes the first. When the flag
is set, `docs init` renders the property into the generated block of the repository root
`AGENTS.md`:

```markdown
- **<intake-assessment>**: `enabled`
```

When the key is absent or `false`, nothing is rendered, and the property's absence is the off
state. The default is off, so upgrading the CLI never starts an assessment in a repository that
never asked for one.

It is a value, not a path, so `docs validate` never resolves it as one
(`KW-CONFIG-REG-001`), but a missing or wrong `<intake-assessment>` line is a stale block
(`KW-CONFIG-REG-002`). The name is reserved: declaring `intake-assessment` under `config-reg:`
is rejected.

The rule the mode properties rest on — why a registry entry carries a kind, and why a mode
word is exempt from the path check without any other check being relaxed — is documented in
[mode properties](docgraph/architecture.md#mode-properties-are-not-paths). What the assessment
asks, and what the conductor does with the property it resolves, is documented in the
[requirements](kyber-squad/requirements.md#intake-assessment) and the
[adoption guide](kyber-squad/onboarding.md#intake-assessment-opt-in-per-repository).

### Onboarding

`onboarding` records whether this repository has answered the question every run depends on: which
technologies, gates and coding standards it wants. It sits at the top level, beside `autonomy`:

```yaml
onboarding: done
```

| Value | Meaning |
|---|---|
| `done` | The onboarding skill was applied: the technologies were chosen and their gates and standards written. |
| `declined` | The repository was offered onboarding and chose not to take it. It behaves exactly as `done` does where the run is concerned. |
| absent | The question is **unanswered**. This is the only state that stops a run. |

**Absent is not a third answer.** A repository whose configuration never wrote the key has not been
asked, so `kyber-weave run start` stops (the first check after configuration loads, ahead of the tool
checks and the fetch) and names the `kw-docs-onboarding` skill and the verb that
records the answer. Both recorded
values end the question, which is why `declined` exists: without it the only answers a repository
could record would be "done" and "never asked", so a user who said no would be asked again on every
start.

**The stop comes first, ahead of the tool checks and the fetch.** The gates and standards a run
will be held to are exactly what onboarding chooses, so a run that proceeded would plan work against
defaults nobody reviewed and report that at the end instead of before it. Reporting a failing fetch
first would send the operator to repair a remote that was never what stood in the way.

**Autonomous runs stop too, asking nothing.** Under `autonomy: autonomous` the run stops and leaves
the setting exactly as it found it: a run that asked would break "ask the user nothing", and one
that wrote an answer would record a decision nobody made.

**A repository with no `kyber-weave.yml` is never stopped.** Nothing there has opted into being
configured, so there is no gates-and-standards choice for onboarding to record; the stop speaks
where the repository has opted in and stays quiet where it has not.

**Written through the CLI, not by hand.** `kyber-weave docs onboarding <done|declined>` records the
value in place — keeping the operator's comments and every other key — and then re-splices the
Config Reg block that publishes it. A key holding anything other than the two values is a
configuration error naming both, refused before any run reads it.

**A chosen value publishes a mode property; an absent one publishes nothing.** The answer renders
into the generated block of the repository root `AGENTS.md`:

```markdown
- **<onboarding>**: `done`
```

An absent answer publishes no line, so no reader mistakes silence for `done`. Like `autonomy` and
the `run:` properties, `onboarding` is a value rather than a path, so `docs validate` never resolves
it as one (`KW-CONFIG-REG-001`); a missing or wrong line in the block is a stale block
(`KW-CONFIG-REG-002`). Declaring the name under `config-reg:` is rejected with the setting that owns
it named in the refusal.

**The stop happens once, because both answers end it.** Onboarding is a one-time answer, not a
recurring check: a technology added later is not a reason to stop, and no command warns about it
today. What covers it is the worker that needs the missing standard, which returns its own question
rather than a confident answer from somewhere else (see
[coding standards](standards/README.md#a-standard-is-read-through-the-tool-not-as-a-file)).

### Run controls

Two settings govern how a run starts, once the onboarding question above is answered.
`stop-on-tool-failure` sits at the top level, beside `autonomy`; the other sits under a `run:`
key:

```yaml
stop-on-tool-failure: false
run:
  base-branch: develop
```

| Setting | Default | Effect |
|---|---|---|
| `stop-on-tool-failure` | `true` | Whether a tool that fails during the run stops it. An absent key means **stop**. |
| `run.base-branch` | `origin/HEAD` | The branch a run branches from and is compared against. `main` is never assumed: a repository whose default branch is `develop`, or whose operator named a release branch, is compared against the branch that was actually named. A value already carrying the `origin/` prefix is used as written. |

`stop-on-tool-failure` takes `true` or `false`; any other value is a
configuration error, because a free-form read would let `sometimes` arrive as a later `false`.
`run.base-branch` is a branch name, and a blank value is treated as absent so that a property
publishing an empty branch cannot look configured while resolving to nothing a run can compare
against.

**A chosen value publishes a mode property; an absent one publishes nothing.** `docs init`
renders `<run-base-branch>` into the generated block of the repository
root `AGENTS.md` only when the key was actually written:

```markdown
- **<run-base-branch>**: `develop`
```

An absent key publishes no line, because an agent already applies the documented default and
only a value somebody chose can differ from it. Declaring that name (or `stop-on-tool-failure`)
under `config-reg:` is rejected with the setting that owns it named in the refusal. They
are values, not paths, so `docs validate` never resolves them as paths (`KW-CONFIG-REG-001`),
but a missing or wrong line is a stale block (`KW-CONFIG-REG-002`). As noted above, `stop-on-tool-failure`
is deliberately not published in the block: the CLI and the MCP server are the readers, not an
agent instruction file (ADR 0061).

The run that reads them is [`run start`](cli-command-surface.md#run--run-start), which exits `1`
on a tool failure while `stop-on-tool-failure` is on — and warns instead of stopping when it is
off. An absent setting stops, and that default is applied in code rather than in instruction
text, because absence is the common case and a run cannot rely on an agent having read a rule.

### Task prompt budget

A top-level `task-prompt-budget:` key sets the most characters one task prompt may hold:

```yaml
task-prompt-budget: 60000
```

The default is `60000`, about 15,000 tokens. The task prompt service reads it when it builds a
prompt for the dispatch hook, `docs packet` or `docs_build_task_prompt_for_agent_dispatch`, so all
three cut the same text. Past the budget, rules are kept whole; the parent technology's skills and
the technology's skills are cut first, then the standard's sections, least relevant to the task
text first; the prompt's last part names every cut. A value that is not a positive whole number of
characters is a configuration error (`KW-CONFIG-001`) naming the setting and its default; an absent
key takes the default. It is not published in the `AGENTS.md` Config Reg block, like the other
settings the CLI and MCP server read for themselves. The decision is in
[ADR 0085](adr/0085-tasks-carry-a-difficulty-and-one-technology-and-a-hook-inserts-the-task-prompt.md).

### Worker roster

A top-level `worker-roster:` key chooses which developer agents a run dispatches to:

```yaml
worker-roster: tiered
```

`tiered` is the only value, and what an absent key means: three developer agents that name no
technology — `dev-easy`, `dev-medium`, `dev-hard` — plus `devops` for delivery and
`platform-researcher` for live platform state.

The value `technology`, which selected one developer agent per technology, is a configuration error
(`KW-CONFIG-001`) whose message names the change: those agents no longer ship. Any other value is the
same error. A plan or task file that still names one of the deleted agents resolves to its
replacement and reports the substitution. The setting is read when a
task file is written and recorded in that file (`worker-roster`), so every later reader takes the
run's roster from the task file rather than from a configuration that may have changed since. A
dispatch that belongs to no task file — a fix the bug flow hands on, a research request — reads this
setting instead.

An agent declares the roster it belongs to with a `worker-roster` key in its frontmatter. The three
developer agents, `devops` and `platform-researcher` declare `tiered`; an agent that declares none
serves the one roster, which is why `architect`, `docs-dev`, `code-reviewer` and the review seats are
dispatchable. No shipped agent declares `technology`: the value is read only to recognise a task
file written before the removal, which is read as `tiered` with a warning.

A file-changing developer task must name the one technology it is written in: a
developer task without a `Technology:` line is `KW-DOC-TASKS-018`, whose hint says that a
documentation or delivery task names its role instead and needs none.

The tier for each attempt comes from the task file's difficulty and the attempts that already failed:
`tier = min(hard, rated difficulty + failed attempts)`, so an `easy` task starts on `dev-easy`,
`medium` and an unrated task on `dev-medium`, and `hard` on `dev-hard`; a failed attempt moves one
tier up and never down. The roster, the agents of each roster and the tier table are in the
[Kyber-Squad architecture](kyber-squad/architecture.md#12-the-worker-roster-and-developer-tiers).

It is not published in the `AGENTS.md` Config Reg block, unlike the paths an agent looks up
there: the task file is the record a run reads, and the CLI and the MCP server read the host
setting for themselves. The `ConfigRegConfig.WorkerRosterProperty` constant exists, but the
generated block carries no line for it and no agent instruction resolves one, so nothing depends
on it.

### Several documentation roots

Not every repository keeps its documentation in one tree. A component's `README.md` often
lives next to the code it describes, and moving it under `docs/` to bring it under
governance trades away the thing that keeps it honest — its proximity to the code. So
`docs-root` takes a list as readily as a directory:

```yaml
ontology:
  docs-root:
    - docs
    - network_manager
    - automation
    - lab
```

Every root is walked with the same rules, and four things follow from the order:

- **The first root is the primary one.** `docs init` scaffolds into it, and it is the root
  named in the `KW-DOC-SPEC-001` hint that points an author at the ontology reference.
- **The catalog is still one file.** By default `<first root>/catalog.md`; `catalog-path`
  moves it. A `catalog.md` in any other root is an ordinary document contributing no
  vocabulary — a component invented in one module's table must not become valid in every
  other. A catalog outside every root is still parsed and validated as a document, so it
  does not lose its own frontmatter checks by moving.
- **`excluded-files` entries stay relative to a root**, so `vendored/upstream.md` skips
  that file under whichever root it appears in. `excluded-segments` applies everywhere, as
  before.
- **Ids are unique across all roots.** Two roots holding a `README.md` need two ids;
  `KW-DOC-SPEC-006` fails the collision either way, and prefixing with the root —
  `automation/readme` — is the convention that scales.

Roots may overlap. A document under two of them is loaded once, and a duplicate root is
dropped rather than reported. A root that is absolute or escapes the repository is
**`KW-CONFIG-001`**.

`--docs-root` overrides the configured roots for one run and repeats: `--docs-root docs
--docs-root automation`.

### The archive exclusion earns its default

`archive` is excluded because an archived plan is not current guidance, and a corpus that
returns one has actively misled its caller. This pairs with the authority weighting in
[retrieval](docgraph/retrieval.md), which demotes plans and superseded documents that are
still in scope.

## Documentation analysis

The entire `docs-analysis` section is optional. Presets establish the defaults below; the
individual values are advanced overrides rather than a required tuning exercise.

| Key | Default | Effect |
|---|---|---|
| `statuses` | `[current]` | Existing ontology statuses eligible for claim extraction |
| `glossary-path` | `<first-docs-root>/glossary.md` | Managed glossary, always beneath a configured docs root |
| `verdict-confidence` | `0.80` | Minimum imported confidence for a durable classification or suppression |
| `search.mode` | `hybrid` | `graph`, bounded `hybrid`, or explicitly expensive `high-recall` |
| `search.min-claim-tokens` | `5` | Claims below this token count are not compared |
| `search.lexical-candidate-threshold` | `0.45` | Minimum lexical evidence for ordinary candidacy |
| `search.lexical-duplicate-threshold` | `0.90` | Lexical near-duplicate threshold |
| `search.semantic-candidate-threshold` | `0.78` | Minimum semantic evidence for candidacy |
| `search.semantic-duplicate-threshold` | `0.92` | Semantic near-duplicate threshold |
| `search.terminology-context-threshold` | `0.30` | Maximum contextual similarity for divergent senses |
| `search.max-neighbors-per-claim` | `10` | Per-source top-k bound |
| `search.max-code-neighbors` | `50` | Code nodes above this degree are non-discriminating and skipped |
| `search.max-candidates` | `500` | Hard analysis/review candidate cap |

`graph` compares global exact duplicates plus graph neighbors. `hybrid` adds a sparse
corpus-wide inverted-index fallback without an all-pairs scan and is the default.
`high-recall` broadens lexical comparison and, when embeddings are enabled, performs a
global exact cosine first pass. That first pass is explicitly quadratic and is outside
the 10-second default-path target. See [analysis and review](docgraph/analysis.md).

### Embeddings are local, optional, and persistence-gated

`embeddings.mode` is one of:

| Mode | Behavior |
|---|---|
| `off` | Default. Never constructs or invokes an embedding provider. |
| `prefer` | Uses cached/local embeddings when safe; warns and falls back to lexical analysis otherwise. |
| `required` | Treats an unavailable provider or unsafe cache as an operational error. |

When mode is `prefer` or `required`, `endpoint` and `model` are required. `dimensions` is
optional; the compatible request always sends batched string input, the model, and
`encoding_format: float`. `batch-size` defaults to 64 and `timeout-seconds` to 60.
`api-key-env` names an environment variable; it is not the token itself.

The endpoint must be an absolute HTTP(S) URI whose every resolved address is loopback:
`localhost`, the full `127.0.0.0/8` range, or `::1`. Kyber-Weave validates again when the
socket connects and disables redirects, so a local name or response cannot escape to a
remote endpoint. Credentials and headers are not logged or persisted.

Embedding calls are also gated by `.kyber-weave/.gitignore` effectively protecting the
narrow `cache/` path and by the cache not already being tracked. Without that proof,
Kyber-Weave sends no document text. `prefer` falls back; `required` fails. `docs init`
safely merges the ignore entry for new and existing hosts.

## Arbiter configuration

> **Experimental.** The Arbiter is off by default and stays off until a repository or user turns it on
> with `kyber-weave arbiter install`. Its rules and hooks may change between releases.

The `arbiter:` section governs the [Kyber Arbiter](kyber-arbiter/architecture.md). With no
section, the Arbiter is disabled, the provider is `none`, and all 33 shipped rules are
enabled. Hooks render only when `enabled` is true.

```yaml
arbiter:
  enabled: true
  provider:
    kind: none            # none (default) | systemone
    endpoint: https://api.typesafe.ai/v1   # or http://localhost:11434/v1 for Ollama
    model: jev-1.14.0     # pinned; jev-1.13.0 stays supported; locally nimble or tev1
    timeout-ms: 3000
  rules:
    - id: KW-ARB-SCOPE-002
      confidence-at-least: 0.85
    - id: HOST-MIGRATIONS-001
      trigger: delegate
      question: Does the task touch database migrations?
      answers: [touches, clear]
      decide:
        - when: { fact: plan.task.files, intersects: ["src/**/Migrations/**"] }
          answer: touches
      effects: { touches: escalate, clear: allow }
```

A host may tune a shipped rule by id through `enabled`, `confidence-at-least` /
`probability-below`, `effects` and `shadow` only; any other field fails as `KW-ARB-CONFIG-005`.
Host rule ids must not start with `KW-ARB-`. The per-user
`~/.config/kyber-weave/arbiter.yml` override may hold `provider:` and nothing else, and
replaces the repository's provider field by field. The API key never appears here — or in
any hook or MCP file: it resolves from `TYPESAFE_API_KEY`, then the OS credential store
entry for the endpoint origin. A loopback endpoint needs no key and is sent none, and no key is sent over plain HTTP. The environment key serves an endpoint other than TypeSafe's
only when your own `arbiter.yml` names it; one set only in the repository's configuration
needs a stored key. To use OpenRouter, set `endpoint` to
`https://openrouter.ai/api/v1` and `model` to `typesafe/jev-1.14` or `typesafe/jev-1.13`. See
the [runbook](kyber-arbiter/runbook.md) for `setup`, `status`, and `doctor`.

The user-level `~/.kyber-weave/kyber-weave.yml` may also hold `arbiter.global.targets`.
This list records which harness targets are installed at global scope, and it is valid only
in the home config. A project config file that declares `arbiter.global` fails as
`KW-ARB-CONFIG-011`; the project docs and runtime hook checks treat that as a project-scope
configuration error rather than a user-level setting. A `--global` `squad install` or
`squad update` reads `~/.kyber-weave/kyber-weave.yml` as this user-level file, not as a
project config, so the `arbiter.global` block it holds is accepted. This holds whatever root a
legacy single-root global receipt anchors at. A home without that file falls back to the
project loader, which reads a legacy root-level `kyber-weave.yml` there. At runtime, a global hook that finds a
project config with `arbiter.enabled: true` evaluates a Claude dispatch under the project's configuration
unless the project sets `arbiter.enabled: false` or a project hook covers the dispatch. An Antigravity,
OpenCode, Factory, Cursor, Pi, Command Code or Copilot dispatch in a project with no project hook for that harness
gets its task prompt inserted, without an Arbiter evaluation; so does a Codex, Devin or Kilo dispatch. When the project
has its own hook, the user-level hook logs `deferred-to-project` and lets that hook decide. Global state and the per-root ledger live
under `~/.kyber-weave/arbiter/projects/<root-key>/`, while the target registry remains in the
user config at `arbiter.global.targets`.

`arbiter.disabled-targets` lists the harness targets the Arbiter is off for, such as `[copilot, kilo]`. It is valid
in a project config and in the user config. `arbiter uninstall` adds the target to the file of its scope, and
`arbiter install` removes it. A global uninstall creates the user file when there is none; a project uninstall never
creates the project's. For a listed target the dispatch hook inserts the task prompt
and evaluates nothing, and the worker and conductor guards say nothing
([uninstall keeps prompt insertion](kyber-arbiter/architecture.md#uninstall-keeps-prompt-insertion)). The user list
does not apply in a project that sets `arbiter.enabled: true`, and the two guards stay on where the project
configuration cannot be read.

### Savings keys

These keys sit beside `provider`, `rules` and `stores`. The first four keys are read and
validated in phase 1. Model targeting uses `mode`; the shipped developer tiers fix the difficulty
table and ladder, so `difficulty-profiles` and `ladder` are both refused. In `shadow` (the default)
the two model rules are logged and nothing is delivered; `enforce` writes the chosen model onto the
dispatch; `off` disables both rules. The store and bot-login keys are validated now. The store
keys are read by the run stores in phase 3. The bot logins are validated (a blank entry is
refused) and read by the comment triage: a summary
comment's rows are classified only when its author is listed here or ends `[bot]`.

```yaml
arbiter:
  model-targeting:
    mode: shadow                 # off | shadow | enforce
  stores:
    max-item-bytes: 16384        # 1 to 1048576
    retain-days: 14              # at least 1
  comment-triage:
    bot-logins: []               # blank entries are refused
  dispatch-budget:
    minutes: 15                  # at least 1
    tool-calls: 150              # at least 1
    call-minutes: 5              # at least 1
  rules:
    - id: KW-ARB-SCOPE-002
      shadow: true               # step-1 shipped rules only
```

| Key | Default | Accepted values | Refused with |
|---|---|---|---|
| `model-targeting.mode` | `shadow` | `off`, `shadow`, `enforce` | `KW-ARB-CONFIG-012` |
| `model-targeting.difficulty-profiles.easy` / `standard` / `hard` | `fast` / `general` / `dev-hard` | None: the shipped developer tiers fix the table, so remove the key | `KW-ARB-CONFIG-012` |
| `model-targeting.ladder` | `[fast, general, dev-hard]` | None: the shipped developer tiers fix the ladder, so remove the key | `KW-ARB-CONFIG-012` |
| `stores.max-item-bytes` | `16384` | 1 to 1048576 | `KW-ARB-CONFIG-015` |
| `stores.retain-days` | `14` | At least 1 (values above 3650 are clamped to 3650 when swept) | `KW-ARB-CONFIG-015` |
| `comment-triage.bot-logins` | `[]` | Non-blank login names | `KW-ARB-CONFIG-015` |
| `dispatch-budget.minutes` / `tool-calls` | `15` / `150` | At least 1. One turn of a developer or docs dispatch may run this long, or make this many tool calls, before the worker guard denies its next call (`KW-ARB-BUDGET-001`). Idle time between turns is not counted, and a rework sent to the same agent starts a fresh turn | `KW-ARB-CONFIG-015` |
| `seat-budget.minutes` / `tool-calls` / `call-minutes` | `3` / `30` / `2` | At least 1. The same limits for one review council seat (`review-lens`, `review-triage`). Past them the guard denies every read and tells the seat to return what it has with a `Budget reached, not examined:` line; its seat-file write is still allowed (`KW-ARB-BUDGET-001`) | `KW-ARB-CONFIG-015` |
| `dispatch-budget.call-minutes` | `5` | At least 1. A gap longer than this between two tool calls of one such dispatch, where the earlier call started a process (a shell command, or a read that waits on a running shell), means that process hung: the guard denies the next call once, telling the worker to stop it and record the work as not verified. The guard raises this limit to the longest timeout declared on any `review.task-gates` or `review.technology-gates` entry, plus one minute for the model's turn, so a gate the repository allows to run is never taken for a hung one. A call that starts no process (a file read) is never judged (`KW-ARB-BUDGET-001`) | `KW-ARB-CONFIG-015` |
| `rules[].shadow` | Per rule | `true` or `false`, on a step-1 shipped rule | `KW-ARB-CONFIG-014` on `KW-ARB-DIFFICULTY-001` and `KW-ARB-LADDER-001`, which take their state from `mode` |

`KW-ARB-CONFIG-015` also refuses a host rule that uses `for-each`, or an effect only a shipped rule
may use. A semantic profile is one of `architect`, `deep-planning`, `dev-hard`, `fast`, `general` or
`reviewer`, never a concrete model id.

Limits: `mode` also drives the `KW-ARB-MODEL-001` doctor check, and it is the only switch for the two
model rules. A bad value in any of these keys makes the config loader throw, so the hook denies a task
dispatch, naming the file and the error, and logs `KW-ARB-HOOK-001`
([ADR 0072](adr/0072-the-arbiter-blocks-only-on-machine-facts-and-confident-model-answers.md), decision 3).
It does not skip only the affected rule, as the design intended. This repository's
own `.kyber-weave/kyber-weave.yml` sets none of these keys.

### Gate `applies-when`

A review gate may declare the paths it applies to:

```yaml
review:
  gates:
    - id: ts-typecheck
      run: [npm, run, --prefix, dash, typecheck]
      blocking: true
      applies-when:
        paths: ["dash/**"]
```

With `review gates --base <ref>`, a gate whose patterns match no changed path is not
executed and is reported as not applicable (`KW-REVIEW-026`, Info) — neither passed nor
failed. Without `--base`, every gate runs. `run` stays argv, as `.kyber-weave/kyber-weave.yml`
requires.

## Squad configuration

The `squad:` section governs agent and skill deployment via `kyber-weave squad`.

| Key | Default | Effect |
|---|---|---|
| `bundle` | `full` | The Squad bundle to install (`full` in v1) |
| `version` | `null` | Optional exact version pin; must match the running CLI version |
| `targets` | `[]` | Explicit targets to deploy; non-empty list replaces auto-detection |
| `exclusions` | `[]` | Target harnesses to exclude from deployment |
| `translation` | `best-effort` | Capability translation mode (`best-effort` in v1) |

### Merge and override semantics

- **Targets**: An omitted or empty `targets` list leaves target selection to filesystem auto-detection. Specifying a non-empty `targets` list in configuration disables auto-detection. CLI `--target` flags completely replace configured targets.
- **Exclusions**: Configured exclusions and CLI `--exclude` arguments are combined (unioned) after expanding `all`. Exclusion can only narrow the deployed target set.
- **Version**: When omitted, installation uses the running CLI version. When specified, `squad.version` must match the CLI's semantic `X.Y.Z` version.
- **Validation**: Unrecognized bundles, invalid target tokens, or unsupported translation modes fail immediately with `KW-CONFIG-001`.

Model selection is not part of this file. Each deployed agent names a semantic model profile,
and a user-owned preset selects the concrete model per harness. See
[Model profiles and presets](kyber-squad/model-profiles.md).

## Review

The `review:` section declares the deterministic gates and the ready-queue
concurrency cap (see `ReviewConfig`):

| Key | Default | Effect |
|---|---|---|
| `council.enabled` | `false` | **Experimental.** Whether the end-of-run review council runs: `code-reviewer` and its lens seats, and the review loop after it. Off, the conductor and bug-crusher go from the documentation closeout straight to the archive and delivery, and the pull request says the council was off. Task gates (`task-gates`, `technology-gates`) run either way. `kyber-weave run start` prints `review-council: on` or `review-council: off` |
| `max-concurrent-workers` | `4` | Maximum concurrent workers the ready-queue dispatcher may run. A positive integer; `0` or a negative value is a configuration error (`KW-CONFIG-001`) |
| `council-deadline-seconds` | `600` | Wall-clock budget for a `review gates --deadline` run, which the council passes. Each gate runs for the shorter of its own `timeout-seconds` and the time left; every gate still running at the deadline (a `concurrent` gate declared earlier included), every gate not yet started, and a gate stopped by its own timeout are reported as not run (`KW-REVIEW-039`, a warning) and left out of the exit code. Without `--deadline` (CI, task gates, pre-push) no run deadline applies and a timed-out blocking gate fails the run as before. `--deadline` is refused with `--gate` and `--agent`. A positive integer; `0` or a negative value is a configuration error (`KW-CONFIG-001`) |
| `parallelism` | `2` | The most gates a `review gates` run has running at one time, `concurrent` or not. Gates still start in declaration order and each waits for the one before it unless it is `concurrent`, so a host that declares none sees no change; the bound stops several gates marked `concurrent` from piling onto one machine's cores. It does not make gates overlap by itself: only gates the host marks `concurrent` do, and the runner cannot know whether two gates share build output. A positive integer; `0` or a negative value is a configuration error (`KW-CONFIG-001`) |
| `gates` | `[]` | Repository-wide deterministic gates, started in declaration order; each waits for the one before it unless that one is `concurrent` |
| `task-gates` | empty | Per-agent gates each developer runs on its own change, keyed by agent slug. An entry here is read first, so it is the path a task with no technology, or the old agent-keyed roster, still uses |
| `technology-gates` | empty | Per-technology gates each developer runs on its own change, keyed by technology name. Read after the agent's own entry and before the shipped technology map; a parent technology resolves the same way |
| `policy.fix-level` | `minor` | How much of what a review finds is fixed in the run; each level includes the ones before it: `critical` (failed blocking gates and critical findings: data loss, a security hole, corruption, behaviour that breaks silently), `major` (also major findings: the change is wrong or fails under conditions a normal user reaches, a comment or document statement is wrong or misleading, or a file or type sits against the documented structure), `minor` (also minor findings: real but bounded, such as a narrow edge case, a missing test for a stated behaviour; the default) and `nitpick` (also nitpicks: purely stylistic points with no effect on how the application operates). Findings below the level are listed in the pull request notes; nitpicks below it appear only in the review report. It decides what is fixed, not what blocks: `policy.strictness`, `major-count-blocks` and `min-confidence` decide that. The retired `policy.minor-findings` key still reads, as `major` for `follow-up` and `minor` for `fix`. The severity it reads is the host's where the review guidance's `Severity overrides` section grades the finding ([review guidance](code-review/architecture.md#review-guidance)) |
| `test-map` | empty | Source glob to the fully qualified test classes that cover it. A task gate's `{tests}` token expands from this map first and from the `<Stem>Tests` naming convention second; a change no class covers skips the gate with `KW-REVIEW-026` rather than passing it |

Task gates are resolved in one order by `TaskGateResolver`: the agent's own `task-gates` entry,
then `technology-gates.<technology>`, then the `task-gates` entry of the technology agent the
shipped map names, then the same two steps for the parent technology the standard's `builds-on`
key names. The first entry that exists is the task's whole gate list; lists are never merged and
no gate is added. A task that names a technology and resolves nothing is refused with a non-zero
exit and a message naming both `technology-gates.<technology>` and the technology's agent entry.
A task with no technology keeps the old behaviour: no entry is a warning and an empty report. This
repository gives each developer tier (`dev-easy`, `dev-medium`, `dev-hard`) an agent entry that holds every
gate of `technology-gates` once, so a tier still runs the gates its change selects when the task names no
technology; because the agent's entry is read first, a gate added to a technology must be added to those
entries too (`TaskGatesRepositoryConfigTests` fails when it is not).

An agent-keyed entry whose agent the removal phase deletes keeps resolving this way for two minor
releases, and `docs validate` warns about it — under `worker-roster: tiered`, where that agent is a
thing of the past — naming `kyber-weave review migrate-task-gates`, which rewrites the entry as a
`technology-gates` one and shows the change before writing it.

```yaml
review:
  technology-gates:
    csharp:
      - id: dotnet-build
        run: [dotnet, build, -c, Release]
        blocking: true
    typescript:
      - id: ts-typecheck
        run: [npm, run, --prefix, dash, typecheck]
        blocking: true
```

Every .NET `dotnet build` invocation in the gate path carries
`-nr:false -p:UseSharedCompilation=false` (no MSBuild node reuse, no shared
Roslyn compilation across workers). Every `dotnet` task gate isolates its build
output under a per-task path: `--artifacts-path .agent_scratchpad/{task}/artifacts`
where the command accepts it, otherwise
`-p:BaseOutputPath=.agent_scratchpad/{task}/artifacts/bin/` and
`-p:BaseIntermediateOutputPath=.agent_scratchpad/{task}/artifacts/obj/`. A gate
that names `{task}` refuses the run when no `--task` slug was given.

```yaml
review:
  max-concurrent-workers: 4
  council-deadline-seconds: 600
  parallelism: 2
```

`test-map` is what lets a task gate run tests at all: this repository's single product test project
takes about 25 minutes with coverage, so a gate that ran it per task would cost far more than the task.
Each entry maps one source glob to the fully qualified classes that cover it, and a `{tests}` token in
a task gate's `run` becomes those class names. A changed path the map does not cover falls back to the
`<Stem>Tests` naming convention, and a path no existing test file answers leaves the gate skipped
(`KW-REVIEW-026`) rather than running a filter that matches nothing and exits zero. The rules the token
follows are in [the review council architecture](code-review/architecture.md#the-tests-a-task-gate-runs).

```yaml
review:
  test-map:
    "src/KyberWeave.Application/Review/TaskGateSelectionService.cs":
      - KyberWeave.Tests.TaskGateSelectionTests
```

A gate may set `full-suite: true` (a boolean, default `false`). It marks a gate that runs the full product
suite; the shipped `test`, `ts-test` and `cargo-test` gates set it. Such a gate runs only when the caller
declares itself the review council or CI with `--council`, or when stdin is a terminal. Otherwise the gate is
reported as a refused blocking failure (`KW-REVIEW-033`, a gate that never started) and not run. The other gates still run,
unless the caller asked for the whole suite with `--all`: under `--all` a refused gate ends the run at once,
with no gate started and exit `1`, because the declared suite cannot be delivered.

A gate may set `requires-paths`: a list of repository-relative paths the gate needs before it can start. `ts-typecheck`, `ts-test` and `ts-lint` declare both `dash/node_modules` and `dash/web/node_modules`; `ts-reachable` declares `dash/node_modules` only. When a listed path is absent the gate does not start — it reports
`exitCode: -1` and `outcome: "notStarted"` under `KW-REVIEW-033`, at Error when the gate is blocking and at
Warning otherwise, with a summary that names the path and the install that unblocks it. It never passes, and it
never reads as a code failure. A `--council` or `--all` run does not wait to find out: before any gate or
index sync it checks every gate it would start, and when any path is missing it refuses the whole run in seconds
(exit `1`, one `KW-REVIEW-033` error per missing path naming the gate, the path and its fix, an empty `--out`
report). Only a scoped run keeps the per-gate "not started" result. A path ending in `node_modules` gets the fix
`npm install --prefix <the folder beside it>`. An empty list, an empty entry, an absolute path, or a path containing `..` is
refused when the configuration loads, so an entry that could never name something inside the repository never
reaches a run.

A gate may set `concurrent: true` (a boolean, default `false`). Such a gate starts at its place in the declared
order, so every gate declared before it has finished, and then runs alongside the gates declared after it
instead of holding them up. The report still lists it at its declared place. It is stopped at its own
`timeout-seconds` like any gate and reported as timed out, never as passed. A run given `--stop-on-failure`
that meets a blocking failure stops a concurrent gate that is still running and leaves it out of the report,
as it does the gates that never started. No gate in this repository sets it. Set it only on a gate that neither reads nor writes what later gates
produce; the runner does not check that.

### `review.skeptic`

What a [Code Skeptic](code-review/code-skeptic.md) review needs before it starts, what it skips, and what it may cost:

| Key | Default | Effect |
|---|---|---|
| `minimum-severity` | `minor` | The lowest severity the review reports: `critical`, `major`, `minor` or `nitpick`. Checks that can only find less are not run, so a higher setting also costs less |
| `require-test-proof` | `true` | A project with tests must prove that they passed on exactly the code under review (`review test-proof`), or the review stops before any model runs. A project without tests needs no proof |
| `test-command` | `[]` | The command that `review test-proof` runs, as a list of arguments. It can also be given after `--` |
| `coverage` | `false` | List the changed lines that no test ran. The test command must write a Cobertura report |
| `deliberate-mistakes` | `false` | Make small mistakes in the changed C# lines of a copy of the project, and list the ones no test notices. Also try each mistake that a worker names. It takes minutes |
| `mistake-test-projects` | `[]` | The test projects that must notice a mistake, as globs. Empty takes every unit test project that reaches the changed code |
| `max-tokens` | `30000000` | The most tokens one review may use, input and output together, by an [estimate](code-review/code-skeptic.md#what-it-costs). Work that does not fit is left out and named |
| `rule-sources` | see below | Where the project wrote its rules down, to make [structure rules](code-review/code-skeptic.md#structure-rules) from |
| `tools` | `[]` | Linters and analyzers of the project that the review runs, described [below](#analysis-tools). None runs unless it is listed |

A `rule-sources` entry is a file, a folder (all Markdown files below it) or a glob. An entry that starts with `!` leaves files
out and needs quotes. When two files disagree, the place that is named first decides. An entry that matches no file is
reported. Without the setting the sources are `REVIEW.md` and, in every folder of `ontology.docs-root`, `standards` and
`rules`, without `standards/skills` and without `README.md` files.

```yaml
review:
  skeptic:
    minimum-severity: minor
    rule-sources: [REVIEW.md, team/handbook, .cursor/rules/*.mdc, "!team/handbook/archive"]
    test-command: [bash, scripts/unit-tests-with-coverage.sh]
    coverage: true
    deliberate-mistakes: true
```

#### Analysis tools

A Code Skeptic review can run any tool that writes a report in SARIF 2.1.0, a common format for linters. It runs the tool on a
copy of the code before the change and on a copy after it, and only what is new counts. The project installs the tool itself.

| Key | Default | Effect |
|---|---|---|
| `id` | required | A short name, which the report uses |
| `run` | required | The command, as a list of arguments. It runs in the root of the copy. Write `{report}` where the tool takes the file for its report, or `{report-folder}` when it writes several. Use only one of the two. In a folder, only files whose names end in `.sarif` count |
| `include` | every change | Globs. The tool runs only when a changed file matches one |
| `findings` | `[]` | The rules whose new results are findings, each Minor. New results of other rules are only counted, in one line of the report |
| `exit-codes` | `[0]` | How the tool ends when it worked. Many linters end with another code when they find something, so list that one too |
| `timeout-seconds` | `900` | How long one run may take |

```yaml
review:
  skeptic:
    tools:
      - id: compiler
        run: [dotnet, build, My.slnx, --no-incremental, -p:TreatWarningsAsErrors=false,
              "-p:ErrorLog={report-folder}/$(MSBuildProjectName).sarif%2Cversion=2.1"]
        include: ["**/*.cs"]
        findings: [CS0219, CA2000]
      - id: resharper
        run: [bash, -c, "dotnet build My.slnx && jb inspectcode My.slnx --no-build --no-updates --format=Sarif \"--output=$0\"", "{report}"]
        include: ["**/*.cs"]
        findings: [UnusedMember.Global, InvalidXmlDocComment]
      - id: eslint
        run: [bash, -c, "npm ci --ignore-scripts && npx eslint . -f @microsoft/eslint-formatter-sarif -o \"$0\"", "{report}"]
        include: ["**/*.ts", "**/*.tsx"]
        exit-codes: [0, 1]
        findings: [no-unused-vars]
      - id: clippy
        run: [bash, -c, "set -o pipefail; cargo clippy --message-format=json | clippy-sarif > \"$0\"", "{report}"]
        include: ["**/*.rs"]
        findings: ["clippy::unwrap_used"]
      - id: swiftlint
        run: [swiftlint, lint, --quiet, --reporter, sarif, --output, "{report}"]
        include: ["**/*.swift"]
        exit-codes: [0, 2]
        findings: [force_cast]
```

What to know before adding one:

- **The copy holds only files that git knows or would add.** There is no `.git`, and no `node_modules` or build output unless
  git tracks them, so the command must restore what it needs. Files that are links are left out too, because a link can lead
  out of the repository. In the copy after the change a script has no permission to run, so call it as
  `bash scripts/lint.sh`.
- **A tool that did not do its work is never a pass.** When it is missing, ends with another exit code, takes too long or writes no
  complete report, the review is `INCOMPLETE` and says why. One case counts although the time ran out: the file `{report}` is
  complete by then.
- **No tool runs with `--pull-request`.** Most of them build the project, and a build can run any code in it. The report says so.
- **The result before the change is kept** in `.kyber-weave/cache/analysis-tools/`. The next review from the same commit runs
  the tool once, as long as the command and the version of the tool stay the same. The version is the one in the tool's report.
  After an update of a tool that writes none there, delete that folder.
- **A tool may stay open.** ReSharper's `inspectcode` 2026.2.4 writes its report and then never ends, also on a project of three
  lines. A tool with `{report}` is stopped when exactly that file is complete and has not changed for ten seconds.
- **Build before ReSharper, and pass `--no-build`.** When that version has to build the project itself, it hangs before it writes
  a report, and the review says it was not done in time. To check only some folders, add `--include`; its paths count from the
  folder of the solution.
- **A program that is not found may need its full path.** On macOS, `~/.dotnet/tools` is often not where programs are looked for.

Only the `compiler` and `resharper` forms were run with this command. The other three follow the documentation of each tool. ESLint needs the
package `@microsoft/eslint-formatter-sarif` and Clippy the program `clippy-sarif`, both free. ReSharper's command line is free
to use but not open source.

## Harness profiles

Harnesses differ in what they can express, so [agent parity](context-hygiene/agents.md)
cannot mean byte equality.

| Key | Effect |
|---|---|
| `directory-name` | The folder this harness reads, e.g. `.cursor` |
| `supports-native-parent-agents` | Whether the harness expresses parent/sub-agent relationships natively |
| `mapped-role-skill-overrides` | Role-name mappings where a harness names the same role differently |

Set these so a legitimate capability difference is not reported as `KW-AGENT-SYNC-002`
drift.

## MCP servers

The `mcp:` section declares the MCP servers this repository's agent instructions rely on.
`docs init` checks the declaration against each harness's repository-scope configuration,
and `docs mcp-wire` writes the gaps into the harnesses an operator names; the recipes, the
verbs, and their exit codes are in the [MCP
runbook](docgraph/mcp-runbook.md#checking-and-wiring).

The check reads **repository scope only**, so both ways a path can leave the repository are
refusals rather than reads. A configuration under a home directory is never opened. A
repository-scope path that is a symbolic link is refused as well — the check reports it as a
symbolic link it did not read, and neither repair verb writes through it, because the bytes
would land in whichever file the link names. A linked configuration is therefore checked
against nothing: the report says the server is not wired until a real file stands in the tree.
A repository-scope file this process may not inspect is refused for the adjacent reason: a
denied file cannot be told from an absent one, so it is reported as a gap and no repair is
offered for it either.

| Key | Default | Effect |
|---|---|---|
| `required-servers` | empty | The declared servers, keyed by the name an MCP client sees — today `kw-docs`, `kw-dash`, `kw-arbiter`, and `codegraph` for a repository that wants an index |
| `required-servers.<name>.command` | required | Launch command as argv — the program first, then each argument. Never a shell line, for the same reason `review.gates` takes argv |
| `required-servers.<name>.provenance` | required | `first-party` (a binary Kyber-Weave itself ships, today `kyber-weave-mcp`) or `third-party` (one the operator installs). It decides which repair an absent binary gets, not whether the server is checked. `first-party` is bound to the shipped binary: it is accepted only when the command's program is `kyber-weave-mcp` |
| `required-servers.<name>.level` | `required` | `required` reports a missing server as a warning; `recommended` reports the same line at `info` |
| `required-servers.<name>.install` | none | Free-text manual install command, printed verbatim when the binary is absent. Never executed — Kyber-Weave installs no external software |

```yaml
mcp:
  required-servers:
    kw-docs:
      command: [kyber-weave-mcp, --repo-root, .]
      provenance: first-party
      level: required
    codegraph:
      command: [codegraph, serve, --mcp]
      provenance: third-party
      level: recommended
      install: codegraph init .
    kw-dash:
      command: [kyberdash, mcp]
      provenance: third-party
      level: recommended
      install: curl -fsSL https://raw.githubusercontent.com/dpalfery/kyber-weave/main/scripts/install.sh | sh -s -- --prerelease
```

**`kw-dash`** is the read-only KyberDash analytics server (`kyberdash mcp`), not
`kyber-weave-mcp`. Declare it when this repository's agents should use KyberDash analytics
from checked-in harness wiring; setup for every harness is
[KyberDash MCP (`kw-dash`)](dash/mcp.md). `docs init` never adds `kw-dash` automatically.

`docs init` scaffolds the section with exactly one server — `kw-docs`, launched
`kyber-weave-mcp --repo-root .`, first-party — when it creates a host configuration, and
appends it, leaving every other byte alone, when an existing file has none. An existing
section is never rewritten: it is host-owned from then on. The append is textual, so it
survives the file's own encoding and line endings: the section is recognised under CRLF, LF,
or lone-CR endings and past a UTF-8 byte-order mark, the lines it adds take the ending the
file uses most, and the operator's trailing blank lines are returned unchanged.

The product default is **no servers at all**. An absent section behaves exactly as it did
before this key existed, and upgrading never invents a declaration a host did not make. The
host's map **replaces** the inherited one rather than merging into it, so removing a server
from your own section retracts it; a union would keep reporting a dependency nobody declares.
Unknown keys are ignored, as in every other section. A declaration that gives a server a
blank name, names no command, carries an empty argument, claims `first-party` for a command
that does not run `kyber-weave-mcp`, or gives an unrecognised `provenance` or `level` fails
the load as `KW-CONFIG-001`, naming the section and the server at fault.

**The `codegraph` declaration does more than the wiring check.** It is the switch the docs MCP
server reads: a repository that lists `codegraph` here gets the index refresh on its tool calls,
and has its tools fail with `STATUS: TOOL_FAILURE` when the index cannot be read. A repository that
never declared it takes no index lock and reports nothing, so a host that wants nothing to do with
CodeGraph keeps working unchanged — the same reason the default is no servers at all. `docs init`
leaves the entry commented out in the scaffold, so turning it on is a deliberate edit. See
[the response contract](docgraph/mcp-runbook.md#the-server-refreshes-codegraph-and-its-tools-fail-when-it-cannot).

**`first-party` is a claim about who ships the binary, so it is refused when it is untrue.**
The provenance decides the remedy an absent binary gets, and the first-party remedy is
"this Kyber-Weave installation is broken; run `kyber-weave update`" — advice about a program
the repository never installed if the server were somebody else's. The claim is therefore
checked against argv[0] at load time, and the comparison is a case-insensitive filename
**equality** — a directory prefix and the `.exe` suffix a Windows install appends still
count, but a program that merely carries the shipped name inside it does not. Declare a
binary you install yourself as `third-party`, whatever it does.

The declaration is independent of Squad: it is not Squad's `toolchain.yml`
`required-mcp-tools` roster and not `products/kyber-squad/mcp.json`, and neither is read by
the check or the repair.

## This repository's own config

Kyber-Weave governs its own documentation with three overrides —
[`.kyber-weave/kyber-weave.yml`](../.kyber-weave/kyber-weave.yml). The docs root moves to
`docs/`, the inherited exclusions are cleared, and three technologies are declared: this
repository writes C#, TypeScript, and the tests that pin them. Everything else is product
default, which is the intended shape of a host config.

## Related

- [The documentation ontology](documentation-ontology.md) — what these keys configure
- [Kyber Arbiter architecture](kyber-arbiter/architecture.md) — engine, rules, and harness facts
- [Kyber-Squad architecture](kyber-squad/architecture.md) — deployment and lowering engine
- [Kyber-Squad onboarding](kyber-squad/onboarding.md) — usage and lifecycle guide
- [Agent harness governance](context-hygiene/agents.md) — what the profiles affect
