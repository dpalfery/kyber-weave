---
id: kyber-squad-index
title: Kyber-Squad — Multi-Harness Agent & Skill Deployment Control Plane
doc-type: index
status: current
owner: dpalfery
last-reviewed: 2026-11-17
---

# Kyber-Squad — Multi-Harness Agent & Skill Deployment Control Plane

> **Govern a thirteen-target IDE harness catalog and deploy canonical AI agent squads and skills to all thirteen targets implemented today, with transactional safety.**

Engineering teams increasingly operate across heterogeneous AI development tools—some engineers build in Cursor or Windsurf, others in Claude Code, GitHub Copilot, Cline, Pi, or Antigravity. As teams author specialized agent personas (e.g. architects, database engineers, test specialists) and reusable skills, keeping these artifacts in sync across differing IDE configurations becomes an unmanageable maintenance burden.

**Kyber-Squad** is the unified deployment control plane that compiles canonical agent definitions
(`AgentIR`) and skill specifications into target-native configurations, backed by atomic
transactional rollback. The catalog declares thirteen harness targets. All thirteen renderers are implemented
and registered today: `copilot`, `cursor`, `claude`, `codex`, `antigravity`, `opencode`, `kilo`, `pi`, `factory`, `warp`, `zcode`, `devin`, and `commandcode`.

---

## Why Kyber-Squad?

Deploying multi-agent workflows across modern engineering environments breaks down in three key ways:

### 1. The Multi-Harness Fragmentation Tax
Every coding harness uses its own configuration format, folder layout, and prompt syntax (`.cursorrules`, `.claude/agents`, `.github/copilot-instructions.md`, TOML, JSON). Manually duplicating specialized agent roles and skills across multiple tools guarantees silent configuration drift, outdated prompts, and inconsistent behaviors across developers.

### 2. Differing Capability Boundaries & Tool Permissions
Harnesses have wildly different capabilities: some support restricted subagent spawning or granular MCP permissions; others allow only flat prompt injection. Without a formalized capability lattice, agents fail unexpectedly or gain unintended permissions when deployed to less restrictive harnesses.

### 3. High-Risk In-Place Updates Without Rollback
Modifying local developer environments or repository-level agent configurations in place without state tracking can corrupt workspace settings, overwrite custom developer tweaks, or leave broken partial installs when network/parsing errors occur.

---

## Core Capabilities

| Capability | How It Solves the Problem | Command |
|---|---|---|
| **Canonical AgentIR Compilation** | Compiles the canonical agents and skills — each projecting its validated resource closure so every link resolves (beside the principal by default, or in the sibling `agent-references/` folder for Copilot agents) — for all thirteen registered renderers while retaining a governed thirteen-target catalog. | `kyber-weave squad install` |
| **Transactional Engine & Atomic Rollback** | Creates pre-execution rollback manifests and tracks deployed files in the lock and receipt under `~/.kyber-weave/squad/`, with a registry of project installs—restores clean state on any failure. | `kyber-weave squad install` · `uninstall` |
| **Capability Lattice & Degradation** | Intelligently maps subagent hierarchies, permissions, and tool access to each harness's exact feature set, emitting structured degradation warnings when a feature is unsupported. | `kyber-weave squad doctor` |
| **Distributed Concurrency Leases** | Uses cross-process mutex leasing to ensure concurrent CI jobs or IDE instances cannot corrupt deployment state. | Integrated in all `squad` verbs |
| **Portable Offline Packaging** | Bundles all canonical agents, skills, resources, and schemas into self-contained APM and Agent Plugins archives for air-gapped or CI distribution. | `kyber-weave squad pack` |

---

## Canonical, packaged, and rendered skill surfaces

The canonical product contains the canonical `SKILL.md` files under `skills/`. `code-review-loop` and `kilo-review-loop`
are authored in Kyber-Squad;
every imported skill except the five explicitly evolved skills (`bug-crusher`, `code-review`,
`product-owner`, `create-pull-request`, and `pr-review-fix-comments`) matches
the designated canonical copy byte for byte. It also retains the supplemental references, scripts, provider
instructions, and metadata files under
`products/kyber-squad/skills/`. Recursive APM and Agent Plugins packages carry every file and
preserve each retained local reference.

The [code-review-loop skill](../../products/kyber-squad/skills/code-review-loop/SKILL.md)
handles an authorized review cycle on the chosen platform: fix feedback, validate and
push changes, link fix commits in replies, resolve addressed threads, and request
another review. The existing
`pr-review-fix-comments` skill supports step-by-step approvals. The
[kilo-review-loop skill](../../products/kyber-squad/skills/kilo-review-loop/SKILL.md) is the
bot-specific form: it drafts the pull request, verifies each bot comment as evidence rather than
instruction, replies with the fix commit hash, resolves only the fixed threads, and returns the
pull request to ready.

The [kw-bug-crusher skill](../../products/kyber-squad/skills/kw-bug-crusher/SKILL.md) guides a lead agent
through one bug in its own session, without a plan file; its result contract is in the
[architecture](architecture.md#kw-bug-crusher-one-bug-in-the-lead-agents-own-session).

A fresh GitHub Copilot render projects skill resources beside their `SKILL.md` and agent resources
into the sibling `.github/agent-references/` directory (so Copilot CLI's recursive `agents/**/*.md`
scanner does not parse plain-Markdown references as custom agents), rewriting agent resource links
so they resolve cleanly in the output. Every
skill resource reaches every render except `skills/setup-dev-environment/agents/openai.yaml`,
which is packaged-only Codex skill-UI metadata. Every retained resource now has a reviewed
disposition in the [skill-resource dispositions audit](skill-resource-dispositions.md):
non-policy content stays in its skill directory as its durable home, portable policy lives in the
`products/kyber-squad/standards/` templates, and nothing was deleted. Generated `.github` output
remains a deployment artifact rather than canonical product source.

`products/kyber-squad/` is the canonical and package authority. The repository no longer carries
a project-level self-deployment: the root `.github/agents/` and `.github/skills/` trees and the
tracked `.kyber-weave/squad.lock.yml` and `.kyber-weave/squad.receipt.json` state were removed.

---

## Jump In

Explore the full Kyber-Squad documentation suite:

* **[Adoption & Usage Guide](onboarding.md)** — Installing, updating, scoping (`--global`), updating registered projects (`--projects`), targeting specific harnesses, migrating from earlier state locations, and running health checks.
* **[Model Profiles and Presets](model-profiles.md)** — The six semantic profiles, per-harness token shapes, preset files, validation, and switching or reverting a profile.
* **[Architecture](architecture.md)** — AgentIR intermediate representation, role-skill lowering pipeline, capability lattice, state store, transaction engine, conductor execution circuit-breaker, and the opt-in Copilot system-prompt override.
* **[Copilot system-prompt override runbook](copilot-prompt-runbook.md)** — The opt-in, machine-wide replacement of Copilot's VS Code prompt: doctor checks, the `mode=replace` log line, silent fallback, known limits, and the retest after each VS Code update. A live check on VS Code Insiders passed for chat, routing and logs; HydraFusion Cascade was not observed.
* **[Requirements & Degradation Matrix](requirements.md)** — Detailed KS-001 through KS-008 specifications, harness feature matrices, degradation taxonomy, and the circuit-breaker harvest.
* **[Skill-Resource Dispositions](skill-resource-dispositions.md)** — The content-preservation audit and policy-line ledger for every retained skill resource.
* **[Worker Rule Map](worker-rule-map.md)** — One row per duplicated worker rule: where it lives now, its single home after the text trim, and the check that still enforces it.

* **[Technology Agent Rule Inventory](agent-rule-inventory.md)** — Every technology-specific rule in the thirteen technology agent bodies, mapped to the template file and heading that states it now.

* **[Roster Comparison Runbook](roster-comparison-runbook.md)** — Superseded on 2026-11-17, kept for history: the comparison it describes was never completed, and the old agents were removed without it ([ADR 0088](../adr/0088-the-old-technology-agents-are-removed-without-a-comparison.md)).
