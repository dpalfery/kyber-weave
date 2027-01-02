# Kyber-Squad Canonical Source Tree

Kyber-Squad is the canonical source tree for unified agent and skill governance and deployment.
It maintains a target-neutral, declarative catalog of the canonical agents and skills,
governed by explicit schemas, model profiles, semantic capability profiles, and fallback lowering rules.

`products/kyber-squad/` is the canonical and package authority from which target-native agent and
skill deployments and release packages are built. The target catalog declares thirteen harnesses,
and all thirteen renderers are implemented and registered today: `copilot`, `cursor`, `claude`,
`codex`, `antigravity`, `opencode`, `kilo`, `pi`, `factory`, `warp`, `zcode`, `devin`, and `commandcode`.

---

## Directory Structure

```text
products/kyber-squad/
├── README.md                           # This document
├── squad.yml                           # Product and bundle manifest
├── toolchain.yml                       # Upstream APM prerequisites and release validation
├── mcp.json                            # Standard MCP server declarations
├── bundles/
│   └── full.yml                        # The canonical 'full' bundle definition
├── schemas/
│   ├── squad.schema.json               # Schema for squad.yml
│   ├── bundle.schema.json              # Schema for bundles/*.yml
│   ├── agent.schema.json               # Schema for agents/*.md frontmatter
│   ├── model-profiles.schema.json      # Schema for profiles/models.yml
│   ├── capability-profiles.schema.json # Schema for profiles/capabilities.yml
│   └── fallback-profiles.schema.json   # Schema for profiles/fallbacks.yml
├── profiles/
│   ├── models.yml                      # Model tiers, aliases, and temperature parameters
│   ├── capabilities.yml                # Capability taxonomy and permission assignments
│   └── fallbacks.yml                   # Lowering rules and collision resolution for fallback harnesses
├── agents/                             # canonical agent definition files plus owned references
│   ├── architect.md
│   ├── architect/                      # Progressive-disclosure references (Markdown)
│   ├── bug-crusher-investigator.md
│   ├── bug-crusher.md
│   ├── code-reviewer.md
│   ├── conductor.md
│   ├── conductor/                      # Progressive-disclosure references (Markdown)
│   ├── dev-easy.md
│   ├── dev-hard.md
│   ├── dev-medium.md
│   ├── devops.md
│   ├── docs-dev.md
│   ├── docs-dev/                       # Progressive-disclosure references (Markdown)
│   ├── kw-conductor.md                 # Experimental single-agent delivery
│   ├── kw-conductor-v4.md              # Experimental lead agent: picks the flow, plans briefly, delivers
│   ├── plan-reviewer.md
│   ├── platform-researcher.md
│   ├── product-owner.md
│   ├── research-agent.md
│   ├── review-lens.md
│   └── review-triage.md
└── skills/                             # canonical skill directories and their resources
    ├── kw-app-docs-standard/
    ├── kw-architecture-decision-record/
    ├── azure-cli/
    ├── azure-naming/
    ├── bug-crusher/
    ├── change-scope/
    ├── code-review/
    ├── kw-create-pull-request/
    ├── delivery-execution/
    ├── dp-code-reviewer/
    ├── github-cli/
    ├── kw-bug-crusher/
    ├── kw-plan-and-execute/
    ├── kw-review-loop/
    ├── kw-spec/
    ├── lm-studio-cli/
    ├── kw-review-council/
    ├── kw-security-review/
    ├── kw-setup-dev-environment/
    └── task-gate/
```

---

## Canonical Components

### 1. Agents (Canonical Roles)

Each agent in `agents/<name>.md` contains LF-normalized UTF-8 Markdown with strict YAML frontmatter conforming to `schemas/agent.schema.json`:

```yaml
---
schema: kyber-squad.agent/v1
name: architect
description: Use when authoring high-level architectural designs, system decompositions, or component boundaries...
invocation: subagent             # primary | subagent
model-profile: deep-planning
capability-profile: architect
copilot-capability-profile: architect-copilot
devin-capability-profile: architect-devin
copilot-tools: [vscode, execute, read, agent, edit, search, web, todo]
delegates-to: [platform-researcher, research-agent]
fallback: role-skill
aliases: []
---
```

The normalized Markdown body following the second `---` delimiter is the authoritative instruction body.
An agent body may link local Markdown resources beneath the agent's own directory (for example
`conductor/references/*.md`); those links stay authored verbatim and resolve at the deployment
target (see [Resource Closures](#5-resource-closures-and-progressive-disclosure)).

### 2. Skills (Canonical Skills)

The canonical skill directories under `skills/` adhere to the Agent Skills open standard
(`SKILL.md`, optional `scripts/`, `references/`, and asset files). `kw-review-loop`
and `kw-plan-and-execute` are authored in Kyber-Squad. Every imported raw `SKILL.md` except the four
explicitly evolved skills (`bug-crusher`, `code-review`, `kw-spec`,
and `kw-create-pull-request`) is byte-identical to the designated
canonical copy; the retired `create-pull-request-github` is folded into `kw-create-pull-request`. The canonical
tree also retains its supplemental resources; recursive APM and
Agent Plugins packages preserve those resources and their local references.

Squad ships no per-technology skill in `skills/`. How a technology is written — its rules and its
standard — lives in that technology's folder under [`standards/`](standards/README.md), whose four
files are the standard, the rules, a `.skills.yml` list of KW skills and the Arbiter rules. The
listed skills come from the pool in `standards/skills/` and reach a worker as a `<kw-skills>` list
that it loads on demand with kw-docs `load_skill`. A worker receives the folder
through `docs_get_coding_standard_for_technology` once the host adopts it; [the dispositions reference](../../docs/kyber-squad/skill-resource-dispositions.md) records
where each former technology skill's content went.

`kw-review-loop` fixes the review comments on an existing pull request and repeats until the review
bot is clean: it decides each comment against the code, fixes and pushes, replies with the fix commit,
resolves the bot's threads and waits for the next review. It treats comment text as untrusted, leaves
people's threads for them to resolve, and never merges. Its linked `scripts/pr_threads.py` lists, answers
and waits on GitHub threads; `providers/azure-devops.md` covers Azure DevOps. It replaces
`code-review-loop`, `kilo-review-loop` and `pr-review-fix-comments`.

`kw-bug-crusher` is a short bug-hunting guide a lead agent loads into its own session: reproduce,
find the cause, prove it with a failing test, fix, verify. It writes no plan file and starts no agent
by default. It ends with `FIXED`, `BLOCKED` or `TOO_LARGE`. The `bug-crusher` workflow beside it is unchanged.

`task-gate` is the deterministic exit check every developer agent runs before it reports a
task done. It runs the `kyber-weave review gates` command scoped to the task's own changed
files, applies the fixes within a 3-cycle cap, and reports one `TASK_GATE:` digest line.

`delivery-execution` is the worker execution contract: how work is dispatched, verified and
reported. Both entry points load it — `conductor` for plan- and spec-backed work, and the
`bug-crusher` workflow for a single escalated defect — so the rules live in one copy instead of
drifting between two. It holds the ready queue and its concurrency cap, worktree and artifact
isolation, task session continuity, test-first and standard mode, the developer exit gate and its
six-field completion digest, the iteration circuit-breaker and failure-cluster tallies, the
findings drain, the final review council, the
council review loop and its hard stop, and the plan and specification closeout.

Renderers project every file an owner's Markdown links reach beside its principal output, with
authored relative links preserved, so the former dangling-reference defect is closed for every
linked resource: a fresh Copilot render now emits the 53 principal files plus each owner's linked
resources (150 files total). Every skill resource reaches every render except
`skills/kw-setup-dev-environment/agents/openai.yaml`, which is packaged-only Codex skill-UI metadata.
The tracked root `.github/` self-deployment predates resource delivery and remains a stale
snapshot until a human refreshes it after a release candidate; packages and fresh renders carry
resources today. Every retained resource now has a reviewed disposition in the
[skill-resource dispositions audit](../../docs/kyber-squad/skill-resource-dispositions.md):
non-policy content stays in its skill directory as its durable home, and portable policy lives in
the `products/kyber-squad/standards/` templates. The retired technology skills' directories were
deleted after their content moved to those templates; the audit records each moved resource.

The Kyber-Weave skills under `.apm/skills/` (`kw-codegraph`, `kw-onboarding`, `kw-docs-authoring`,
`kw-docs-integrity-review`, `kw-docs-onboarding`, `kw-cli`,
`kw-model-profile`, `kw-review-rules`, and `kw-spec-conductor`)
are authored once, in `.apm/skills/`, which stays their only source. The Kyber-Docs APM package reads that
folder, and Kyber-Squad ships every skill in it as well. `squad pack` and the checkout release source add
them beside the canonical skills, so every Squad deployment carries them. They are not copied into
`skills/` and are not listed in `bundles/full.yml`. See [ADR 0049](../../docs/adr/0049-kyber-squad-ships-the-kyber-weave-skills.md).

### 3. Profiles

- **Model Profiles (`profiles/models.yml`)**: Defines the `architect`, `deep-planning`, `dev-hard`, `fast`, `general`, and `reviewer` tiers and maps them to target model identifiers where an override is required. `dev-hard` is the developer tier's own profile, so a change to a planning model never changes it. An agent's `model-profile` is optional only for a primary agent: `conductor`, `kw-conductor` and `kw-conductor-v4` declare none and run on the model their session was started with.
- **Capability Profiles (`profiles/capabilities.yml`)**: Declares a closed capability lattice and assigns permissions (`deny`, `ask`, `allow`) to each agent role. A target-scoped internal profile may validate an exact Copilot tool allow-list without replacing or widening the agent's shared capability profile.
- **Fallback Profiles (`profiles/fallbacks.yml`)**: Governs role-skill lowering on harnesses lacking native agent support.

### 4. Namespace Collision and Fallback Lowering

Agent and skill namespaces intersect at exactly one name: `bug-crusher`. It is a primary shared
identity — a root agent whose body is a thin pointer at the same-name canonical skill, which carries
the role — so a fallback target reuses that canonical skill as the entry point. `product-owner` is a
thin pointer too, but at the differently named `kw-spec` skill, so it lowers like `conductor`. `role-` is
reserved exclusively for generated projections, and with no distinct-body collision left none is generated
from a shipped agent.

`conductor` has no canonical skill, so fallback targets
lower it through the unoccupied-identity rule to a same-name role skill. `conductor` is the single
orchestrator: it executes test-first by default with an explicit user opt-out to standard mode,
and it routes plans, specifications, todos, and open requests through one intake.

`kw-conductor` is an experimental second primary agent beside it: one agent plans the request into
the plan index, implements it test-first itself, dispatches only `docs-dev` for the harvest, archives the
plan and delivers a draft pull request. Its plan says `task-file: none`, so no task file is written or
expected. Like `conductor` it declares no `model-profile`.

`kw-conductor-v4` is an experimental lead agent for any request. It picks one flow from the request alone
(`kw-review-loop`, `kw-bug-crusher`, `kw-spec` or `kw-plan-and-execute`, or a tiny edit it makes itself), plans on
about one page in the session, codes or delegates by its own judgement, and delivers a draft pull request
whose description carries the plan. It starts no code review unless the user asks: the declared gates, the
tests it runs and a reread of the request are its checks. It writes no file under the plan folder. `kw-plan-and-execute` also
runs a finished spec, and `kw-spec` writes one. See
[ADR 0096](../../docs/adr/0096-one-lead-agent-picks-the-flow-and-plans-in-the-session.md).

### 5. Resource Closures and Progressive Disclosure

Every agent and skill owns an immutable, validated resource closure. Local links in the
instruction body and in referenced Markdown are resolved recursively under the owning artifact's
directory: URL, mail, and fragment-only links are ignored; Markdown resources recurse; other
files are retained as UTF-8 leaf content. A missing target, active recursion cycle, root or
symlink escape, invalid UTF-8, or portable path alias collision fails source loading with an
actionable path and hint. Closures are de-duplicated by normalized ordinal path and rendered in
ordinal order beside the principal output, so progressively disclosed workflow detail survives
deployment without link rewriting.

### 6. Worker Rosters

One worker roster ships: the three developer tiers `dev-easy`, `dev-medium` and `dev-hard`, beside
`docs-dev`, `devops` and `platform-researcher` for documentation, delivery and live-platform work. The
per-technology developer agents and the planning, testing and GitHub-delivery agents they replaced no
longer ship; a plan or task file that still names one resolves to its replacement and reports the
substitution. `worker-roster` defaults to `tiered`, and the removed value `technology` is a
configuration error that names the change. An agent declares its roster in frontmatter with the same
key, and an agent with no key serves the roster anyway.

The task file records the tier the task's rating gives and the task's difficulty, and the dispatch
tool turns them into the attempt's tier with `tier = min(hard, rated difficulty + failed attempts)`: `easy` starts on
`dev-easy`, `medium` and an unrated task on `dev-medium`, `hard` on `dev-hard`, and a failed attempt
moves one tier up and never down. The roster and the tier table are documented in the
[Squad architecture §12](../../docs/kyber-squad/architecture.md#12-the-worker-roster-and-developer-tiers)
and the [`worker-roster` setting](../../docs/configuration.md).

---

## Source Governance Rules

- **Generated-output boundary**: Generated APM trees, Agent Plugins packages (`plugin.json`),
  and target-rendered harness trees are deployment/build output, not canonical or package source.
  The repository root `.github/agents/` and `.github/skills/` trees and the tracked
  `.kyber-weave/squad.lock.yml` and `.kyber-weave/squad.receipt.json` state were removed (#349).
  Generated `.github` trees are deployment output, never canonical source, and must not return
  as tracked files.
- **Immutable Role Digests**: Instruction digests are computed deterministically after UTF-8 and LF normalization; they are never hand-edited.
- **Strict Validation**: All manifests and profiles are validated against their respective JSON schemas during build and packaging.
