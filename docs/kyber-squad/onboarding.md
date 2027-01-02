---
id: squad/onboarding
title: Kyber-Squad adoption and usage guide
doc-type: onboarding
component: KyberSquad
source-root: src/KyberWeave.Domain/Squad
owner: dpalfery
last-reviewed: 2026-12-31
status: current
decided-by:
  - adr/0067-copilot-system-prompt-override-is-machine-wide
  - adr/0019-pi-native-subagents-and-primary-lowering
  - adr/0022-antigravity-native-agents
  - adr/0025-devin-native-agents-and-skill-lowering
  - adr/0028-devin-target-scoped-authoring-capability-profiles
  - adr/0053-kyber-arbiter-three-step-decision-gates
  - adr/0054-squad-owned-blocks-in-shared-hook-files
  - adr/0034-factory-droid-entry-point-skill
  - adr/0037-squad-state-in-user-home
  - adr/0044-squad-lock-v2-and-instance-deployment-scope
  - adr/0045-conductor-operator-channel-opt-in
  - adr/0049-kyber-squad-ships-the-kyber-weave-skills
  - adr/0050-universal-kyber-weave-mcp-grant
  - adr/0055-factory-capture-is-a-hooks-plugin-pipeline
  - adr/0061-code-editing-runs-stop-on-unusable-tools
code-refs:
  - SquadDeploymentPlan
  - SquadStateMigration
  - SquadCanonicalProfileStore
  - SquadLifecycleService
  - SquadModelPresetValidator
---

# Kyber-Squad adoption and usage guide

`kyber-weave squad` is the unified lifecycle and deployment control plane for agent ecosystems.
It manages the installation, update, inspection, and uninstallation of the canonical agents and
skills, plus the Kyber-Weave skills it ships beside them, with transactional
recovery and state governance. Thirteen harness targets are declared; all thirteen are currently
implemented and registered.

**New here? Use the guided setup.** The skill arrives with the squad, so first deploy the squad
for the harness you use (`kyber-weave squad install --global --target <harness>`), then ask your
agent in that harness to run the `kw-onboarding` skill. It checks the
machine with `kyber-weave doctor`, makes sure the code index and the `kw-docs` and `codegraph` MCP
servers answer, installs the squad and the Arbiter hooks for the harnesses you pick, lists every
setting with its default so you choose which to change, checks the Arbiter's decision-model
key, and checks the repository's own rules and instructions for conflicts, stale names and
statements that belong in a [coding standard](../documentation-ontology.md#rules-and-standards)
rather than a rule. It looks before it asks: it first shows what it found on the machine and in
the repository, and every question then says what the choice is, why it matters, what each answer
does, how to undo it, and what it recommends. It never removes the squad from a harness you did not
ask to remove. It asks before every change outside the repository and is safe to run again. The
commands below are what it runs.

---

## Command Reference

All squad operations are grouped under the `squad` branch:

```bash
# Install squad into project (or global) scope
kyber-weave squad install [path] [--target <targets>] [--exclude <targets>] [--global] [--dry-run] [--adopt] [--path <PATH>] [--yes] [--version <VERSION>] [--no-capture-plugin]

# Update an existing squad deployment
kyber-weave squad update [path] [--target <targets>] [--exclude <targets>] [--global] [--projects <all|none|PATH>] [--dry-run] [--replace-managed] [--path <PATH>] [--yes] [--version <VERSION>] [--no-capture-plugin]

# Uninstall squad deployment
kyber-weave squad uninstall [harness] [--project] [--global] [--dry-run] [--path <PATH>] [--yes]

# Inspect installation health, version, and file drift
kyber-weave squad status [path] [--global] [--path <PATH>]

# Validate toolchain prerequisites and runtime health
kyber-weave squad doctor [path] [--global] [--path <PATH>]

# Build release packages (repository maintainer only)
kyber-weave squad pack --format <apm|plugins|all> --out <directory>

# Manage model presets
kyber-weave squad preset use <name> --target <targets> [--global] [--dry-run]
kyber-weave squad preset clear --target <targets> [--global]
kyber-weave squad preset list
kyber-weave squad preset show <name> --target <target>

# Run harness against an isolated instance configured with the active preset
kyber-weave squad run <target> [-- <args>...]

# Remove a specific harness preset instance
kyber-weave squad instance remove --target <target> --preset <name> [--yes]
```

**Version pinning.** `squad install` and `squad update` accept `-v|--version <VERSION>` to pin the
Kyber-Squad release version to deploy or update to — `X.Y.Z` or `X.Y.Z-prerelease`; a leading `v`
and `+build` metadata are accepted and stripped. Omitting the flag keeps the default: the running
CLI's own version. Input that is not a semantic version is rejected before any network call with
**exit code 2**; a well-formed version with no matching GitHub release fails with **exit code 1**
and a diagnostic naming the version, the repository, and the releases page listing available
versions. `squad update --version` may pin forward or backward relative to the receipt's recorded
version — there is no guard; the pinned version is deployed as asked. (`squad pack` carries the
same `-v|--version`, but there it stamps the package manifests and archives rather than pinning a
release to deploy.)

**Global scope and projects.** `--global` takes no path: the global anchor is your home directory
(one legacy single-root case excepted, see [Deployment Scopes](#deployment-scopes)), so a positional path or `--path`
given with `--global` is ignored with a warning. `--projects` applies to
`squad update --global` only, and is rejected with **exit code 2** anywhere else. It is covered under
[Updating global and registered projects](#updating-global-and-registered-projects).

---

## Harness Targets and Auto-Detection

Kyber-Squad declares thirteen coding-harness targets:

| Target Token | Input Aliases | Strong Project Marker | Projection | Renderer Status |
|---|---|---|---|---|
| `codex` | — | `.codex/` | Native agents + primary-agent entry-point skills | Implemented and registered |
| `cursor` | — | `.cursor/` | Native agents | Implemented and registered |
| `claude` | — | `.claude/` | Native agents + primary-agent entry-point skill | Implemented and registered |
| `copilot` | `github-copilot` | `.github/copilot-instructions.md`, `.github/instructions/`, `.github/agents/`, `.github/prompts/`, `.github/hooks/` | Native agents | Implemented and registered |
| `opencode` | — | `.opencode/` | Native agents | Implemented and registered |
| `kilo` | — | `.kilo/` | Native agents | Implemented and registered |
| `antigravity` | — | *Explicit or configured target only* | Native agents (directory per agent) | Implemented and registered |
| `pi` | — | *Explicit or configured target only* | Native agents (with conductor lowered to skill) | Implemented and registered |
| `warp` | — | `.warp/` | Role-skill lowering | Implemented and registered |
| `factory` | `factory-droids` | `.factory/` | Native droids | Implemented and registered |
| `zcode` | — | `.zcode/` | Native agents (with conductor lowered to slash command) | Implemented and registered |
| `devin` | — | `.devin/` | Native agents (directory per agent, with conductor lowered to skill) | Implemented and registered |
| `commandcode` | `command-code` | `.commandcode/` | Native agents (with conductor also rendered as an entry-point skill) | Implemented and registered |

**Renderer coverage today**: this is the declared roster, not the set that currently installs.
Rendering canonical source into a harness's native files is Kyber-Weave's own code (see
[architecture.md](architecture.md#8-rendering)) — as of this writing `claude` (native subagents with primary-agent entry-point skill), `copilot` (native), `cursor` (native),
`codex` (native agents with primary-agent entry-point skills), `antigravity` (native: `.agents/agents/<name>/agent.md` + `.agents/skills/<name>/SKILL.md`, [ADR 0022](../adr/0022-antigravity-native-agents.md)), `opencode` (native), `kilo` (native), `pi` (native subagents with primary-agent lowering), `factory` (native), `warp` (fallback role-skill lowering to `.warp/skills/`), `zcode` (native subagents and skills, with primary agents lowered to slash commands), and `devin` (native subagents and skills, with primary agents lowered to a skill), and `commandcode` (native agents and skills, with primary agents also rendered as an entry-point skill) have renderers. All thirteen declared targets are covered. `kyber-weave squad doctor` reports current coverage.

### Detection Rules

- **Strong markers only**: Detection activates a target only when its designated directory or specific configuration file is present.
- **Negative fixtures**: Generic files such as `AGENTS.md`, `CLAUDE.md`, `GEMINI.md`, generic `.github/` directories, and `.agents/skills/` are negative fixtures that **never** activate a target.
- **Antigravity**: Requires explicit `--target antigravity` or configuration entry; `.agents/` will not auto-activate it.
- **Interactive fallback**: In an interactive terminal, if no target markers are discovered, `squad install` presents a multi-selection list of all 13 targets.
- **Non-interactive terminal**: If run without an interactive TTY and without detected or configured targets, `squad install` exits immediately with **exit code 2** and outputs the exact command required (e.g. `kyber-weave squad install --target <target>`).
- **Target-root echo and confirmation**: Every mutating run (`install`, `update`, `uninstall` without `--dry-run`) prints the resolved absolute target root and its scope (project/global) before any write. An interactive console is then asked to confirm; declining prints `Declined. No changes were made.` and exits with **exit code 2**. `--yes` skips the prompt for automation attached to a terminal; non-interactive consoles (scripts, CI, captured output) echo the root and proceed without prompting.
- **Deployment root selection**: The root comes from the positional `[path]`, which defaults to the current directory (`.`); `--path <PATH>` wins over that default. Supplying both a non-default positional and `--path` is rejected with **exit code 2** and a hint naming both forms. Under `--global` the root is the home directory and this selection is ignored, with a warning.
- **Update**: An explicit `--target` list is the complete desired deployment target set and takes precedence over the existing receipt. When `--target` is omitted, update reuses the receipt roster. Update never auto-detects filesystem markers.
- **Uninstall**: Uses the recorded target roster from the existing deployment receipt and never performs marker detection.

### Review council and nested sub-agents

The final review is one `code-reviewer` dispatch where a dispatched agent can start agents of its
own: the reviewer starts every lens itself. Elsewhere the conductor loads the `kw-review-council`
skill, which starts the lenses from the main session
([ADR 0079](../adr/0079-the-reviewer-starts-its-own-seats-where-sub-agents-can-dispatch.md)). The
render decides which, per harness:

| Harness | Path | What nesting needs |
|---|---|---|
| Claude | one dispatch | `Agent(...)` in the reviewer's `tools`, which Squad renders; nesting is on by default (three layers) |
| Copilot | one dispatch | Nothing on Copilot CLI. VS Code needs the user setting `chat.subagents.allowInvocationsFromSubagents: true`, which Squad does not write; without it the reviewer applies the lenses itself and says so |
| Cursor | one dispatch | Task tool access in the current mode; Cursor allows one nested layer |
| Pi | one dispatch | `allowed_subagents` on the reviewer, which Squad renders from its roster; depth 2 by default |
| OpenCode, Kilo | `kw-review-council` | The reviewer's `task` permission, which Squad renders, and `subagent_depth` of 2 or more in the harness config, which Squad does not write (default 1) |
| Factory | `kw-review-council` | Not possible: a droid gets no `Task` tool |
| Devin | `kw-review-council` | Not enabled: nested delegation cannot be limited to a roster |
| Codex, Antigravity, Warp, ZCode, Command Code | `kw-review-council` | Unverified |

### Codex notes

Codex keeps each agent as a native TOML file at `.codex/agents/<name>.toml`. For a primary
agent without a same-name canonical skill, Kyber-Squad also derives an entry-point skill at
`.codex/skills/<name>/SKILL.md` from the agent description and instruction body, with the
agent's resource files beside it. This gives Codex a skill entry point for primary roles such
as `conductor` without removing the native agent file.

The primary shared identity `bug-crusher` uses its existing canonical skill as the entry point;
Kyber-Squad emits no second derived skill for it. If another primary
agent has a same-name canonical skill but is not declared a shared identity, rendering fails
closed because both artifacts would claim the same skill path. In global scope, Codex output
uses `agents/<name>.toml` and `skills/<name>/SKILL.md` under the target root, without the
project `.codex/` prefix.

### Claude notes

Claude renders each primary agent as both a subagent (for enforced invocation) and an
entry-point skill (for main-thread access). The `conductor` derives its entry-point skill from the
agent body, as every other primary does; the root wrapper `bug-crusher` reuses its canonical skill as
the entry point instead ([ADR 0036](../adr/0036-primary-agent-canonical-skill-entry-point.md)). The
following operational details ensure correct deployment and use:

**Three ways to run the conductor:**

The generated skill and subagent have renderer coverage. Their invocation, reference loading,
and coexistence have not yet been verified in a live Claude Code session; that check remains
open in the [Claude conductor live-verification todo](../todo/claude-conductor-live-verification.md).

1. **`/conductor <path or request>`** — main thread, in the conversation.
   - The entry-point skill runs in the main conversation where the Agent tool is available.
   - The session's tools, permission mode, MCP servers and model apply; the profile's enforced
     model and tool restrictions do not.
   - This is how the conductor reaches you from inside an ongoing session.

2. **`claude --agent conductor`** — enforced mode, CLI launch.
   - Enforces the agent's tool allow-list, `Agent(roster)` delegation roster, and the
     orchestration profile's `sonnet` model.
   - This is the strictly enforced alternative where every capability decision is enforced.

3. **`@agent-conductor`** — nested subagent, discouraged.
   - Runs the conductor as a nested subagent where the `Agent(roster)` parentheses are ignored
     (official Claude Code documentation); the conductor's real roster is `Agent(architect,
     platform-researcher, …)` from its `delegates-to` declaration. By default the Agent tool works at
     this depth, but see Cloud sessions below for an observed environment constraint that
     removes it entirely.
   - This is the failure mode to avoid; use `/conductor` or `--agent` instead.

**Automatic skill loading (Q3-B).**
The skill's description stays in Claude's context, so Claude may auto-load the `/conductor`
skill into the main conversation by itself when a request matches it, without you typing
`/conductor`. For operators who want it opt-in only:
- Add `"permissions": {"deny": ["Skill(conductor)"]}` to your own Claude Code settings
  (`.claude/settings.json` or `settings.local.json`). The exact-match rule prevents Claude from
  invoking the skill; whether it also blocks a user-typed `/conductor` is undocumented and not
  yet verified live.
- Or start the enforced form with `claude --agent conductor`.

Either way it is a Claude Code setting, not a file Squad writes.

**Automatic delegation to the subagent (no frontmatter opt-out).**
Delegation to `@agent-conductor` cannot be switched off from frontmatter. The operator setting
`"permissions": {"deny": ["Agent(conductor)"]}` is documented Claude Code behaviour, not a file
Squad writes. Whether it blocks `@agent-conductor` specifically is not yet verified live.

**Scope precedence asymmetry.**
With both a global and a project Squad install:
- `/conductor` (skill) resolves to the **personal** copy at `~/.claude/skills/conductor/SKILL.md`
  (skills: personal over project).
- `@agent-conductor` and `--agent conductor` resolve to the **project** copy at
  `.claude/agents/conductor.md` (subagents: project over personal).

To ensure that personal skills load during project development, operators may configure personal
skills within project settings, e.g.:

```json
{
  "skills": ["~/.claude/skills"]
}
```

This points Claude at your personal skills directory while working in a project.

**Cloud sessions (SSH / Docker containers / devcontainers / github.dev).**
Claude Code environments with spawn depth 1 (including observed behavior in Cloud sessions)
disable nested delegation, making subagents unable to dispatch further agents. Operators should
verify subagent delegation within their execution environment.

**MCP servers.**
Subagents inherit MCP tools declared by the session. Ensure any MCP servers referenced in
`allowed-tools` are properly declared in Claude Code settings (`mcpServers`).

### Pi notes

Pi supports native subagents through `@gotgenes/pi-subagents` (`@tintinweb/pi-subagents`),
deploying agents to `.pi/agents/<name>.md` and skills to `.pi/skills/<name>/SKILL.md`
([ADR 0019](../adr/0019-pi-native-subagents-and-primary-lowering.md)).
Primary-invocation agents (`conductor`) are lowered to skills at `.pi/skills/<name>/SKILL.md`
to prevent nested subagent depth exhaustion.

**Tool extensions**: Pi agents requesting MCP or external tools map their requirements to
the verified `pi-tools` `ext:` entries, which render as `extensions: [pi-mcp-adapter]` plus
those `ext:` tool names appended to its capability-derived `tools` CSV. That agent requires
the `pi-mcp-adapter` extension in the deployment harness. `network.publish` still has no
built-in Pi tool and still records `permission-not-expressible`.

**`kw-docs` needs no such declaration.** The renderer derives that half of the overlay for
every agent entitled to `kw-docs`, so the emitted file carries `extensions: [pi-mcp-adapter]`,
the proxy entry `ext:pi-mcp-adapter/mcp`, and one
`ext:pi-mcp-adapter/mcp__kw_docs__<tool>` entry per roster tool, merged with whatever the
agent declares. The namespace maps the server's hyphen to an underscore — that is
`pi-mcp-adapter`'s rule, and it is why the entries are `mcp__kw_docs__…` and not
`mcp__kw-docs__…`. It arrived in adapter 6.0.0 and 7.0.0 is the supported target; on 5.x the
proxy entry still reaches the server and only the per-tool names resolve to nothing. A primary
agent lowered to a skill carries neither key, so `conductor` reaches the server through its
session rather than through the file.
The next `squad update` / `squad install --target pi` re-renders receipt-managed agent files
with the overlay wiring and overwrites them, superseding any manual patch of those files.

**Coexistence with Antigravity**: `--target antigravity,pi` produces disjoint output trees —
`.agents/` (Antigravity agents and skills) and `.pi/` (Pi) — so neither target overwrites or orphans the
other. Pi's own skill loader also reads the project's `.agents/skills/` in addition to
`.pi/skills/`, and within a project `.pi/skills` is added first. With both targets installed, Pi
therefore keeps its `.pi/skills` copy for any name that also appears under `.agents/skills/` — for
example `conductor` — and prints a diagnostic naming the skipped `.agents/skills/` duplicate,
which is not loaded. Antigravity's native agents project to `.agents/agents/<name>/agent.md`, which
Pi's skill loader does not inspect, avoiding collision with Pi's subagent tree.

### Factory notes

Factory custom droids are Markdown files under `.factory/droids/` (project) and
`~/.factory/droids/` (personal / `--global`). Skills live at
`.factory/skills/<name>/SKILL.md` and `~/.factory/skills/<name>/SKILL.md`. Squad does not
write `.factory/agents/` or the compatibility trees `~/.agents/skills/` and
`~/.agent/skills/`.

**Entry point:** the Factory app dispatches droids as subagents and has no session-parent
selector ([ADR 0034](../adr/0034-factory-droid-entry-point-skill.md)), so each primary agent also
renders as an entry-point skill under `.factory/skills/<name>/SKILL.md` (personal
`~/.factory/skills/<name>/SKILL.md`). The `conductor` derives its entry-point skill from the agent
body; the root wrapper `bug-crusher` reuses its canonical skill
([ADR 0036](../adr/0036-primary-agent-canonical-skill-entry-point.md)). Invoke a primary agent
through its skill; the droid at `.factory/droids/<name>.md` is kept for
Task dispatch. The skill runs under the session's permissions — the droid's explicit tools
allow-list, its `mcpServers` whitelist, and the `ask` narrowing do not apply to it.

**MCP servers:** a Task-dispatched droid reaches an MCP tool only through the
`{server}___{tool}` entries in its own droid file's `tools` list — the `mcpServers`
whitelist beside them documents intent but grants nothing at runtime. `FactoryRenderer`
derives the grant from the server
names the squad itself declares in the `mcp.json` beside its canonical source — today exactly
`kw-docs`, launched as `kyber-weave-mcp --repo-root .` — and grants it to every droid whose
capability profile allows `filesystem.read`, `conductor` included ([ADR 0050](../adr/0050-universal-kyber-weave-mcp-grant.md));
`mcpServers: []` with no `___` entry under `tools` remains the fail-closed value for a droid
whose profile grants no read
entitlement and for a squad that declares no servers. Neither key is ever omitted, because Factory reads an
omitted `mcpServers` as "inherit the session-parent's servers" and an omitted `tools` as "allow
every tool", and either widening is what the explicit lists exist to prevent. App-level configuration is the other half of the same wiring and it is
yours, not Squad's: Squad writes no Factory settings file and does not create or adopt
`.factory/mcp.json` or `~/.factory/mcp.json`. `squad install` and `squad update` read those files
and print a `factory-mcp-not-configured` warning when a server the droids are allowed has no
definition there; `squad doctor` verifies neither. A droid needs
both halves — Squad's `tools` entries name the tool ids, and your file launches the server behind
them — so wire the file
first, then confirm the droid names the server's tool ids. The [MCP runbook](../docgraph/mcp-runbook.md#factory)
carries the exact entry, and its troubleshooting row covers a dispatched droid that lists no MCP
tools. [MCP access across harnesses](#mcp-access-across-harnesses) carries the rule and the other
targets' forms.

**Override:** when a project droid or skill shares a name with a personal one, the project
`.factory/` definition wins (docs.factory.ai, 2026-09-16). There is no documented environment
override for `~/.factory`.

**The plugin subtree.** `~/.factory/plugins/` is **not** Squad's, and the
`kyberdash-factory` capture plugin is **not** installed there: the capture-plugin step publishes a
marketplace tree under KyberDash's own state directory and asks Factory to install the plugin from
it, so the plugin that runs is the harness's cached copy — see
[Global Scope](#2-global-scope---global). Squad owns `~/.factory/droids/` and
`~/.factory/skills/` and writes nothing into the plugin subtree.

**Model and reasoning effort:** a `factory:` value in `models.yml` may end in
`[reasoningEffort=<level>]` (for example `glm-5.3[reasoningEffort=high]`). The renderer writes the
bare model as `model:` and the level as `reasoningEffort:`. Factory accepts only `low`, `medium`,
or `high`; any other level fails the render. The renderer never emits `reasoningEffort` without a
pinned `model` (Factory ignores it on `inherit`), so leave the suffix off `inherit` entries.

**Inspect:** in a Factory session, `/droids` lists project and personal droids; `/skills`
lists discovered skills. Confirm names there after install.

### Command Code notes

Command Code agents are single Markdown files under `.commandcode/agents/` (project) and
`~/.commandcode/agents/` (personal / `--global`); skills live at
`.commandcode/skills/<name>/SKILL.md` and `~/.commandcode/skills/<name>/SKILL.md`. Squad does
not write the `.agents/skills/` tree Command Code also reads. Layout and frontmatter were read
from the `command-code` npm package 1.84.0.

**Entry point:** Command Code runs custom agents only as subagents, so each primary agent also
renders as an entry-point skill, the same shape as Factory. Invoke it as `/conductor`.

**Tools:** `tools` lists Command Code's snake_case tool names (`read_file`, `grep`,
`shell_command`, ...). An omitted `tools` grants nothing in Command Code; Squad always writes the
list. Subagents never get the `agent` tool, so `delegate` is not expressible, and MCP tools are
not granted.

**Models:** every profile pins one, and a value may end in `[reasoningEffort=<level>]`, where the
level is `off`, `low`, `medium`, `high`, `xhigh`, or `max`; the suffix renders as its own
`reasoningEffort` key beside `model`. The bundled matrix pins `gpt-6.2-sol[reasoningEffort=high]`
for `architect`, `deep-planning` and `dev-hard`, `gpt-6-luna[reasoningEffort=low]` for `fast`,
`gpt-6.1-terra[reasoningEffort=medium]` for `general`, and
`google/gemini-3.8-flash[reasoningEffort=high]` for `reviewer`. Every id was read back from
`cmd --list-models`, which accepts the full id or the name after the last `/`. `conductor` names no
profile, so it renders no model key and runs on the session model; a preset value of `inherit`
does the same for any agent.

### Devin notes

The `devin` target deploys to Devin Desktop — Cognition's desktop app for Windows and macOS,
formerly Windsurf — whose local agent, Devin Local, reads the Devin CLI's formats. Subagents
render as `.devin/agents/<name>/AGENT.md` and skills as `.devin/skills/<name>/SKILL.md`. With
`--global` they go to Devin's user configuration directory: `%APPDATA%\devin\` on Windows,
`~/.config/devin/` on macOS and Linux (`$XDG_CONFIG_HOME/devin/` when that is set). The
decisions behind the rendering are in
[ADR 0025](../adr/0025-devin-native-agents-and-skill-lowering.md).

**Before you install**: select the **Devin Local** agent, not Cascade — Cascade has no
subagents — and turn on **Subagents (Preview)** in Devin Settings. Keep Devin current: the
rendered `allowed-tools` lists name `write`, which Devin recognizes from CLI v3000.11.1
(2026-09-21). If an administrator has set the **Default subagent model** to None, or
`subagents_enabled` is `false`, no subagent runs and only the `conductor` skill is usable.

**Models**: each subagent pins a Devin model by exact id, effort included, from its model
profile. Without a pin, Devin runs a custom subagent on its router-chosen default subagent
model, not on the model you picked, so pinning is what keeps planners and reviewers on a
frontier model:

| Model profile | Devin model | Agents |
|---|---|---|
| `architect` | `claude-opus-5-5-high` | architect |
| `deep-planning` | `claude-opus-5-5-high` | bug-crusher-investigator |
| `dev-hard` | `claude-opus-5-5-high` | dev-hard |
| `general` | `swe-2-high` | dev-medium, devops, docs-dev, product-owner |
| `fast` | `deepseek-v4-1-flash-high` | bug-crusher, dev-easy, platform-researcher, research-agent |
| `reviewer` | `grok-4-7-high` | code-reviewer, review-lens, review-triage |

The `conductor` skill runs on whatever you select in the model picker; Fusion is Devin's
recommendation there. A model outside your organization's allowlist is an administrator
change, not a Squad one. `devin doctor` flags a profile whose frontmatter Devin rejects, and
`/session-stats` in a session lists cost by model, which is how to confirm a subagent ran on
its pin — worth doing after install, because the Grok 4.7 and DeepSeek V4.1 Flash ids follow
Devin's naming but were not yet in its published model list when they were pinned.

**Devin Cloud**: Cloud sessions — including `devin --cloud` and a `/handoff` from a local
session — load no custom subagents; Devin documents them as CLI and Desktop only. The model
pins therefore never apply there. Cloud does discover skills, from `.devin/skills/` and five
other roots including `.claude/skills/`, `.github/skills/`, and `.agents/skills/`, so the Squad
skills are visible in Cloud while the Squad agents are not. The `conductor` skill is rendered
with `triggers: [user]` so Devin never starts it on its own; start it yourself in Desktop, and
do not invoke it in Cloud, where there is no roster for it to dispatch.

**Loading the same agent twice**: besides `.devin/`, Devin loads `.agents/agents/` and
`.agents/skills/` natively — exactly where the `antigravity` target writes — and by default
imports `.claude/skills/`, `.claude/commands/`, `.github/skills/` (and `~/.copilot/skills/`),
and `.windsurf/skills/` through its `read_config_from` setting. A repository with Squad
installed for `devin` and for `claude`, `copilot`, or `antigravity` therefore shows Devin two
definitions of the same agent or skill. `squad doctor` warns when it finds one and names the
remedy: for an imported tree, turn the import off in `.devin/config.json`, for example

```json
{
  "read_config_from": { "claude": false }
}
```

— bearing in mind the `claude` import also brings `CLAUDE.md` rules and Claude's MCP servers,
which turning it off drops too. `.agents/` cannot be turned off, so with Antigravity pick one of
the two targets per repository.

**Coming from Windsurf**: Devin still imports `.windsurf/skills/`, so hand-authored skills there
keep loading after installing `devin`. Squad never writes or removes anything under
`.windsurf/`; a skill there that shares a Squad skill's name is one of the duplicates above.

**Authoring roles on Devin**: Devin's file-change tools cannot create a file that does not exist,
so a role that only edits could not start a new plan or specification. `architect` therefore renders
on Devin from the `architect-devin` capability profile, which grants `exec` alongside the write
tools. `product-owner` is a primary agent, which Devin lowers to a skill; a skill carries no tool
list there, so it runs with the session's own tools. Both roles carry the same
harness-neutral initialise-before-edit instruction: `architect`'s plan-authoring reference, and
the spec-authoring reference of the `kw-spec` skill `product-owner` loads, tell each role to
initialise the destination via shell (e.g. `touch <file>`) before editing.
`architect`'s `PLAN_READY` contract and `product-owner`'s
`SPEC_FINALIZED` contract still require `docs validate` and `docs drift` to pass. Every other role
renders from its shared profile and keeps `ask` narrowing to withheld. If a plan or spec write still
fails on a missing file, create the empty file and re-run the request — the conductor does this as
fallback when the harness withholds file creation from subagents. See
[ADR 0028](../adr/0028-devin-target-scoped-authoring-capability-profiles.md).

**Conductor and delegation**: Devin has no primary-agent primitive, so each primary agent is
deployed as a skill — the `conductor` as the skill `conductor`, invoked as `/conductor`, and the
root wrapper `bug-crusher` through its own canonical skill
([ADR 0036](../adr/0036-primary-agent-canonical-skill-entry-point.md)) — and runs in the main Devin Local
session, which dispatches the specialists as subagents. Its orchestrator boundary — no searching, editing, running commands,
or reading the web — is instruction-only on Devin, as on Pi. Subagents cannot delegate further
on Devin: Devin cannot limit nested delegation to a roster, so Squad
does not enable it. The conductor therefore loads the `kw-review-council` skill, which starts `code-reviewer`'s lenses
from the main session; `architect` does its own sweeps and hands a live Azure
question back for the conductor to put to `platform-researcher`; `product-owner` does its own external
research. The receipt records a `permission-not-expressible` degradation for each.

**MCP servers**: subagents' `allowed-tools` name the CodeGraph, context7, and `kw-docs` MCP
tools individually, and the review council's `allowed-tools` adds the three `kw-arbiter`
tools (`arbiter_evaluate_agent_dispatch_or_return`,
`arbiter_list_effective_rules_by_trigger`, `arbiter_check_configuration_and_key_readiness`) —
the council holds the `decision.query` capability, which only the conductor and `code-reviewer`
profiles allow. Configure those servers in Devin's `mcp_config.json` (project `.devin/` or
the user configuration directory) — for the Arbiter, server key `kw-arbiter`, launched
`kyber-weave-arbiter serve --repo-root <root>` — noting that Squad itself writes no MCP
configuration for Devin, so the fallback stays advisory until the server is registered; Devin
also imports servers from `.mcp.json`, `.cursor/mcp.json`, and `opencode.json`. `squad doctor`
does not check them for Devin.

**Plugins**: Devin can install the Agent Plugins archive `squad pack` produces, which exposes
the skills as `/kyber-squad:<skill>`. Use that or `squad install --target devin`, not both, or
every skill appears under two names.

**Inspect:** `devin doctor` reports which custom profiles loaded and flags malformed
frontmatter, and `devin skills list` lists discovered skills. Confirm names there after install.

## Worker rosters

The squad ships two worker rosters, and a host chooses one in `.kyber-weave/kyber-weave.yml`:

```yaml
worker-roster: tiered
```

`tiered` is the default and what an absent key means: three developer agents that name no
technology — `dev-easy`, `dev-medium`, `dev-hard` — plus `devops` for delivery and
`platform-researcher` for live platform state. `docs-dev`, `architect`, `product-owner`,
`code-reviewer`, the two review seats, `bug-crusher`, `bug-crusher-investigator` and
`research-agent` complete the roster. The per-technology agents the earlier `technology` value
selected no longer ship; naming it is the configuration error `KW-CONFIG-001`, whose message says
so. A plan or task file that still names one resolves to its replacement and reports the
substitution.

Every agent still exists after the switch, so you can install once and run a plan under each roster
to compare them. What changes is which agent does developer work, test-only work, delivery and live
platform inspection.

**How a tier is chosen.** Under `tiered` the plan still writes `Difficulty:` and `Technology:` on
each file-changing task, and the machine task file records the difficulty and the tier that rating
gives. Each dispatch's tier is
`tier = min(hard, rated difficulty + failed attempts)`: an `easy` task starts on `dev-easy`,
`medium` and an unrated task on `dev-medium`, and `hard` on `dev-hard`. A failed attempt moves the
task exactly one tier up and never down, and the ordinary limit of three rework dispatches per
failure cluster is unchanged. A task whose role is `docs-dev` or `devops` keeps that role.

Under `tiered` a developer task must name one technology, so an existing plan may need a
`Technology:` line on each developer task before it will validate. The full agent lists, the tier
table and the dispatch path are in
[architecture §12](architecture.md#12-the-worker-roster-and-developer-tiers); the setting itself is in
[configuration](../configuration.md#worker-roster).

## MCP access across harnesses

Squad renders a per-agent MCP grant on every target whose harness accepts one, from a single rule:
**the `kw-docs` server is granted to every agent whose capability profile resolves and allows
`filesystem.read`, the pure orchestrator `conductor` included**
([ADR 0050](../adr/0050-universal-kyber-weave-mcp-grant.md)). The `codegraph` and `context7`
servers keep the original non-orchestrator rule. The predicate itself lives once, on
`CapabilityDegradations`, and a cross-renderer parity guard fails when one target's grant stops
agreeing with the others.

**Where the key comes from.** Every key in this section is declared once. The first-party names are
the three values of `McpServerNames` — `Docs` (`kw-docs`), `Dash` (`kw-dash`), `Arbiter`
(`kw-arbiter`) — and the code graph is `McpConfig.CodeGraphServer` (`codegraph`) in Core, re-exported
as `CapabilityDegradations.CodeGraphMcpServer` so the renderers and the docs server cannot disagree
about which declared server is the code graph. No executable and no tool name lives in either place:
tool names come from `toolchain.yml`'s `required-mcp-tools` roster. **The Squad roster is
`kw-docs` and `kw-arbiter`: `kw-dash` is not in `toolchain.yml`, in `products/kyber-squad/mcp.json`,
or in any agent grant**, because the KyberDash MCP surface belongs to KyberDash and Squad
neither deploys nor checks it.

**Two targets cannot express it for the `conductor` at all.** On Devin and Pi the conductor is a
lowered skill, and a skill on either harness carries no grant vehicle — Devin's skills take no
rendered `allowed-tools`, Pi's take no `tools` or `extensions`. So the orchestrator's reach there is
whatever its session already has, and that is a structural boundary rather than a narrower grant.
The parity guard pins both targets by name, so a change to either shows up as a failing assertion
instead of a quiet discrepancy.

**The code graph reaches every specialist the partition entitles.** `codegraph` is granted through
the orchestrator-excluded half of the same predicate,
`GrantsOrchestratorExcludedMcpServers`, so every agent outside the pure orchestrator profile gets it
and `conductor` does not; `context7` is **not** widened. The form follows each target's vehicle: the
`mcp__codegraph__*` wildcard on Claude, the enumerated `mcp__codegraph__explore` name from the
roster on ZCode, Devin's subagent path and Command Code, and the server key `codegraph_*: allow` on
OpenCode and Kilo. Both halves are one grant per target, and `SquadCodeGraphGrantContractTests` pins
the set. **Pi is unchanged**: it grants only `kw-docs`, because its grant vehicle is a per-server
adapter overlay and the namespace mapping for a second server is a separate decision. Before this
grant existed, a Command Code, OpenCode or Kilo subagent had no index tool at all and every code
question degraded to grep.

**Why the orchestrator is included.** One `kw-docs` tool is
`docs_get_coding_standard_for_technology`, which hands an agent the coding standard it must
follow. The conductor writes no code but dispatches,
reviews digests, and answers owner questions about what a specialist was required to do, and the
standard settles those questions. The earlier carve-out excluded the orchestrator from every
server on the reasoning that a routing role has no use for lookups; that reasoning still holds for
a symbol lookup and a third-party documentation lookup, and the owner overturned it for the
standards tool.

**The orchestrator's reach is a recorded widening, not an oversight.** `conductor`'s profile denies
`filesystem.search`, so the eight documentation tools reach text that decision withholds. It is
accepted because every tool on that server is read-only, and `process.execute: deny` and every
other profile decision are untouched. Do not "fix" it back: change the ADR first.

| Harness | How the grant is expressed | `conductor` |
|---|---|---|
| Claude | Tool-level wildcards in the agent's `tools` allow-list | `mcp__kw-docs__*`, and neither `mcp__codegraph__*` nor `mcp__context7__*` |
| ZCode | Enumerated `mcp__<server>__<tool>` names; no wildcard is expanded | The eight `kw-docs` names, and neither of the other two servers |
| Devin | The same enumerated names in `allowed-tools`, on the **subagent path only** | **Nothing — structurally inexpressible.** `conductor` lowers to a skill, and a Devin skill carries no rendered `allowed-tools`, so it reaches `kw-docs` only through the session it runs in |
| OpenCode | The server-scoped permission key `kw-docs_*` | Granted |
| Command Code | Enumerated `mcp__` names in the agent's `tools`; the parent-MCP withholding sentence appears only when nothing is granted | The eight `kw-docs` names |
| Factory | Per-droid `tools` entries (`{server}___{tool}` per roster tool of each granted server); `mcpServers` still carries the whitelist as declared intent and neither key is ever omitted | `tools: [..., kw-docs___docs_get_coding_standard_for_technology, ...]` |
| Copilot | The agent's own `copilot-tools` frontmatter entry `kw-docs/*` — canonical source, not renderer output | That one entry |
| Pi | Renderer-derived overlay on every entitled **subagent**: `extensions: [pi-mcp-adapter]`, the proxy entry `ext:pi-mcp-adapter/mcp`, then one `ext:pi-mcp-adapter/mcp__kw_docs__<tool>` entry per roster tool | Granted on the agent file. `conductor` lowers to a skill, and a skill's frontmatter carries no `tools` or `extensions`, so it reaches the server only if its session has it configured — its degradation record says so |
| Kilo | The agent frontmatter `permission` map entry `kw-docs_*: allow`; an agent outside the entitlement emits no `permission` key at all | Granted: `permission: {kw-docs_*: allow}`. This is an approval, not isolation: `allow` removes the ask prompt, and a headless subagent's ask would fail closed |
| Antigravity | The agent frontmatter `mcpServers` array entry `{name, command, args}`, with the server name read from the squad's own `mcp.json` and the args `[--any-repo]` (Antigravity starts servers from `/`); no entry when the squad declares none | Granted: `mcpServers: [{name: kw-docs, command: kyber-weave-mcp, args: [--any-repo]}]`; a global install also inserts the same entry into `~/.gemini/config/mcp_config.json` |
| Cursor, Codex, Warp | No per-agent key: MCP reach is inherited from the session | Reaches `kw-docs` as soon as you wire the server |

**Wiring, not granting, is your half.** Every row above decides whether an agent is *allowed* to
call a server. Nothing in Squad launches one: the operator declares the server in the client's own
configuration file, and the [MCP runbook](../docgraph/mcp-runbook.md#wiring-it-up) carries the
exact entry for each client — including the ones whose key is not `mcpServers` and whose file is
not `.mcp.json`. Wire the file first, then confirm the agent's rendered grant; a grant with no
server to launch resolves to nothing.

**What Kilo, Antigravity, and Pi each need from you beyond the rendered grant.** **Kilo** takes the
server in `kilo.jsonc`'s `mcp` key — an agent file cannot add one. **Antigravity** takes the
user `mcp_config.json`, which a global `squad install` or `squad update` writes for you (insertion only), or a workspace `.agents/mcp_config.json` you write as `--any-repo`, and additionally its own `mcp(server/*)` policy patterns
decide whether a call is approved, since MCP tools default to Ask there; keep the same
`--any-repo` command in that entry as the rendered one, because a same-named global server definition can
take precedence over the per-agent declaration. **Pi** takes a project `.mcp.json` (or
`~/.config/mcp/mcp.json`, `~/.agents/mcp.json`, or the adapter's own agent-directory `mcp.json`),
and a project-scoped server needs a trust approval on first use. On Pi, the overlay also needs
`pi-mcp-adapter` **6.0.0** or later: the `mcp__<server>__<tool>` naming the entries use arrived in
that release, 7.0.0 is the supported target, and on 5.x the `mcp` proxy entry still works while the
enumerable per-tool names do not.

**ZCode is the one hard prerequisite.** ZCode treats every name in `toolchain.yml`'s
`required-mcp-tools` as a required connected server, so a ZCode install that does not declare
`kw-docs` is a `squad doctor` failure for every agent, `conductor` included. On the other
targets an unwired server is simply an inert grant.

**Three harnesses have no per-agent surface, and that is the finding rather than a gap.** Cursor
subagents inherit every tool from the parent, including MCP tools, with no `tools` allow-list key;
Codex custom agents inherit the parent's MCP servers and a custom agent file cannot override those
settings; Warp supports MCP but Squad's Warp surface is role skills, which carry no tool scoping
(citations in [ADR 0050](../adr/0050-universal-kyber-weave-mcp-grant.md)). The goal is met on all
three the moment the server is wired, and a per-agent key written for them would be a claim the
harness does not honour. Kilo, Antigravity, and Pi do have a per-agent surface, and all three
wiring forms above were established against a pinned build — `@kilocode/cli` 7.8.18 for Kilo,
`agy` 1.4.12 for Antigravity, and `pi-mcp-adapter` 7.0.0 for Pi's tool naming — rather than
assumed. On Pi the naming is the one place the spelling differs per harness: the namespace maps the
server's hyphen to an underscore, so the entries read `mcp__kw_docs__…`, and a
`mcp__kw-docs__…` entry on Pi names no registered tool.

**If you author an agent,** do not add a per-agent MCP declaration for `kw-docs`: the rule
derives it from the capability profile, and a hand-written copy is a second source that will go
stale. Two edits do exist, and both are declared rather than derived:

- **Factory's server list** comes from `products/kyber-squad/mcp.json`, and naming a server there
  is not enough — `SquadToolchainRosterGuardTests` fails until the same name is a
  `required-mcp-tools` key in `toolchain.yml`, so a whitelist entry cannot outrun the squad's own
  roster contract.
- **Copilot's per-agent entry** lives in the agent's own `copilot-tools` list. That is where
  `conductor` gains `kw-docs/*`, and the visible review diff for that grant is a frontmatter
  line on the primary agent, not a renderer change.

---

## Deployment Scopes

Kyber-Squad operates across three deployment scopes:

### 1. Project Scope (Default)

When run without `--global`, `kyber-weave squad` deploys agents and skills directly into the specified workspace root (defaulting to the current directory `.`):

- Deployment state is kept in your home directory, not in the repository, under `~/.kyber-weave/squad/projects/<root-key>/`:
  - `squad.lock.yml` — records bundle versions, toolchain signatures, and target configurations.
  - `squad.receipt.json` — tracks ownership, relative file paths, installation timestamps, and SHA-256 hashes.
- `<root-key>` is the lowercase SHA-256 of the project's canonical physical path. A symbolic link or a
  differently spelled path to the same directory resolves to the same state.
- Each project install, update, and import is recorded in the registry, `~/.kyber-weave/squad/registry.json`,
  which is how a global update finds the project. Uninstalling the project removes its entry. See
  [Registered projects](#registered-projects).
- The lock and receipt are no longer committed to version control, and Squad does not write them into the
  repository. Earlier releases did. Migration imports those files on first use (see
  [Migration from earlier layouts](#migration-from-earlier-layouts)); the in-repo copies are left in place,
  and `squad doctor` reports them.

### 2. Global Scope (`--global`)

Passing `--global` keeps Squad's lock and receipt in one place, `~/.kyber-weave/squad/global/`, and
writes the rendered agents and skills into each harness's own global directory — not into the project
path and not into a single shared "home" folder. `--global` is symmetric across `install`, `update`,
`uninstall`, `status`, and `doctor`.

The global anchor is your home directory. Under `--global`, a path argument (positional or `--path`) is
ignored with a warning, and the directory you run from has no effect. The warning is not printed when the
path is `.`. There is one global receipt, and global state is not listed in the registry.

One legacy case differs. If the home holds a pre-existing single-root global receipt, its relative paths
belong to one root. Migration runs first and records that root as an absolute `targetRoot`, and then the
anchor is that recorded root, not your home and not the directory you run from. A path given with
`--global` still produces a warning in this case, and the warning names the recorded root. A legacy receipt
that records no absolute root keeps the path you gave, or the current directory when you gave none, and
prints no such warning. Every later run anchors on the same root.

| Target | Global root (override env var → default) | Global-scope relative paths |
|---|---|---|
| `claude` | `$CLAUDE_CONFIG_DIR` → `~/.claude` | `agents/<name>.md`, `skills/<name>/SKILL.md` |
| `codex` | `$CODEX_HOME` → `~/.codex` | `agents/<name>.toml`, `skills/<name>/SKILL.md` |
| `cursor` | `$CURSOR_CONFIG_DIR` → `~/.cursor` | `agents/<name>.md`, `skills/<name>/SKILL.md` |
| `copilot` | `$COPILOT_HOME` → `~/.copilot` | `agents/<name>.agent.md`, `skills/<name>/SKILL.md` |
| `antigravity` | `~/.gemini/config` (no override) | `agents/<name>/agent.md`, `skills/<name>/SKILL.md` |
| `opencode` | `$OPENCODE_CONFIG_DIR` → `$XDG_CONFIG_HOME/opencode` → `~/.config/opencode` | `agents/<name>.md`, `skills/<name>/SKILL.md` |
| `kilo` | `$XDG_CONFIG_HOME/kilo` → `~/.config/kilo` | `agents/<name>.md`, `skills/<name>/SKILL.md` |
| `pi` | `$PI_CODING_AGENT_DIR` → `~/.pi/agent` | `agents/<name>.md`, `skills/<name>/SKILL.md` |
| `factory` | `~/.factory` (no override) | `droids/<name>.md`, `skills/<name>/SKILL.md` |
| `warp` | `~/.warp` (no override) | `skills/<name>/SKILL.md` |
| `zcode` | `$ZCODE_STORAGE_DIR` → `~/.zcode/cli/config.json` `storage.dir` → `~/.zcode` | `agents/<name>.md`, `commands/<name>.md`, `skills/<name>/SKILL.md` |
| `devin` | Windows: `%APPDATA%\devin`; macOS and Linux: `$XDG_CONFIG_HOME/devin` → `~/.config/devin` | `agents/<name>/AGENT.md`, `skills/<name>/SKILL.md` |

**Capture plugins (global scope).** When `squad install --global` or `squad update --global`
resolves a capture-plugin harness and succeeds, Squad also installs or upgrades that harness's
KyberDash capture plugin, in preserve mode. The step is harness-aware: one plugin call per
capture-plugin harness, in a fixed order, each call handed what its own harness's verb accepts.

> **As of 2026-12-31 this step installs and upgrades nothing**: the verb it runs only
> reports the plugin's path ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696), [issue 697](https://github.com/dpalfery/kyber-weave/issues/697)). The text below describes the design.

- **OpenCode.** The plugin is the file `kyberdash-opencode.js` under the OpenCode root in the
  table above. Squad runs
  `kyberdash kyber capture plugin install --harness opencode --preserve --config-dir <that root>`.
  Preserve mode keeps an edited or foreign plugin file with a warning, and it never touches
  `opencode.jsonc`. The consent file `~/.kyberdash/opencode-plugin.json` is created with content
  off only when absent.
- **Factory.** The plugin is published as a marketplace tree under KyberDash's own state
  directory, and Factory installs the plugin from it, so the plugin that runs is the harness's
  cached copy. Squad runs
  `kyberdash kyber capture plugin install --harness factory --preserve`.
  The owned unit is a whole tree, so the receipt records a digest per file and the removal
  requires every digest to match. The consent file `~/.kyberdash/factory-plugin.json` is created
  with content off only when absent.
- **The updater.** `kyber-weave update` reconciles the Factory plugin with the same verb, in the
  same preserve mode, and with `--if-installed` — `kyberdash kyber capture plugin install
  --harness factory --preserve --if-installed` — and it hands the call **no root**, because the
  plugin is installed where the harness already holds it. A plugin the harness does not hold is
  not added.

Preserve mode never turns content capture on. For OpenCode the Settings switch does that. For
**Factory the Settings switch does that too** — a confirmed `enable` turns the prompt text on
with the capture, because the confirmed switch is the consent — and the consent verb
(`kyberdash kyber capture plugin consent --harness factory --off`) turns the prompt text back
off without disabling the capture.

Pass `--no-capture-plugin` to skip the step. Project-scope runs never install the plugin. If
`kyberdash` is not installed, Squad prints a skip line that names `kyber-weave update`, and
Squad's own result is unchanged. A failed plugin step prints a warning and does not change
Squad's exit code.
The step relays the KyberDash guidance line for the plugin. After an install or upgrade it reads:
`OpenCode 2.x picks up the capture plugin for new sessions; if KyberDash shows no new OpenCode sessions,
restart OpenCode.` Squad cannot restart OpenCode. The OpenCode plugin targets OpenCode 2.x only.
See [Updating](../install.md#updating) and the [KyberDash runbook](../dash/runbook.md).

**What Squad does not own under `~/.factory/`.** Squad owns `~/.factory/droids/` and
`~/.factory/skills/`. It does **not** own `~/.factory/plugins/`: that subtree is the harness's own,
and KyberDash's `kyberdash-factory` capture plugin is not installed there — it is published as a
marketplace tree under KyberDash's own state directory and installed by the harness. Squad never
writes into the plugin subtree, never adopts it and never
removes it. `squad doctor` does not check it and `squad uninstall` does not remove it.

Project-scope output is unchanged: each renderer still emits its `.{harness}/…` (or
`.agents/skills/…` / `.github/…`) prefix under the project root.

**Pre-migration for existing global files.** Squad never deletes an unmanaged file. If a
global root already holds a file whose name matches a canonical Squad identity but whose
bytes differ, `squad install --global` refuses that path (`UnmanagedCollision`) unless
`--adopt` finds identical bytes. Run `squad doctor --global` first: it lists every such
collision as a warning so the whole set is visible before install. Move or rename the
hand-authored file, or adopt it only when the bytes already match.

**Model pins.** Per-harness model tokens in `models.yml` are user-provider specific. An
unresolvable pin inherits silently (the renderer omits `model`) rather than failing the
install; confirm the resolved model in the harness itself after a first deploy.

The bundled assignments live in
[`profiles/models.yml`](../../products/kyber-squad/profiles/models.yml). Both `architect`
(architect and product-owner) and `deep-planning` (SQL architect and bug investigator)
are planning profiles. Antigravity uses `pro` for both planning profiles and `reviewer`,
and `flash` for the remaining profiles. Versioned model ids such as Claude's
`claude-haiku-5-5` and `claude-sonnet-5-5` pin that generation; aliases such as `opus`
follow the harness's alias resolution. Cursor's planning pin carries `effort=high`.

**Legacy rc.9/rc.10 global recovery.** See [Receipt version and layout contract](architecture.md#receipt-version-and-layout-contract) in the architecture section for layout semantics. If you have a global install from rc.9 or rc.10, `kyber-weave squad status --global` will inspect and flag the legacy layout. To complete migration, run `kyber-weave squad uninstall --global` followed by `kyber-weave squad install --global` with the current CLI.

### 3. Instance Scope (`SquadDeploymentScope.Instance`)

Instance scope isolates harness configuration and agent deployment for concurrent execution across
projects without modifying project trees or altering global harness configuration:

- Each instance directory is located at `~/.kyber-weave/squad/instances/<target>/<preset>/`.
- Deployment state (lock, receipt, and link manifests) lives in
  `~/.kyber-weave/squad/instance-state/<target>/<preset>/`.
- Mutex synchronization is keyed to the physical instance root key (`kyber-weave-squad-<root-key>`).
- Links back to the user's main harness home directory allow shared history, authentication, and
  user settings to function seamlessly while agents and models remain completely isolated.
- Instance roots are managed via `squad run`, listed in `squad status --global`, and cleaned via
  `squad instance remove`.

### Registered projects

The registry at `~/.kyber-weave/squad/registry.json` lists each project install by its physical path, the
time it was last updated in UTC, and its targets. It is an index, not the authority: a project's receipt
under `projects/<root-key>/` is what Squad trusts.

`kyber-weave squad status --global` lists each registered project and flags a stale one. A project is stale
when:

- its path no longer exists, because the repository was moved or deleted;
- the physical identity of its path no longer matches its key; or
- its receipt is missing.

A project that has a receipt but no registry entry is added back when Squad next lists the registry. Squad
lists it, and so rebuilds it, in `kyber-weave squad status --global`, `kyber-weave squad update --global`
(including when `--projects` names a path), and `kyber-weave squad doctor`. No other command reconciles
the registry.

If a registry write fails after an install or update has committed, Squad prints a warning that names the
fix, rerunning `kyber-weave squad status --global`. The transaction is not failed.

No command unregisters a stale entry. An entry whose directory no longer exists stays flagged until that
path returns, and `squad doctor` reports it as stale.

### Updating global and registered projects

`kyber-weave squad update --global` updates the global deployment. After a successful global update, Squad
can also update registered projects, so they stay on the same release.

In an **interactive terminal**, a picker opens after the global update succeeds. It lists **All**, **None**,
then each registered project path. A stale project is shown as `(stale: <reason>)`.

- **All** selects every project that is not stale.
- **None**, or an empty selection, selects nothing.
- **None** combined with another choice fails validation, and the picker asks again.
- A selected stale project is skipped with a warning.

**Without a terminal, or with `--projects`**, the picker does not open. `--projects` accepts `all`, `none`,
or one or more project paths, and it can be repeated. Without the flag, a non-interactive run updates no
project.

```bash
kyber-weave squad update --global --projects all
kyber-weave squad update --global --projects ~/src/service-a --projects ~/src/service-b
```

- A named path must be a registered project or hold importable in-repo state. Otherwise the command exits
  with **exit code 2** before any global work, and the hint names the nearest registered path.
- A named path that is registered but stale is warned about and skipped.
- `--projects` is valid only with `squad update --global`. Anywhere else it exits with **exit code 2**.

Each selected project is updated through the same path as `kyber-weave squad update` run in that project:

- It uses that project's own targets and exclusions, from its configuration and receipt.
- The global run passes `--version` and `--dry-run` through. It does not pass `--target`, `--exclude`, or
  `--replace-managed`.
- Selecting a project counts as consent, so the per-project confirmation is not shown.
- Projects are updated one after another. A failure in one project does not stop the others. A summary is
  printed, and the command exits with **exit code 1** if any project failed.
- Under `--dry-run`, a selected project that still needs its in-repo state imported is reported as
  skipped, with the note that it will be imported on the next run without `--dry-run`. Any other
  selected project is previewed. Nothing is written either way.

The picker also opens under `--global --dry-run` when the terminal is interactive and `--projects` is
absent, and the projects you pick are then handled as above.

To overwrite a project's locally edited managed files, run `kyber-weave squad update --replace-managed` in
that project. A global run never forces an overwrite in a project.

If the global update fails, no picker opens and the command exits with **exit code 1**.

### Replacing managed files in global scope

`kyber-weave squad update --global --target all --replace-managed` overwrites files Squad owns in the global
deployment, even when you have edited them. It never overwrites a file Squad does not own. If a new path
collides with a file you wrote by hand, the whole run fails with `UnmanagedCollision` and writes nothing. The
hint names the two ways forward: `kyber-weave squad install --global --adopt`, when the bytes already match,
or moving the file aside.

### Migration from earlier layouts

Migration runs automatically before every squad verb (`install`, `update`, `status`, `uninstall`, and
`doctor`). It never deletes a file, and running it again after it has succeeded changes nothing.

- **Global.** Squad looks for a global deployment in the legacy application-data tree, at
  `KyberWeave/squad/roots/<root-key>/`, and ignores empty folders. If exactly one non-empty legacy global
  deployment exists and `~/.kyber-weave/squad/global/` has no receipt, Squad copies its receipt and lock
  there. The legacy files are left in place. A legacy deployment recorded against a single root needs that
  root to be found: from its recorded absolute target root, from the registry, or by matching the home
  directory or the directory you run from. If the root cannot be found, the deployment is reported and not
  migrated.
- **More than one** non-empty legacy global deployment: none is migrated. Each is reported with guidance.
  Squad does not choose one for you.
- **Projects.** When a project-scope command, or a picker-driven update, reaches a project that has no home
  state but still has `.kyber-weave/squad.receipt.json` in its repository, Squad imports the receipt and lock
  into `~/.kyber-weave/squad/projects/<root-key>/` and registers the project. The repository's files are not
  changed. From then on the home state is authoritative.
- **Dry run.** With `--dry-run`, nothing is written, and the migration ledger is not written either. The output
  states that the legacy state at each path will be migrated on the next run without `--dry-run`. Install,
  update, and uninstall stop after that report.
- **Locking and interruption.** Each copy or import runs under the same lease an install takes for the root.
  If another transaction holds it, nothing is written, a warning says so, and the next run retries. A global
  copy writes the lock first and the receipt last. A crash that leaves a lock with no receipt is completed on
  the next run, as long as the home lock is byte-identical to the legacy lock. A different home lock blocks the
  copy and is reported for you to inspect.
- **Ledger.** Squad records each completed copy and import in `~/.kyber-weave/squad/migration-ledger.json`, so
  an uninstall of migrated state is not undone when the legacy files are migrated again. A malformed ledger is
  read as empty, with a warning. Fresh installs are not affected by the ledger.

**Upgrade every machine that runs Squad.** Older CLI versions keep reading the legacy locations, and the legacy
files are kept so that rolling back to an older CLI still finds state. Once a project has been imported, its
home state wins, so any change made to its legacy files after import is not seen by the newer CLI.

### Doctor findings

`kyber-weave squad doctor` runs the migration before it reports, so it can write. It is not a read-only check.
It reports these:

- **Stale registry entries**: a registered project whose path is missing, whose key no longer matches, or whose
  receipt is missing. Doctor warns that global updates skip it until its path is restored or its receipt is
  reinstalled. Uninstall cannot clear the entry: it requires an existing project directory, so an entry whose
  directory is gone stays flagged until that path returns. `squad update --global --projects` skips a stale
  named path with a warning.
- **Unmigrated legacy global roots**: a legacy global deployment that was not migrated, with the reason and the
  guidance for it. This includes the roots that were ambiguous (more than one legacy receipt, none chosen), those
  whose binding root could not be resolved, and those already migrated, whose home copy was removed on purpose.
- **Retained in-repo state**: a registered project, still live, that holds `.kyber-weave/squad.lock.yml` or
  `.kyber-weave/squad.receipt.json` from an earlier release. Squad retained these files, and they should be
  removed from version control. A stale project is not warned about this way.
- **Leftover MCP server keys**: a client configuration still declaring one of the pre-rename server
  keys — `kyber-weave`, `kyberdash`, or `kyber-weave-arbiter` — where doctor can prove it is the old
  spelling of `kw-docs`, `kw-dash`, or `kw-arbiter`. It is reported as `KW-MCP-WIRE-007`
  (**Warning**) and left in place: nothing is rewritten, and the verb's exit code does not change.
  The remedy is `kyber-weave docs mcp-migrate`. An old key that is present but not provably ours is
  `KW-MCP-WIRE-008` (**Info**) and is likewise reported and left alone. `kyber-weave docs init`
  reports the same two findings, with the same effect on its exit code.

---

## Copilot system prompt override (opt-in)

By default GitHub Copilot's chat in VS Code uses its own top-level system prompt. This optional
step replaces that prompt with Kyber-Weave's prompt. The prompt sends work to the conductor only in
repositories that have `.kyber-weave/kyber-weave.yml`, and it acts as a general coding assistant
everywhere else.

**The effect is machine-wide.** VS Code reads the setting only from your user settings, and one
background process serves every window. Once on, every Copilot chat on this machine uses the prompt,
including chats in repositories that do not use Kyber-Weave. The setting is labelled experimental in
VS Code. The limits are in the [runbook](copilot-prompt-runbook.md#known-limits).

```bash
# Preview: writes nothing
kyber-weave squad copilot-prompt install --dry-run

# Turn on for every VS Code build found (stable and Insiders)
kyber-weave squad copilot-prompt install

# Turn on for one build only, without the confirmation prompt
kyber-weave squad copilot-prompt install --flavour insiders --yes

# Check which builds point at the prompt
kyber-weave squad copilot-prompt status

# Turn off and remove the prompt file
kyber-weave squad copilot-prompt uninstall --yes
```

- `install` writes the prompt to `~/.kyber-weave/copilot/system-prompt.yaml` and adds one `*` entry
  to `chat.agentHost.copilot.modelCapabilityOverrides` in each build's `User/settings.json`. Other
  entries and comments in that file are kept.
- `install` asks you to confirm and names each settings file. With no terminal attached, pass `--yes`,
  or it exits `2`.
- `install` refuses a file that already has a `*` entry from somewhere else. It changes nothing and
  exits `1`. Remove that entry by hand, then run `install` again.
- `uninstall` removes only the entry that names this prompt file, then deletes the prompt file. It
  leaves an empty `"chat.agentHost.copilot.modelCapabilityOverrides": {}` object in `settings.json`,
  which is harmless.
- `status` takes `--flavour` only. `--dry-run` and `--yes` have no effect on it.
- Restart VS Code after `install` or `uninstall`. Chats already open keep the prompt they started with.
- `kyber-weave update` refreshes the prompt file, but only if it is already installed. It never
  installs it.

Turning it on is not a project setting. Do not add it to a project's `.vscode/settings.json`:
VS Code ignores that key there.

**Using the conductor.** In a repository with `.kyber-weave/kyber-weave.yml`, the prompt asks the
model to ask you to switch to the `conductor` agent in the agent picker for non-trivial work, rather
than starting the conductor itself. The conductor is an agent you select, not a skill. The agent-scoped
deny hook from PR 576, recorded as "The Copilot conductor holds tools a hook denies it", guards it
beside the prompt.

### Check that it is live

Run `kyber-weave doctor`. When the override is on, it adds `copilot.prompt.*` checks. The newest
AgentHost log must show `mode=replace`. Doctor explains each failure and the fix. The runbook covers
each check and the silent fallback in [Copilot system-prompt override runbook](copilot-prompt-runbook.md).

### Retest after each VS Code update

VS Code may change or remove this setting in any release. After every VS Code update:

1. Restart VS Code and send one chat message.
2. Run `kyber-weave doctor`. The `.log` check must pass with `mode=replace`.
3. If the check fails or the setting is gone, run `kyber-weave squad copilot-prompt uninstall --yes`
   so no stale entry is left behind, and report it.

A live check on VS Code Insiders 1.146.0 passed: a signed-in chat reported the Kyber-Weave identity,
loaded a skill, ran a shell command and found deferred tools, and the host log showed `mode=replace`
in every session. The full results are in the [runbook](copilot-prompt-runbook.md#live-verification-status).
HydraFusion Cascade was not observed, so its coverage is an open limit.

---

## Kyber-Weave skills in a Squad deployment

Kyber-Squad deploys its Kyber-Weave skills beside its Squad skills: `kw-codegraph`, `kw-onboarding`,
`kw-docs-authoring`, `kw-docs-integrity-review`, `kw-docs-onboarding`,
`kw-cli`, `kw-model-profile`, `kw-review-rules`, and `kw-spec-conductor`. They come from `.apm/skills/` in the repository.
Every directory there that holds a `SKILL.md` ships, so a skill added later ships with the next
release. They follow the Squad lifecycle at the same scope and on the same targets as the Squad
skills:

- **Global scope.** `kyber-weave squad install --global` writes them into each selected harness's
  user-level skills folder. For Claude Code that is `~/.claude/skills/kw-docs-authoring/SKILL.md`,
  beside `~/.claude/skills/task-gate/SKILL.md`.
- **Project scope.** `kyber-weave squad install` writes them into the project's harness folders the same way.
- **Receipt.** They are recorded in the Squad receipt. `squad status`, `squad update`, and
  `squad uninstall` treat them as Squad files.

They arrive with a release that carries them. Run `kyber-weave update`, or
`kyber-weave squad update --global` for a global deployment, to move to that release. A
`kyber-weave` run from a repository checkout gets them from the checkout at once.

### Where Kyber-Squad is deployed, skip the docs-init skill

`kyber-weave docs init` also deploys the Kyber-Weave skills, through APM, into the project. Where
Kyber-Squad is already deployed, those skills would arrive twice, so run `docs init` with `--no-skill`:

```bash
kyber-weave docs init . --no-skill
```

A project that uses Squad at project scope and also runs `docs init` shares some folders. For the
Antigravity target, both write `.agents/skills/<name>`. Neither writer refuses the other's file by
design. If `docs init` writes a path that Squad owns, `kyber-weave squad status` reports the file as
modified. If Squad meets a file that `docs init` wrote and Squad does not own, `squad install` or
`squad update` refuses and writes nothing. A harness that reads both user and project folders may
list a skill name twice when Squad is global and `docs init` targets that harness in the project. The
impact of that is low.

### An unmanaged copy blocks the update

If you copied a Kyber-Weave skill by hand to a path that Squad now deploys to, for example
`~/.claude/skills/kw-docs-authoring`, `kyber-weave squad update --global` refuses with
`UnmanagedCollision` and writes nothing. Remove the copy and run the update again. If the copy's
bytes match the release, `kyber-weave squad install --global --adopt` claims it instead.

---

## KW skills are never deployed

Kyber-Squad also uses **KW skills**: guidance an agent loads on demand through the kw-docs `load_skill` tool. They
are a different kind of skill from the harness skills above and `squad install` and `squad update` never write one
into a harness skills folder, global or project. They live in the repository's `standards/skills/` folder (and a
shipped pool inside the binary, empty today), so there is nothing to deploy and nothing for `squad status` to track.

What you do see is a list. Every dispatched agent whose technology or role has skills assigned carries a
`<kw-skills>` part in its prompt: an opening line, then one `- <name>: <description>` line per skill. A skill is
assigned in `standards/<technology-or-role>/<name>.skills.yml`, a plain YAML list of skill names. The agent calls
`load_skill` with a name to read the skill.

- **Add a skill.** Create `<docs-root>/standards/skills/<name>/SKILL.md` with `name` (equal to the folder) and
  `description`, then list the name in the `.skills.yml` of each technology or role that should see it. A repository
  skill beats a shipped skill of the same name.
- **Check it.** `kyber-weave docs validate .` reports a malformed list, a listed name with no folder, a listed skill
  that no longer ships and that neither pool has (a warning), a `SKILL.md`
  with no `name` or `description`, a `name` that differs from its folder and a legacy `.skills.md`
  ([the rules](../ci-pipelines/rule-reference.md#kw-skills--docs-validate)).
- **Upgrade a repository.** `kyber-weave docs standards migrate` writes `[]` for a missing `.skills.yml`. It does
  not convert an old `<name>.skills.md`: move any real guidance into a skill, list it, then delete the file.

How the pool, the lists and the dispatch fit together is in the
[architecture](architecture.md#13-kw-skills-the-on-demand-pool).

---

## Common Workflows

### First-Time Installation

The guided path is the `kw-onboarding` skill (see the top of this page). By hand, to install the
squad into a project:

```bash
kyber-weave squad install
```

To preview the planned operations without writing to disk:

```bash
kyber-weave squad install --dry-run
```

To deploy specific targets or exclude certain harnesses:

```bash
kyber-weave squad install --target claude,cursor --exclude warp
```

To install into a directory other than the current one, name the deployment root with `--path` (a non-default positional `[path]` together with `--path` is rejected):

```bash
kyber-weave squad install --path /path/to/project --target claude,cursor
```

### Copilot CLI: raise the large-output limit

If you use the `copilot` target with GitHub Copilot CLI, set this once in the shell that starts it:

```bash
export COPILOT_LARGE_OUTPUT_THRESHOLD_BYTES=32000   # PowerShell: $env:COPILOT_LARGE_OUTPUT_THRESHOLD_BYTES = "32000"
```

Copilot CLI saves any tool result over 20 KiB to a file instead of showing it to the agent, and CodeGraph answers
run larger, so agents stop using the code index. `kyber-weave doctor` checks this and warns (it never fails); see
[the runbook](../docgraph/mcp-runbook.md#the-copilot-cli-large-output-limit). Kyber-Weave does not edit your shell profile.

### Adopting Existing Files

If a project already contains agent or skill files that match canonical Squad content byte-for-byte, `squad install` normally treats pre-existing unmanaged files as a conflict. Use `--adopt` to claim exact-match files into Squad ownership:

```bash
kyber-weave squad install --adopt
```

Any pre-existing file whose content diverges from the canonical source will not be adopted and will safely abort the transaction.

### Updating Deployments

When a new version of Kyber-Weave is available, upgrade the project's deployed squad:

```bash
kyber-weave squad update
```

Without `--target`, update reuses the deployment receipt's target roster. To add a target,
pass the complete desired set, including every existing target that should remain. For example,
to add `codex` to an existing `claude` deployment:

```bash
kyber-weave squad update --target claude,codex
```

The explicit list replaces the desired target roster for that update; it is not merged with the
receipt. Update does not auto-detect filesystem markers. The same selection rules apply to
`--dry-run`.

By default, `squad update` preserves locally modified managed files and reports a drift warning. To intentionally overwrite local modifications with the upstream canonical version, pass `--replace-managed`:

```bash
kyber-weave squad update --replace-managed
```

When a release no longer renders a file that an earlier install or update deployed, `squad update`
deletes it if its bytes still match the receipt. A copy an operator edited stays in place and stays
owned, even with `--replace-managed`; delete it by hand if it is no longer wanted. This is how
`create-pull-request-github` leaves a host that deployed it before it was retired into
`kw-create-pull-request`.

### Checking Deployment Status and Health

Verify the integrity of installed files, inspect version alignment, and detect unmanaged drift:

```bash
kyber-weave squad status
```

Run diagnostic checks on renderer coverage (which of the thirteen declared targets can install today), the Kyber-Weave MCP server, and — in a workspace with `.devin/` — any Squad agent or skill Devin would load twice:

```bash
kyber-weave squad doctor
```

Both scopes also report stale registry entries, unmigrated legacy global roots, and in-repo state retained
from an earlier release. See [Doctor findings](#doctor-findings).

### Uninstalling

Remove all managed files and deployment state:

```bash
kyber-weave squad uninstall
```

For scripted runs attached to a terminal, `--yes` skips the confirmation prompt:

```bash
kyber-weave squad uninstall --yes
```

Locally modified files are preserved during uninstallation unless explicitly cleaned up by the operator. If no receipt exists, uninstall is a clean no-op.

To remove one harness and leave the rest, name it. A named harness defaults to the global scope, as `squad install --target <harness> -g` does; add `--project` for the local project:

```bash
kyber-weave squad uninstall claude
kyber-weave squad uninstall cursor --project
```

Only that harness's files and hook entries go. Empty hook containers that the removal leaves behind are dropped, while empty arrays you wrote yourself stay. The receipt is kept while other harnesses remain and is removed with the last one. Naming a harness that is not in the receipt exits 2. `--global` and `--project` cannot be combined, and with a harness `--path` is valid only with `--project`.

`kyber-weave squad uninstall --global` removes only global state and files. It opens no picker and changes no
registered project. A project uninstall also removes that project's registry entry.

---

## Concurrent Harness Instances

Model profiles and presets have their own page: **[Model profiles and model presets](model-profiles.md)**.
That page covers the six semantic profiles, the per-harness token shapes, creating and
validating a preset, and switching or reverting one.

This section covers the other half of the same problem: running a harness against a selected
preset in an isolated instance, so two projects can use different profiles at the same time.

### 1. Running Isolated Harness Instances (`squad run`)

Different projects frequently require different model presets on the same harness simultaneously.
Deploying agents directly into project repositories clutters source control, while modifying the
global home creates cross-project interference.

Kyber-Squad solves this with `squad run`:

```bash
# Launch a harness using the active project preset selection
kyber-weave squad run claude

# Pass arguments directly to the underlying harness executable
kyber-weave squad run claude -- --verbose --dangerously-skip-permissions
```

When `kyber-weave squad run <target> [-- <args>...]` is executed:
1. Squad resolves the current project's selection from `~/.kyber-weave/squad/selections/<root-key>.yml`.
   If no selection is configured for `<target>`, it exits with **exit code 2** and suggests `squad preset use`.
2. It looks up the harness in `SquadInstanceCatalog`. If the target status is `Unsupported` or
   `SpikePending`, it exits with **exit code 2** stating the reason.
3. It provisions or refreshes an isolated instance directory at
   `~/.kyber-weave/squad/instances/<target>/<preset>/` under `SquadDeploymentScope.Instance`.
4. It synchronizes links from the main harness home directory into the instance, ensuring user
   authentication, settings, and command history remain available.
5. It spawns the harness CLI with the appropriate configuration or home redirection environment
   variable (e.g. `CLAUDE_CONFIG_DIR`) pointing at the instance directory.
6. Arguments following `--` are forwarded verbatim to the harness CLI. On Windows, npm `.cmd` shims
   are located via `PATHEXT` and executed under `cmd.exe` with proper argument escaping.
7. Squad waits for harness process exit and propagates its exact exit code.

### 2. Cleaning Instances (`squad instance remove`)

Harness instances can be inspected via `squad status --global` (under the `Instances` heading)
and pruned with `instance remove`:

```bash
kyber-weave squad instance remove --target claude --preset fast [--yes]
```

Removal reads the instance's `links.json` manifest and safely removes created symbolic links,
hard links, and directory junctions without following them into the user's main home directory.

### 3. Harness Instance Support Matrix

The `SquadInstanceCatalog` defines the redirection mechanism and support status for each target:

| Target | Executable | Kind | Environment Variable | Status | Behavior and Isolation |
|---|---|---|---|---|---|
| `claude` | `claude` | `HomeReplace` | `CLAUDE_CONFIG_DIR` | `Ready` | Replaces home; settings/history linked; Keychain sign-in shared. |
| `codex` | `codex` | `HomeReplace` | `CODEX_HOME` | `Ready` | Replaces home; `auth.json` linked in file mode; keyring mode per instance. |
| `copilot` | `copilot` | `HomeReplace` | `COPILOT_HOME` | `Ready` | Replaces entire home; keychain token shared. |
| `pi` | `pi` | `HomeReplace` | `PI_CODING_AGENT_DIR` | `Ready` | Replaces agent dir; settings, sessions, and auth linked. |
| `opencode` | `opencode` | `ConfigLayer` | `OPENCODE_CONFIG_DIR` | `SpikePending` | Observed on OpenCode 2.4.1, Darwin 27.3.0 (macOS), 2026-11-25: `OPENCODE_CONFIG_DIR` replaces the config root rather than merging it with `~/.config/opencode`. Credentials still resolve from the data directory, and `XDG_CONFIG_HOME` does the same replacement and does load an agent placed there. Proposal: `PROPOSE: HomeReplace`. The catalog kind stays `ConfigLayer` and the status stays `SpikePending`. |
| `kilo` | `kilo` | `ConfigLayer` | `KILO_CONFIG_DIR` | `SpikePending` | Layers config over global home; override priority pending verification. |
| `cursor` | `cursor` | `ConfigLayer` | `CURSOR_CONFIG_DIR` | `SpikePending` | Config layer; CLI config redirection pending verification. |
| `zcode` | `zcode` | `ConfigLayer` | `ZCODE_STORAGE_DIR` | `SpikePending` | Config layer; `ZCODE_STORAGE_DIR` vs `ZCODE_DATA_BASE_DIR` pending verification. |
| `antigravity` | `antigravity` | `None` | *None* | `Unsupported` | Antigravity does not support configuration or home directory redirection via environment variable. |
| `factory` | `factory` | `None` | *None* | `Unsupported` | Factory does not support configuration or home directory redirection via environment variable. |
| `commandcode` | `commandcode` | `None` | *None* | `Unsupported` | CommandCode has no config-directory variable and no XDG base directory: only whole-`HOME` redirection can move it, which also moves authentication and system-tool state. Its global root is `~/.commandcode`, not the home directory a link sync would copy. |
| `devin` | `devin` | `None` | *None* | `Unsupported` | Devin stores configuration in system app data and does not support instance directory redirection. |
| `warp` | `warp` | `None` | *None* | `Unsupported` | Warp deploys skills only and does not support agent directory redirection. |

- **`HomeReplace`**: The environment variable points the harness at a complete home directory.
  Rendered agents exist directly in the instance, while all other top-level directories and files
  from the main home are linked.
- **`ConfigLayer`**: The harness supports a secondary configuration folder loaded after global config.
  Only rendered agents reside in the instance folder. A `SpikePending` row may carry observed
  behaviour that the proposed kind would change; Kind stays the catalog value until that proposal
  is accepted.
- **`Ready`**: Verified and supported for concurrent execution via `squad run`.
- **`SpikePending`**: Candidate configuration variables identified; awaiting live platform verification.
  A `SpikePending` row may carry observed behaviour that the proposed kind would change.
  Attempting `squad run` exits 2 with guidance.
- **`Unsupported`**: Harness cannot isolate configuration per instance without global side effects.
  Attempting `squad run` exits 2 with explanation.

---

## Arbiter hooks

`kyber-weave arbiter install --target <t>` is the one-command path: by default it writes in
user/global scope, updates `~/.kyber-weave/kyber-weave.yml`, records the target in
`arbiter.global.targets`, sets `arbiter.enabled: true` non-destructively, and renders
[Kyber Arbiter](../kyber-arbiter/runbook.md) decision-gate hooks through the existing Squad
install pipeline. Use `--project` to opt into repository scope and `--path <PATH>` only with
that flag. `squad install` and `squad update` render the same hooks when the project's
`arbiter.enabled` is true. With it off, they still write the hook that
[inserts each worker's task prompt](../kyber-arbiter/architecture.md#an-install-with-the-arbiter-off), without the guards. `--provider ""` means `none`; a second install is an idempotent
no-op. The runtime `--scope global` hook resolves the project config first; when the project
has `arbiter.enabled: true`, a Claude dispatch is evaluated under the project's configuration unless the
project opts out or a project hook covers it, and other harnesses log `deferred-to-project` and let the project
decision win. The runbook lists the log lines and the `doctor` and `status` lines.

Eleven targets are hooked in user/global scope: `claude`, `copilot`, `opencode`, `pi`, `codex`,
`cursor`, `kilo`, `antigravity`, `factory`, `devin`, and `commandcode`. `commandcode` is gated
through a mod, because the hooks in its `settings.json` match only `shell`, `read`, `write` and
`edit` and never see an `agent` dispatch; the mod registers `beforeToolCall`, which fires for
every tool call, and is the only surface that can block one (see the
[Arbiter design check](../kyber-arbiter/architecture.md#the-command-code-design-check-2026-11-26)).
`warp` and `zcode` render no hooks by default and are classed as
fallback-only (register `kw-arbiter` via `kyber-weave-arbiter serve` in MCP settings; ZCode is
fallback-only at both project and global scope because hooks are not rendered without manual
harness flag enablement `hooks.enabled: true` in `~/.zcode/cli/config.json`).

| Target | What is rendered |
|---|---|
| `kilo` | The owned plugin shim `.kilo/plugin/kyber-arbiter.ts` (project) or `~/.config/kilo/plugin/kyber-arbiter.ts` (global). The shim resolves and verifies the repo root from its own plugin location (nearest `.kyber-weave/kyber-weave.yml`, fallback `.git`), binds it into the spawn and envelope `cwd`, and blocks clearly when none resolves. |
| `antigravity` | Squad's owned top-level group `kyber-arbiter` in `.agents/hooks.json` (project) or `~/.gemini/config/hooks.json` (global). Post-dispatch outcomes are logged and reported by `audit`, never delivered, and returns are unobservable — completion checks answer `returns-unobservable` and allow. Each rendered agent carries an `arbiter-not-enforced` (`no-post-dispatch-feedback`) record. |
| `factory` | An owned block in `.factory/hooks.json` (project) or `~/.factory/hooks.json` (global) — unless `.factory/settings.json` has a `hooks` key and `.factory/hooks.json` is absent, in which case the block is dropped and `arbiter-not-enforced` (`settings-hooks-shadowed`) is recorded: Factory reads that `settings.json` key only while `hooks.json` is absent, and rendering the file would silently disable the user's hooks. The fix, printed with the record: move the user's hooks into `.factory/hooks.json`, then run `squad update`. |
| `devin` | An owned block in `.devin/hooks.v1.json` (project) or `~/.config/devin/config.json` (global). Post-dispatch outcomes are logged and reported by `audit`, never delivered, so each dispatcher agent carries an `arbiter-not-enforced` (`no-post-dispatch-feedback`) record. |
| `zcode` | Classed as fallback-only (degraded with fallback): hooks are not rendered at project or global scope without manual harness flag enablement (`hooks.enabled: true` in `~/.zcode/cli/config.json`). Register `kw-arbiter` via `kyber-weave-arbiter serve --repo-root <root>` in MCP configuration. |
| `commandcode` | The owned mod `.commandcode/mods/kyber-arbiter.ts` (project) or `~/.commandcode/mods/kyber-arbiter.ts` (user/global). It registers `hooks.beforeToolCall`, filters `toolName === 'agent'`, and spawns `kyber-weave-arbiter hook --harness commandcode` (with `--scope global` at user scope) with the plugin envelope, blocking with the Arbiter's reason. The hooks in `settings.json` cannot see an `agent` dispatch, so the mod is the only surface that can gate one. |
| `warp` | No hooks: MCP fallback only. Register the `kw-arbiter` server — `kyber-weave-arbiter serve --repo-root <root>` — as an MCP server in Warp's configuration (`~/.warp/.mcp.json`). Squad writes no MCP configuration for Warp, so until registered only the advisory marker fallback enforces there. |

On `codex`, `cursor`, `antigravity`, `factory`, and `devin` the hooks live in a file the
user also owns — or, on Antigravity, beside groups the user owns. Squad splices its own
marked entries into those files
([ADR 0054](../adr/0054-squad-owned-blocks-in-shared-hook-files.md)) and tracks each
entry's location and digest in `kyber-squad.receipt/v3`; the user's entries are left in
place. A hand edit inside Squad's entries is reported by `squad status` and `squad doctor`
as drift, naming the file and the container. On `pi`, `kilo`, `opencode` and `commandcode` the hook is an owned
extension/plugin/mod file (ADR 0026 amendment); the Pi file and a project's Command Code mod need project
trust to load (see below).

A hook that never runs enforces nothing, so grant the trust gate at install time — `arbiter
install`, `squad install`, and `squad update` print the applicable step:

| Harness | Trust step |
|---|---|
| Claude | Accept the workspace trust dialog. `claude -p` sessions never count and stay unenforced. |
| Copilot in VS Code | Open a trusted workspace with `chat.useHooks` enabled. |
| Codex | Trust the project's `.codex/` layer, then review and trust the new hook through `/hooks`. Every `squad update` that changes the hook needs that review again, or the changed hook is skipped. Global hook (`~/.codex/hooks.json`) requires a one-time user trust review. |
| Pi | Trust the project so that `.pi/extensions/` loads. Until trust is granted the extension does not load and dispatches stay ungated. |
| ZCode | Ensure `hooks.enabled: true` is set in `~/.zcode/cli/config.json`. Reported as `hooks-disabled-by-harness` when missing or false; otherwise uses MCP fallback `kyber-weave-arbiter serve`. |
| CommandCode | Accept the workspace trust prompt so `.commandcode/mods/` loads: a project's mods are trust-gated on first load, and until trust is granted the mod never loads and dispatches stay ungated. User-scope mods under `~/.commandcode/mods/` load without a prompt. |
| Warp | No hooks to trust. Setup instead: register the `kw-arbiter` server — `kyber-weave-arbiter serve --repo-root <root>` — as an MCP server in that harness's own MCP configuration — Squad writes no MCP configuration for either — or only the advisory marker fallback enforces there. |
| Cursor, Copilot CLI, OpenCode, Kilo | No documented trust gate. Kilo supports `KILO_PURE=1` to disable external plugins. |

Configure the provider and key per user with `kyber-weave arbiter install --target <t>
--provider <kind> (--arbiter-key <key> | --key-stdin)` — or `kyber-weave arbiter setup` for
the provider/key step alone — and diagnose
the whole installation — including the `kyber-weave-arbiter --version` probe — with
`kyber-weave arbiter doctor` and `kyber-weave squad doctor`. `arbiter uninstall --target <t>`
removes only Squad-owned arbiter files/blocks in global scope by default (or project scope with `--project`); add `--remove-key` to delete the stored key.
Task prompt insertion is installed whether or not the Arbiter is on, and `arbiter uninstall` keeps it: at project
scope in a repository with a Kyber-Weave configuration (every harness but Claude, whose hooks in agent files stay
until the next `squad update`), and at user scope
([what is kept](../kyber-arbiter/architecture.md#uninstall-keeps-prompt-insertion)).

---

## PR review workflows

Say "fix the comments on PR 901", or paste the pull request link. The
[kw-review-loop skill](../../products/kyber-squad/skills/kw-review-loop/SKILL.md) fixes each comment
that holds up, pushes, replies with the fix commit, resolves the bot's threads, and repeats until the
review bot is clean on the latest commit. It never merges. Findings that need your decision stay open and
are listed in its report.

Ask it to show its decisions first when you want to approve the fixes before it makes them. On Azure
DevOps it does one round through the Azure DevOps MCP server; that path is not tested live.

`squad doctor` warns about leftover copies of the three skills it replaced: `code-review-loop`,
`kilo-review-loop` and `pr-review-fix-comments`.

---

## Operator channel (opt-in, Copilot CLI global scope)

The conductor can reach you during an unattended (autonomous) run through an MCP server you
run yourself. You choose its name. It is off by default, and the default output does not
change. Squad does not ship that server. Turn it on in three steps:

1. Declare your server in `$COPILOT_HOME/mcp-config.json` (`~/.copilot/mcp-config.json` when
   `COPILOT_HOME` is unset), under the `mcpServers` object, using the name you chose. It must
   offer one send tool and one blocking receive tool, and return only replies you have authorised.
2. Set both environment variables in the environment that runs Squad:
   - `KYBER_SQUAD_OPERATOR_CHANNEL=true`. Only the exact value `true` turns it on.
   - `KYBER_SQUAD_OPERATOR_CHANNEL_SERVER=<your server name>`. Use letters, digits, `.`, `_`, or
     `-`, at most 64 characters.
3. Run `kyber-weave squad install --global` or `kyber-weave squad update --global`. The
   conductor is rendered with the channel only when steps 1 and 2 both hold.

With the gate on and Copilot CLI at global scope, install or update prints a warning and renders the
conductor without the channel when:

- `operator-channel-server-name-missing`: the server name variable is unset or empty.
- `operator-channel-server-name-invalid`: the name breaks the rule above. The raw value is not written
  into any file.
- `operator-channel-server-absent`: the name is valid but is not declared under `mcpServers`.

Limits:

- Copilot CLI at global scope is the only target that carries the channel. Other targets and
  project scope get only the `operator-channel-not-rendered` record against the conductor, and no name
  warning, whatever the name variable holds. Their conductor is unchanged.
- The install reads only `$COPILOT_HOME/mcp-config.json`. A config passed with
  `--additional-mcp-config` is not seen, so the channel stays off.
- The config file is followed through a symlink to its target. A zero-length target is refused before
  it is opened, and so is any target that is not a regular file. The file is capped at 1 MiB, and a
  leading byte order mark is skipped. Any I/O, permission, or JSON error counts as the server being
  absent. The zero-length test is an approximation: .NET cannot report a file's type without opening it,
  so a special file that reports a non-zero length is not caught by it.
- The gate is read when Squad renders, not when the conductor runs. To turn it off, unset the
  variable and run `update --global` again.
- A reply answers one hard-block question. It never authorises merge, publish, delete, or spend,
  and it never approves a gate or widens scope.
- The per-call wait of the receive tool is up to five minutes. The MCP client's own timeout is not
  documented, so confirm it in your sandbox before relying on the full wait.

Design and trust model: [ADR 0045](../adr/0045-conductor-operator-channel-opt-in.md) and
[architecture §8](architecture.md#8-rendering).

---

## Delivery circuit-breaker

For delivery intake, a concrete failure is diagnosed before routing by artifact,
even when the request also names an explicit plan/spec choice or an existing plan.
The conductor preserves that choice and existing artifact for the post-diagnosis
handoff. An explicit choice without an undiagnosed failure skips the intake assessment.
For a nontrivial diagnosed defect in a Ready task, the architect assesses whether the
approved contract still fits. Required revisions return to the artifact author and
reopen approval before implementation; unchanged contracts return to the original worker.

The conductor keeps the same developer session for a task's review fixes and
verification when the harness can resume it. The reviewer remains independent and
can retain its own review history between passes. Stateless harnesses receive a
self-contained recovery brief with previous findings, decisions, and failed approaches.
The conductor records session handles and replacement reasons on the execution artifact.

Deployed `conductor`, the developer tiers (`dev-easy`/`dev-medium`/`dev-hard`), and `devops` stop
unbounded test-fix loops: 3 incremental fixes per implementation or rework dispatch, 3 conductor
rework dispatches per failure cluster per run, A→B→A oscillation detection, and
escalation through `STATUS: ESCALATION` / `ESCALATION: circuit-breaker`. Caps,
cluster identity, JEV checkpoints, and the closed trigger set are in
[architecture §9](architecture.md#9-conductor-execution-circuit-breaker) and the
[requirements harvest](requirements.md#conductor-execution-circuit-breaker).
Kyber-Squad has no separate runbook; this onboarding page is the operator pointer.

---

## Task execution runbook: inlined packets, fast testing, and completion digests

Conductor coordinates task execution with strict context boundaries, pre-computed test commands,
and standardized completion digests to minimize token consumption and eliminate validation churn:

### One execution contract, two entry points

The rules below live in the canonical `delivery-execution` skill, not in an agent body and not in
a conductor reference. `conductor` loads it for plan- and spec-backed work; the `bug-crusher`
workflow loads the same skill when one escalated defect becomes a plan. A canonical skill is
emitted for every target, where a conductor-only reference is not, so the one-defect path on a
narrower harness obeys the same queue, exit gate, breaker and council instead of a paraphrase.
Neither entry point restates the rules; if you are editing one of them, the contract change
belongs in the skill.

**What bug-crusher delegates.** Its roster carries the agents its escalated path actually starts:
`architect` (planning the escalated defect), `code-reviewer` (the finished fix), and the three
developer tiers that take the fix and write its failing test — `dev-easy`, `dev-medium`,
`dev-hard` — alongside the investigator, `docs-dev`, `devops`, and the two council seats it starts
when the reviewer cannot start its own. A fix dispatch that belongs to no task starts on
`dev-medium`. Discovery is the architect's own delegation and the owner is the human, so
`research-agent`, `product-owner` and `platform-researcher` stay off the roster. The roster is what scopes the
`root-fixer` capability profile's `delegate` grant.

**Bug-crusher does not write the plan.** `architect` owns every write to a plan artifact,
including its status line and its index row. The bug-crusher session asks for the write and
relays the result; recording a decision in the plan, or advancing its status, is one re-invocation
of `architect` with the gate id, not an edit by the orchestrating session.

### Inlined task packets (zero plan context hunting)

Conductor task packets are self-contained, and the conductor no longer writes them. `kyber-weave docs tasks`
derives one prompt per task from the plan, at finalization, into its tracked task file — `docs/plans/<plan>.tasks.yml`
beside a plan, `<spec-folder>/tasks.yml` beside a specification — committed with its artifact, so
a push carries it to whichever machine resumes the run
([ADR 0063](../adr/0063-the-task-file-is-tracked-and-the-plan-stays-authoritative.md)). At dispatch
the conductor validates that file, picks each task's agent by matching the capabilities the task
needs against the descriptions of the agents it can dispatch
([ADR 0080](../adr/0080-plan-tasks-name-capabilities-and-the-conductor-chooses-the-agent.md)), and
dispatches each worker by **task id** alone. The worker's first
action is `kyber-weave docs packet <task id> --agent <its name>`, which finds the Ready plan, checks the task file
against it, and prints that one packet with `{worktree}` filled in; `--prior-results <file>` adds the
earlier workers' reports as they were written. The conductor never pastes or paraphrases a packet,
because a packet the conductor retypes is a packet nobody validated. `kyber-weave docs tasks <plan>
--list` prints one line per task.

Rather than pointing workers to large plan or specification documents under `<plan-index>` or
`<specification-index>` (which workers are forbidden from reading), each prompt carries five
essential items:

1. **Objective and strict boundary**: Explicit statement of what to change and what must not be touched.
2. **Entry-file table**: Exact relative file paths, roles, key symbols, and assigned actions.
3. **Acceptance criteria checklist**: Complete checklist that the worker must satisfy before handoff.
4. **Pre-computed test runner command**: The exact direct assembly runner invocation targeting the assigned test class.
5. **Test/verification contract**: The tests the task writes, what its failing run must show in test-first mode, the test commands, and exit gate expectations.

`docs validate` and the docs MCP validate tool check the file before a run relies on it: it must
agree with its plan (`KW-DOC-TASKS-002`), carry a digest that still describes the plan (`-003`), hold
a command and acceptance criteria in every prompt (`-004`), and send no worker into a plan
(`-005`). A Ready plan with no task file warns (`-006`) unless its frontmatter says `task-file: none`, a copy of the file left beside it under another name fails (`-007`), and `docs validate --merge-ready` fails when
a file is left behind (`KW-DOC-LIFECYCLE-005`) — which is why closeout removes it with `git rm` in
the commit that archives the plan. The plan stays the authority: it is what the owner approved, and
the Arbiter reads its tasks.

**The `session` group keeps related work in one worker session.** Each task's `session` value is the
architect's decision, not the conductor's. Tasks that share one continue a single worker session
where the harness allows continuation, so a follow-up fix does not pay to rediscover context a
previous worker already had. In test-first mode a task's tests and its code are already one
dispatch: one worker writes the tests, runs its task gate with `--red`, implements, and runs the gate
again ([ADR 0076](../adr/0076-test-first-is-one-worker-per-task.md)).

**Each finished task commits with `Task: <id>` and its report in the commit body**, and the branch
is pushed after each integrated task, so `kyber-weave run start --resume <branch>` lists what is done
and what each worker found. That is also the reason a worker prompt may not say "do not commit": a
mid-run push that carries nothing leaves a resumed run with nothing to read.

### Fast assembly runner invocation

Task packets pre-populate the direct xUnit assembly runner rather than full `dotnet test` invocations:

```bash
dotnet tests/KyberWeave.<Project>.Tests/bin/Release/net10.0/KyberWeave.<Project>.Tests.dll -class "<namespace>.<Class>"
```

Workers build once (`dotnet build KyberWeave.sln -c Release`), then execute class-filtered tests
against the compiled DLL with `--no-build`. This avoids multi-second MSBuild project re-evaluation
on every inner loop turn, reducing test feedback latency to sub-seconds (<500ms). Full test suite
runs are reserved strictly for the final council review, which runs it on the
integrated head in the first full review, and for CI. No worker runs the full suite, and the conductor never dispatches
a full run, even for a cross-cutting change: the worker runs a targeted set and names what it
did not run. A worker's task end runs only the test classes its task touched. A task with no
covering class reports `TESTS: total=0` with the reason; zero tests run is not zero failures.

### Standardized 6-field completion digest

Workers report dispatch completion using an unambiguous 6-field schema:

```text
STATUS: PASS | FAIL | ESCALATION
FILES: <comma-separated-paths>
TESTS: total=N failed=N passed=N
COMMIT: <commit-sha>
REMOTE_HEAD: <remote-head-sha | UNPUSHED>
TASK_GATE: PASS | FAIL | NONE_DECLARED | NONE_APPLICABLE | UNAVAILABLE — agent=… gates=… failed=… skipped=… report=… runs=…
```

Conductor rejects digests when any required field is missing (every developer worker owes all six fields), when `STATUS: FAIL` is reported, or when `TASK_GATE:` is missing or `FAIL`. Only a valid escalation is exempt from the `FILES`, `TESTS`, `COMMIT`, `REMOTE_HEAD` and `TASK_GATE` rules: that is `STATUS: ESCALATION` with exactly one `CIRCUIT_BREAKER_TRIGGER:` token from the closed set and its required payload lines (`FAILURE_CLUSTER` and `RECOMMENDED_ACTION` always, plus `CONTRADICTORY_INVARIANTS` for `INVARIANT_CONTRADICTION` and `BLAST_RADIUS` for `BLAST_RADIUS_EXCEEDED`). A valid escalation routes the task to architect mediation but never completes it or clears its exit gate, and a `STATUS: ESCALATION` without a valid trigger is rejected like any completion digest; the full rule is in the [requirements](requirements.md#conductor-execution-and-worker-invariants).
Standardizing this schema eliminates rejection rework caused by formatting variations.

### What every dispatched worker carries

Every worker a run dispatches arrives already holding four rules, injected into its rendered body from
one file, `products/kyber-squad/shared/worker-baseline.md`: discover before you read, do not open a
plan or specification, never run the full test suite, and batch independent reads into one round trip.
`SquadWorkerBaselineInjector` applies the block in the render pipeline, so it sits in the worker's own
instructions on every turn with no load step and nothing for an operator to switch on.

What that means in practice:

- **One file to read, and one file to change.** The baseline is repository content, not a home-owned
  override: there is no per-user equivalent to `response-guidance.md`. A host that wants a different
  worker rule edits the canonical file and re-renders, rather than editing a copy that the next update
  would overwrite.
- **Entry points do not receive it.** `conductor`, `bug-crusher` and the other primary agents run in a
  session whose own instructions already carry their rules, and the plan-read rule would contradict a
  conductor whose job is to read the plan. The block reaches dispatched workers only.
- **A project-specific rule still goes in the packet or the standard.** Injection keeps the always-on
  rules in one place; it does not make the baseline the home for anything specific to one task or one
  host repository.
- **A deployed worker shows the block exactly once.** A file carrying it twice, or a worker carrying
  none, is a rendering defect rather than a source one: re-run `squad update` against the current
  release and confirm the block appears once in the rendered body.
- **It is not a size saving on its own.** The same four rules still reach the worker; what changes is
  that one copy serves every body, so the duplication cannot drift or regrow. The rules and the check
  that holds each one are in [the worker rule map](worker-rule-map.md), and the harness behaviours the
  block depends on, with what this tree can and cannot establish, are in
  [the capability matrix](requirements.md#harness-behaviour-the-product-relies-on).

### Worktree MCP setup and canonical binding

When conductor executes concurrent tasks in isolated git worktrees, MCP configuration binds to the canonical repository root rather than ephemeral worktree paths:

1. **Argument splicing**: Worktree MCP setup splices `--repo-root` and `--path` arguments to absolute canonical paths so tools inspect canonical governance and symbols.
2. **Symlink guard (fail closed)**: Worktrees must never create symbolic links or reparse points to `.codegraph/` (background watchers would mutate the canonical database from worktree state). Worktree setup fails closed if a `.codegraph` symlink is detected.
3. **A worktree indexes itself**:
   ```bash
   kyber-weave doctor --ensure .
   ```
   Run it in the worktree, as its first command. A worktree does not share the canonical checkout's index: it builds its own, at about 8 seconds and about 223 MB until cleanup removes it. A shared index was measured answering for another branch — a method added on the worktree's branch was found from the worktree and not from the canonical checkout — so the guarantee that the index describes the tree the worker is in is worth the disk.
4. **Work in the canonical checkout when you can.** Branching in place on a clean, idle checkout keeps the docs server, the architect and the workers on one revision. A worktree is for a dirty or busy checkout and for parallel workers, and it costs an index per tree. The run-start command that does this automatically arrives with the run-start surface and is not in this repository yet; until it ships, branching in place is the operator's choice.

#### The worktree limitation, per role

The MCP servers stay bound to the canonical checkout on purpose, so a worker in a worktree on another branch can be answered about the wrong code. Every docs response carries `branch=` and `repo=` in its provenance line, and `repo=` is the git directory every worktree of the repository shares — a different `root=` with the same `repo=` is another worktree of your repository, not a foreign one ([ADR 0061](../adr/0061-code-editing-runs-stop-on-unusable-tools.md)):

| Role | Code questions | Docs and standards | If the check fails |
|---|---|---|---|
| Developers, `docs-dev`, investigator (shell) | `codegraph explore` from the worktree's shell, against its own index. Never the MCP `codegraph_explore` when `branch=` differs. | `kw-docs` for standards, which rarely differ by branch. Direct read of the worktree's copy for any document being edited. | `doctor --ensure` follows `stop-on-tool-failure` |
| `code-reviewer` (shell) | Same, before any lens | CLI `docs validate` and `docs drift` in the worktree | Same |
| `review-lens`, `review-triage` (no shell) | The packet carries the cycle's `evidence.md`, which names the diff, and, when the run uses one, the absolute worktree path. The lens passes that path as `codegraph_explore`'s `projectPath`, which answers from the worktree's own index; with no worktree named it uses the server's default project. Direct reads only when that call cannot answer for the packet's branch: an error, a not-indexed reply, or a provenance `branch=` that differs, naming the mode as `projectPath: error`, `projectPath: not-indexed` or `projectPath: wrong-branch <got> vs <wanted>` in the direct-read reason. They read the worktree the packet names, and the checkout itself only on a run that names no worktree. | `kw-docs` for standards | A lens that cannot read reports `SKIPPED` with the reason |
| `architect` (shell) | The packet carries `RUN_BASE`, `RUN_BRANCH` and, when present, `WORKTREE: <absolute path>`. If provenance `rev=` and `branch=` match, normal discovery. If not, `codegraph explore "…"` from the worktree's shell against its own index (`kyber-weave doctor --ensure` creates it), counted as a CLI discovery call. | The server cannot see a plan written into a worktree, so the architect writes to `<WORKTREE>/docs/plans/…` and runs `kyber-weave docs validate .` and `kyber-weave docs drift .` there. It leaves `--merge-ready` off: that is the pull-request gate and fails while the plan is an open Draft (`KW-DOC-LIFECYCLE-003`/`-005`), and the guard refuses it. Where a harness gives it no shell it returns `STATUS: BLOCKED` naming "server root differs: run the docs checks in the worktree" and is re-invoked with `DOCS_CHECKS: <results>`. | `BLOCKED` when no worktree path was given |

A session started inside a worktree is already correct, because `--repo-root .` resolves there. A
worktree created *after* the docs server started is outside the server's reach: the refresh covers
the root the server is bound to, and nothing else.

---

## User-home response guidance

Every user-facing reply from the deployed `conductor` and `bug-crusher` agents follows one shape:
a title line, a bottom line of at most three sentences, and the open decisions. The shape is owned
by the shipped default. The operator changes the wording by editing one file, and no skill is
involved any more.

**Where it lands.** `squad install` creates `~/.kyber-weave/response-guidance.md` with the shipped
default when the file is absent (a global install, not a dry run and not a project-scope install).
`squad install` and `squad update` then copy the file's effective text into a `<response-preferences>`
block in the deployed `conductor` and `bug-crusher` entry files of every target. The file belongs to
no harness and sits beside the `squad/` state directory under your home. `squad pack` does not read
it: a packed archive always carries the shipped default.

**Edit it, then update.** Edit `~/.kyber-weave/response-guidance.md`, then run `squad update`
(add `--global` for a global deployment). Update refreshes every entry file you have not edited, and
the agents read the new text on their next turn. Running `squad update` alone does not change a
file you have not touched, and it never overwrites an edit to the home file.

**Locally edited entry files stop receiving updates.** If you edit a deployed `conductor` or
`bug-crusher` entry file by hand, update keeps your bytes and reports it in the warnings. That file
stops receiving response-preference updates until you delete it or re-deploy.

**Project scope commits your text.** A project-scope install writes your effective text into the
entry files of every target in that repository. Those files are committed, so the text becomes part
of the repository. You own it; review it like any other repository instruction.

**How the file is refreshed.** `squad update --global` builds and validates the deployment plan
first, takes the deployment lease, then writes the guidance and commits the receipt while it still
holds the lease; the digest it records is one it read back from the file on disk. So a run that is
refused before it can deploy — an unmanaged file in the way, a failed adoption check, a legacy
layout, or another update already holding the lease — leaves your guidance exactly as it was, and
`--dry-run` writes nothing. The one window left is a failure after the guidance was written and
before the receipt committed: the new default stays in place. Run `squad update --global` again and
it adopts that file without rewriting it and records the ownership it was missing. If a newer release
has changed the default wording in the meantime, Squad cannot tell the file from one you edited, so it
keeps it and warns; delete the file to take the new default.

| State of `~/.kyber-weave/response-guidance.md` | What `squad update --global` does |
|---|---|
| Absent | Installs the shipped default and records it in the receipt. |
| Present, and its bytes already equal the shipped default | Records it in the receipt without writing anything, and reports nothing. This covers a file left by a run that failed before its receipt was committed. |
| Present, and its bytes still match the default the receipt recorded | Replaces it with the current default, and records the new digest. |
| Present, and edited by you | Preserves it and reports that it was kept. Your wording is never overwritten. |
| Present, with no record that Squad wrote it and bytes of your own | Preserves it and reports that it was kept. Delete the file if you want the shipped default back. |

The receipt that records this is the global `squad.receipt.json` under
`~/.kyber-weave/squad/global/`, in an additive `homeFiles` array: one `relativePath` and the
SHA-256 of the bytes Squad wrote. A file that cannot be read or written produces a warning and
does not fail the deployment or change its exit code: the run continues, and the warning names the
remedy — rerun `squad update --global` — for an I/O failure, a permission denial, a path form your
platform cannot represent, or a security policy that refuses the write. If the build itself ships
no readable default, nothing is written or recorded and the warning says to reinstall from a
release that ships the guidance, because a rerun of the same build cannot fix it.

**The D8 warning.** A rendered Squad content with no `<response-preferences>` block at all is treated
as older content: nothing is injected and install or update prints
`The rendered Squad content has no <response-preferences> block; response preferences were not injected.`
once. It is not an error.

**What this changes for you.** Edit `~/.kyber-weave/response-guidance.md` to change how every
Squad agent answers, then run `squad update`. You do not edit a deployed skill, and no skill is
loaded. Delete the file to return to the shipped default. The default wording is the canonical
`products/kyber-squad/response-guidance.default.md`.

**What the file may say.** The text is pasted verbatim into the entry files, with no size cap and no
style-only guard line. This is an accepted risk: the operator owns the text, and whatever you write
in it reaches the agent as instruction. Keep it to how answers are shaped, and review it before you
commit a project-scope install.

---

## Intake assessment (opt-in, per repository)

The intake assessment is the routing question the conductor asks when a request names neither a
plan nor a specification. It is **off by default** and a repository opts in.

**How to enable it.** In the repository's `.kyber-weave/kyber-weave.yml`, set the flag under
`ontology`:

```yaml
ontology:
  intake: true
```

Then run `kyber-weave docs init .` in that repository. The flag publishes an
`<intake-assessment>` property into the generated Config Reg block of the repository root
`AGENTS.md`, with the value `enabled`:

```markdown
- **<intake-assessment>**: `enabled`
```

The property is a *mode* entry rather than a path entry: `docs validate` does not try to resolve
`enabled` as a file on disk, but it still fails the build when the rendered block no longer
matches the configuration. See
[mode properties](../docgraph/architecture.md#mode-properties-are-not-paths).

**What changes when it is on.** The conductor reads the property from the repository root
`AGENTS.md`. Present → for a request whose intent is unstated, the conductor asks `architect` for
a read-only intake recommendation and takes the plan or specification path from it. Absent →
the assessment is skipped and the path continues directly to the plan choice, and the conductor
says so in one line and tells you that you can ask for a specification instead: taking the plan
path is announced, never silent, so a request that never asked for a plan does not quietly become
one. A concrete failure that has not been diagnosed still outranks the artifact-choice question:
the diagnosis runs first either way.

**How to turn it off.** Remove `intake: true` from `.kyber-weave/kyber-weave.yml` and re-run
`kyber-weave docs init .`; the property leaves the block and the assessment stops running. A
repository that never set the flag never publishes the property, so nothing to undo.

---

## Packaging (`squad pack`)

`kyber-weave squad pack` is a maintainer-only command for building release archives. It requires execution from the root of the Kyber-Weave repository containing `KyberWeave.sln` and `products/kyber-squad/squad.yml`:

```bash
# Build APM distribution zip
kyber-weave squad pack --format apm --out ./artifacts
kyber-weave squad pack --format plugins --out ./artifacts
# Build both distribution artifacts
kyber-weave squad pack --format all --out ./artifacts
```

Running `squad pack` outside the repository root fails immediately with a diagnostic directing the operator to rerun the command from the Kyber-Weave repository root (or run `squad install` if deploying agents and skills to a project).

`squad pack` also composes the Kyber-Weave skills from `.apm/skills/` into both archives, beside the
Squad skills. Before it writes anything, it loads the real Squad tree and then the composed tree: it
packs the APM archive into a scratch folder, extracts it, and loads it. The scratch folder is removed
on every path. Pack exits 1 and writes no archive when a companion skill's name equals a Squad skill
or agent, ignoring letter case (the message names both paths), or when a symbolic link sits at `.apm`,
`.apm/skills`, a companion skill's directory, its `SKILL.md`, or any file or folder inside that skill.
A refused pack leaves the archive from the last successful pack in place, and so does a failed write:
each archive is written to a temporary file beside its target and replaces it only when complete. Pack also
refuses a linked file that it would pack from `products/kyber-squad/`, wherever the link points. Files it never
packs, such as those under `.claude/`, are left out without a check, and so is everything behind a linked folder.
See the
[architecture section on canonical source](architecture.md#1-canonical-source-normalization-and-ir-construction).

Both archive formats recurse through each skill directory. They contain all canonical `SKILL.md`
files plus their retained supplemental resources, together with the Kyber-Weave skills from
`.apm/skills/` and their resource files, in each archive.
Retained local skill references must resolve in the extracted package. The APM archive additionally contains the 18 canonical
agents with their 11 owned reference files; the Agent Plugins archive never contains agents or
agent-owned resources. A fresh deployment renders every file an owner's Markdown links reach —
beside the principal by default, or in the sibling `.github/agent-references/` directory for Copilot
agent resources so Copilot CLI does not scan them as agents — with authored links resolving inside
the target output; every skill resource reaches this render except
`skills/kw-setup-dev-environment/agents/openai.yaml`, which stays packaged-only Codex skill-UI
metadata. The tracked root `.github/` self-deployment predates resource delivery and is refreshed
only by a release. Every retained resource has a reviewed disposition in the
[skill-resource dispositions audit](skill-resource-dispositions.md): non-policy content stays in
its skill directory as its durable home, portable policy lives in the
`products/kyber-squad/standards/` templates, and nothing was deleted.

Rendered `.github` trees are deployment output and are not added to the canonical product tree by
`squad pack`.

`products/kyber-squad/` is the canonical and package authority. The repository no longer carries a
project-level self-deployment: the root `.github/agents/`, `.github/skills/`,
`.kyber-weave/squad.lock.yml`, and `.kyber-weave/squad.receipt.json` were removed.

---

## Exit Codes

| Exit Code | Meaning |
|---|---|
| `0` | Success, healthy/clean status, or successful dry run. |
| `1` | Configuration error, prerequisite failure, file drift, dirty state, or transactional failure. Also a failed global update, or a `squad update --global --projects` run in which any selected project failed. Also preset file syntax error (`file:line`), unknown profile category / harness key validation failure, unresolvable canonical profiles for `preset use/clear/show` (remedy: `squad update`), missing preset referenced by lock, harness executable missing on `PATH`, or filesystem link creation failure during `squad run`. |
| `2` | Invalid CLI arguments, unrecognized target/format token, declined write confirmation, or target resolution required in non-interactive mode. Also `--projects` outside `squad update --global`, or a named project path that is neither registered nor holds importable in-repo state. Also unknown preset name, `squad run` with no preset selection for target, or attempting `squad run` against a harness with status `Unsupported` or `SpikePending`. |

---

## Related

- [Kyber-Squad architecture](architecture.md) — transaction engine, AgentIR, lowering, state model, and conductor execution circuit-breaker
- [ADR 0037](../adr/0037-squad-state-in-user-home.md) — why lock and receipt state moved to the user home, with the registry, the global anchor, and migration
- [ADR 0044](../adr/0044-squad-lock-v2-and-instance-deployment-scope.md) — Squad Lock v2 and Instance deployment scope
- [ADR 0049](../adr/0049-kyber-squad-ships-the-kyber-weave-skills.md) — why Kyber-Squad deploys the six `.apm/skills` Kyber-Weave skills beside its own
- [Requirements and degradation contract](requirements.md) — KS-001 through KS-008 specifications and the circuit-breaker harvest
- [Configuration](../configuration.md) — configuring squad settings in `.kyber-weave/kyber-weave.yml`
- [Distribution and release flow](../distribution.md) — release packaging and artifact verification
