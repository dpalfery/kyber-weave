---
id: kyber-arbiter/runbook
title: Kyber Arbiter runbook
doc-type: runbook
component: KyberArbiter
owner: dpalfery
last-reviewed: 2026-11-26
status: current
decided-by:
  - adr/0053-kyber-arbiter-three-step-decision-gates
  - adr/0054-squad-owned-blocks-in-shared-hook-files
  - adr/0071-the-arbiter-enforces-the-architect-shell-allowlist-on-claude
  - adr/0072-the-arbiter-blocks-only-on-machine-facts-and-confident-model-answers
  - adr/0087-arbiter-rules-live-in-role-and-technology-folders
---

# Kyber Arbiter runbook

Operating the Arbiter: wiring hooks, granting trust, reading what it allowed and blocked, and
diagnosing a host. For what it is and why, see the [architecture](architecture.md).

## Hooks

The one-command install defaults to global scope: `kyber-weave arbiter install --target <t>`
ensures `~/.kyber-weave/kyber-weave.yml` (reusing the `docs init` scaffold), records the
installed target in `arbiter.global.targets`, sets `arbiter.enabled: true` non-destructively,
renders the target in the user scope through the existing Squad install pipeline, applies the
provider, stores the key in the OS credential store, verifies, and prints the target's trust
step. `--project` opts into a repository root instead, `--path` is valid only with it, and
`--global --project` exits `2` with `KW-ARB-INSTALL-001`. `--provider ""` means `none`. A
second run is an idempotent no-op. `squad install` / `squad update` render the same hooks
when the project's `arbiter.enabled` is true. `kyber-weave update` re-renders the same hooks after it swaps the
binaries. That refresh runs in the new release, in the finishing process the updater starts, so it renders the hook
source of the release being installed, not the templates of the release you updated from. A corrupt project registry
still refreshes the global hooks. A failed refresh does not fail the update: it prints `warning: arbiter hooks were
not refreshed: <cause>. The binaries are already updated; run kyber-weave update <version> to retry.` and exits 0,
where the cause is `the project registry could not be read: <message>` when the registry could not be read, `a program
component could not be loaded (<assembly>): <message>` for a failed assembly load, or otherwise the exception message.
A global hook resolves the project config first. When that project enables Arbiter, the user-level
hook's behaviour depends on the harness:

- **Claude** evaluates the dispatch under the project configuration unless a project hook covers it.
  The log lines, one per dispatch, are:
  - `Arbiter global scope: evaluating under the project configuration.` The decision and ledger are written
    to the project's `artifacts/arbiter/`.
  - `Arbiter global scope: deferred-to-project (project opts out: arbiter.enabled: false).` The project set
    `arbiter.enabled: false` explicitly. Nothing is written.
  - `Arbiter global scope: deferred-to-project (claimed by <owner>; project hooks that can fire: <sources>).`
    A project hook claimed the dispatch; `<owner>` is the claim's owner line and `<sources>` the project hook
    files that could have fired.
  - `Arbiter global scope: no tool use id to coordinate on; evaluating although project hooks may cover it: <sources>.`
    The dispatch carries no `tool_use_id`, so no claim can be made; the hook evaluates rather than leave the
    dispatch to a project hook that may never fire, and a project hook may evaluate it too.
  - `Arbiter: dispatch already claimed by the global hook; not evaluated twice.` This is the project-scope hook
    yielding to a `global` claim, so the dispatch is evaluated once.
- **Codex, Devin and Kilo** log
  `Arbiter global scope: deferred-to-project (<harness>: no per-dispatch probe; the project's own <harness> hooks decide).`
  Nothing checks yet that the project has a hook for them, so a project with none is not gated there and the worker
  gets no task prompt. `arbiter doctor` reports it as `ungated`.
- **Antigravity, OpenCode, Factory, Cursor, Pi, Command Code and Copilot** with no project hook of their own
  (no Arbiter entry in `.agents/hooks.json`, `.factory/hooks.json` or `.cursor/hooks.json`, no
  `.opencode/plugins/kyber-arbiter.ts`, `.pi/extensions/kyber-arbiter.ts` or
  `.commandcode/mods/kyber-arbiter.ts`, and for Copilot no `task` entry in `.github/hooks/kyber-arbiter.json`
  on the command line, or no `PreToolUse` entry in the calling agent's `.github/agents/<agent>.agent.md` in VS
  Code) log
  `Arbiter global scope: no project <harness> hook; inserting the task prompt without evaluation.`
  The worker gets its task prompt; the dispatch is still not gated. With a project hook they defer and log the
  `deferred-to-project` line above. A Copilot entry counts only when its command is exactly the line Kyber-Squad
  renders for the project, so a hand-edited command is treated as absent.

With no project config, the user-level config is used and the per-root ledger lives under
`~/.kyber-weave/arbiter/projects/<root-key>/`. The hook reads only its `arbiter:` section. When the file is
missing or that section does not load, the hook logs `KW-ARB-HOOK-001` with the path, evaluates no rule and
still inserts the task prompt.

**Claude's user-level block after updating.** A release with the Claude fix does not change the block on
its own: `kyber-weave update` refreshes only the harnesses listed in `arbiter.global.targets`, and a machine
that installed Claude before may not list it there. After updating, run the install once. Omitting `--provider` keeps the
`provider.kind` that `~/.kyber-weave/kyber-weave.yml` already holds and prints the provider in effect; pass
`--provider` only to change it. The install never touches the per-user override
`~/.config/kyber-weave/arbiter.yml`, which is where a machine's real provider, model and endpoint usually
live, so those stay as they are:

```bash
kyber-weave arbiter install --target claude --yes
```

This adds `claude` to `arbiter.global.targets`, rewrites the Claude hook block with `PreToolUse` and
`PostToolUse` names, migrates any lower-case legacy entry, and rewrites the global receipt. Later
`kyber-weave update` runs then refresh it too. Do not use `kyber-weave squad update --global` alone, which
re-renders the block but leaves the target list wrong, or `kyber-weave update` alone, which skips a
harness missing from the list.

Phase 1 wires Claude (per-agent frontmatter hooks), Copilot in VS Code (per-agent
`.agent.md` hooks), Copilot CLI (`.github/hooks/kyber-arbiter.json`), and OpenCode (the
plugin shim). Phase 2 adds Pi (the `.pi/extensions/kyber-arbiter.ts` shim), Codex (the
owned block in the shared `.codex/hooks.json`), and Cursor (owned entries in the shared
`.cursor/hooks.json`). Phase 3 adds Kilo (the `.kilo/plugin/kyber-arbiter.ts` shim),
Antigravity (the owned `kyber-arbiter` group in `.agents/hooks.json`), Factory (the owned
block in `.factory/hooks.json`, dropped while the user's hooks live in
`.factory/settings.json` — see failure behaviour below), and Devin (the owned block
in `.devin/hooks.v1.json`). Command Code joined after Phase 3: it is gated through the owned
mod `.commandcode/mods/kyber-arbiter.ts`, because the hooks in its `settings.json` match only
`shell`, `read`, `write` and `edit` and never see an `agent` dispatch. Warp and ZCode render
no hooks at project scope: they are
fallback-only — see the MCP fallback below. The hook binary is invoked as:

```bash
kyber-weave-arbiter hook --harness <claude|copilot-vscode|copilot-cli|opencode|pi|codex|cursor|kilo|antigravity|factory|devin|commandcode> [--caller <agent>]
```

Every target except `claude` and `copilot-vscode` is project-wide: it gates only dispatches
carrying the `KYBER-ARBITER: true` marker and carries no `--caller`. `codex`, `cursor`,
`factory`, `devin` and `antigravity` are owned entries spliced into a shared hook file;
`pi`, `kilo` and `commandcode` are whole owned files, `.pi/extensions/kyber-arbiter.ts`,
`.kilo/plugin/kyber-arbiter.ts` and `.commandcode/mods/kyber-arbiter.ts`.
It reads the harness event on stdin and writes only the harness's decision document on
stdout — logging goes to stderr. The exit code is 0.

`arbiter uninstall --target <t>` removes only Squad-owned arbiter files/blocks for that
target (owned plugin/extension files, owned hook blocks); it defaults to user/global scope
and removes the target from `arbiter.global.targets` in `~/.kyber-weave/kyber-weave.yml`.
Where the target is listed in `arbiter.disabled-targets`, the Arbiter is off for it. A listing
in the user configuration does not apply in a project that sets `arbiter.enabled: true`, and the two
guards also ignore it where the project configuration cannot be read. Which hooks stay to insert the
task prompt, and when, is in
[what is kept](architecture.md#uninstall-keeps-prompt-insertion). `arbiter install` for the
target turns it on again.
Use `--project` to uninstall from a repository scope instead. `--remove-key` deletes the
stored key and warns when another scope still shares the key; without it the key is untouched.

Global scope carries several block-bearing targets in one receipt, in any order: `cursor`,
`codex`, `factory`, `antigravity` and `devin` each record a block there, and a global install
merges the requested target into the receipt the earlier installs wrote instead of replacing
them, so `arbiter install --target cursor`, then `--target codex`, then `--target factory`
leaves three blocks in `~/.kyber-weave/squad/global/squad.receipt.json` and each command
exits `0`. Each block's recorded path is relative to that target's own global root, so
several targets legitimately record the same file name; the receipt tells them apart by
target, exactly as it separates its owned files. Every verb reads that recorded path back
rather than recomputing it from a format constant: `squad status --global` and `squad doctor`
list each block with its target label and report drift per owned entry; a repeat
`arbiter install` for any target runs the update path over every target the receipt owns and
rewrites each block it still finds intact; and `arbiter uninstall --target <t>` removes only
that target's block, leaves the others in place, and deletes the receipt only when it owns no
file and no block any more. See the
[Squad block identity](../kyber-squad/architecture.md#owned-blocks-in-shared-hook-files)
rules for why the target is part of a block's identity there.

The Kilo plugin shim resolves and verifies the repo root from its own plugin location
(walking up to the nearest `.kyber-weave/kyber-weave.yml`, fallback `.git`), binds that root
into both the spawn `cwd` and the envelope `cwd`, and blocks clearly when no root resolves —
never spawning with a possibly-wrong cwd.

## The Copilot conductor guard

When the Arbiter is enabled, the Copilot conductor's agent file runs `kyber-weave-arbiter guard` on `preToolUse` and `userPromptTransformed`. It denies the conductor's own project work and restates the workflow on every model-facing message, because VS Code requires the conductor to hold tools its workers need. See [ADR 0066](../adr/0066-the-copilot-conductor-holds-tools-a-hook-denies-it.md).

The guard permits the conductor's bookkeeping: delegation, its own todo list (`update_todo`), the docs tools, and `view` of its own references and skills (`~/.copilot/agents/conductor/`, `~/.copilot/skills/`, `.github/agents/conductor/`, `.github/skills/`), the run records under `~/.kyber-weave/runs/`, and, in the working directory or any other worktree git lists for the same repository (a run works in a worktree of its own), any `AGENTS.md`, any `.md` or `.json` file under a `plans`, `specs` or `todo` directory, and any file under a planning directory the Config Reg names, so a plan's `.tasks.yml` reads without a subagent. Writes and shell stay denied, except the exact run-start and `doctor --ensure` commands. Other harnesses render no such guard: their conductor's tool list grants reads and the todo tool directly.

A denial names the blocked tool. If the conductor genuinely needs a new Copilot tool, add it to `ConductorGuard`. The guard also refuses a `task` dispatch of a specialist that writes files while no run is live, as `KW-ARB-RUN-001` does; see [reading a run-start refusal](#reading-a-run-start-refusal). The guard is rendered only when the Arbiter is enabled at install. Once rendered it reads configuration for the planning directories, so setting `arbiter.enabled: false` later does not remove it until the agents are rendered again. `arbiter uninstall --target copilot` silences it at once: the guard says nothing while `arbiter.disabled-targets` lists Copilot. A listing in the user configuration, which a global uninstall writes, does not apply in a project that sets `arbiter.enabled: true` or whose configuration cannot be read.

## The architect shell guard

On Claude, the Arbiter denies an architect `Bash` or `PowerShell` call that falls outside the command set
`architect.md` documents (`KW-ARB-SHELL-001`). The check is `ArchitectShellGuard`, a stateless hook guard
beside `ReadGuard` and `ConductorGuard`; it is not a rule, so no decision or ledger event is written. The
hook is a `PreToolUse` entry with matcher `^(Bash|PowerShell)$` in the architect's agent file, at project
scope and at user scope. The user-scope copy is an exception to the rule that user-level agents carry no
per-agent hooks (the other is the Copilot conductor guard): a matcher in the user-level `settings.json`
would start the hook for every shell call of every agent on the machine. See
[ADR 0071](../adr/0071-the-arbiter-enforces-the-architect-shell-allowlist-on-claude.md).

**What it denies.** The command is split on unquoted `&&`, `||`, `;`, `|` and newline, and each part must
match a documented form. Anything else is denied before it runs, including:

- substitutions (`$(…)`, backticks, `$`), process substitution, subshells, braces, heredocs and background `&`;
- redirects other than `2>&1` and `2>/dev/null`, and environment-prefix assignments. `2>/dev/null` is allowed in Bash only; PowerShell allows `2>&1` alone;
- shell keywords such as loops and conditionals, and wrapper commands such as `bash`, `sh`, `eval`, `xargs`, `env` and `sudo`;
- git global options other than `--no-pager` and `-C` (for example `git -c`), and `git … --output`. Long-option abbreviations of denied git options (`--output`, `--ext-diff`, `--textconv`) are refused too;
- `find -exec`, `-ok` or `-delete`, and `tail -f`;
- `sort` with any flag that is not on its allowlist (so `sort -o` is denied), and `rg` with a denylisted flag such as `--pre`;
- `touch` on anything other than a `.md` or `.json` file under the plan, spec and todo directories. The guard allows at most one `cd` per call, on both tools, and checks each `touch` operand against both the
  directory the call started in and the directory after that `cd`. A relative operand must resolve under the plan,
  spec or todo folder in both readings. A `cd` out of the tree makes a later `touch` denied, and a blank working
  directory fails closed, so every `touch` is denied then. An operand with an unquoted `*`, `?` or `[` is refused. `touch` takes literal operands only, so a quoted glob is refused too. An absolute path is allowed only when it resolves inside the working tree's planning directories,
  and a `..` escape is denied.
- a structural pre-filter runs before any form is matched and refuses non-ASCII characters on both tools, control characters, a line feed inside quotes, an unquoted `#` comment, and any backslash in Bash outside single quotes; inside single quotes a Bash backslash is literal. A backslash is literal in PowerShell, and PowerShell path checks convert it to `/`. A Bash path operand for `touch` or `cd` that contains a backslash is refused. A trailing newline, blank lines and a `;` ending the last line are tolerated. A `;` that starts its own line is refused as an empty statement, and an empty segment between separators is still denied.
- `uniq` counts every word after `--` as an operand, so a second file after `--` is refused.

A command the guard cannot parse is denied, so a wrongly denied command costs one `STATUS: BLOCKED` round trip.

**Forms that look unusual but are allowed.** The Bash tool resets its directory on every call, so `cd <dir> &&`
runs a command in the worktree, and `git -C <dir>` does the same for git. `cd` counts only as the first segment or after `&&` (after `;` in PowerShell), at most one `cd` is allowed per call, and a `cd` to `~` is denied. The docs commands take a path operand
in place of `.`. `sort` accepts only the flags on its allowlist, and `rg` accepts any flag except the ones on its
denylist. `touch` operands resolve as described in the list above. `codegraph explore` takes exactly one query, and `doctor --ensure` takes no operand. `rg` refuses `--pre`, `--pre-glob`, `-z`, `--search-zip`, `--hostname-bin` and `--hyperlink-format`, and abbreviations of them; `--pretty` is allowed. `kyber-weave arbiter plan <plan file> -f json` is read-only
and is the architect's one way to read a task file's execution digest; it is on the architect's command list and in
the guard. `kyber-weave docs tasks <plan> --write` writes a plan's task file and is on the list too. The command list itself lives in `architect.md`, which the sync test binds to the guard.

**Reading a denial.** A denial names the command the architect tried. The architect is told to return
`STATUS: BLOCKED` with that command rather than work around it, so a denial is the list working. Find
the `KW-ARB-SHELL-001` line in the hook log. If the command is one the planner really needs, widen the list
(next section) rather than asking the architect to route around it.

**Widening the list.** Change three things together, in one change:

1. one row in the guard's `DocumentedForms` table, which is the set of documented forms the guard allows;
2. the architect command-set clause in `products/kyber-squad/agents/architect.md`, where every backticked span
   between `Your shell is limited to this command set:` and the first `before you edit it.` must match a
   `DocumentedForms` key;
3. the sync test `KyberWeave.Tests.Arbiter.ArchitectShellGuardSyncTests`, which binds those spans to the keys.

After changing `architect.md`, re-render with `kyber-weave squad update` (add `--global` for the
user-scope copy).

**Harness matrix.** The guard is enforced on Claude only, for the `Bash` and `PowerShell` tools at project and
user scope. Every other harness keeps the list as instruction only, and the architect keeps it by its own
discipline there: Copilot in VS Code (the terminal tool name in its payload is undocumented), Copilot CLI (its
hooks gate only `task`), Codex, Cursor, OpenCode, Kilo, Pi, Factory, Devin, Antigravity and Command Code (whose
mod gates the `agent` tool alone). Warp and ZCode have
no hooks. These are follow-ups. The guard is enforced at once, with no shadow mode and no setting of its own, like
`ReadGuard` and `ConductorGuard`. The only off switch is `arbiter.enabled: false` in the project configuration,
which turns the whole Arbiter off, and with it this guard.

**Confirming it fires.** After an architect run that used the shell, search the hook log for `KW-ARB-SHELL-001`.
A denied architect `ls -la | sed` call is the expected line: `sed` is not in the list, so the whole pipeline
is denied. If no such line appears, check that the architect's agent file carries the `PreToolUse` hook with
matcher `^(Bash|PowerShell)$`, and that the Claude workspace trust dialog has been accepted for the project.
The user-scope copy runs without that trust step while the architect sub-agent is active.

**Known residuals.** The path checks are textual, so a symlink, Bash `CDPATH`, or a PowerShell backslash on a POSIX
host can move the real target of a `touch`. The residual is an empty `.md` or `.json` file, and it is written only
where the guard would have allowed a planning-folder path. Tracked in [issue #605](https://github.com/dpalfery/kyber-weave/issues/605).

## Trust steps

A hook that never runs enforces nothing, and the audit cannot see dispatches no hook
observed — so grant trust at install time:

| Harness | Trust gate |
|---|---|
| Claude | Accept the workspace trust dialog for the project. `claude -p` sessions never count: headless runs execute no project sub-agent frontmatter hooks and stay unenforced. |
| Copilot in VS Code | Open the project as a trusted workspace and keep `chat.useHooks` enabled, or the hooks stay off. |
| Codex | Trust the project's `.codex/` layer, then review and trust the new hook through `/hooks`. Every `squad update` that changes the hook needs that review again, or the changed hook is skipped. |
| Pi | Trust the project so that `.pi/extensions/` loads. Until trust is granted the extension does not load and dispatches stay ungated. |
| Warp | No trust gate — there are no hooks to trust. Setup instead: Squad writes no MCP configuration for Warp, so register the `kw-arbiter` server — `kyber-weave-arbiter serve --repo-root <root>` — in Warp's own MCP configuration. Until it is registered only the advisory marker fallback enforces there. |
| ZCode | ZCode requires `hooks.enabled: true` in `~/.zcode/cli/config.json`. Squad never flips this setting; when absent or false, it is reported as `hooks-disabled-by-harness`. At project scope, ZCode ignores project hooks and uses the MCP fallback. |
| CommandCode | Accept the workspace trust prompt so `.commandcode/mods/` loads: a project's mods are trust-gated on first load, and until trust is granted the mod never loads and dispatches stay ungated. User-scope mods under `~/.commandcode/mods/` load without a prompt. A headless `cmd -p` run loads no project mod unless it passes `--dangerously-skip-permissions`. |
| Cursor, Copilot CLI, OpenCode | No documented trust gate. |

`arbiter install`, `squad install`, and `squad update` print the applicable step for the rendered targets.

## Failure behaviour: allow and log

**The Arbiter blocks only on a machine fact or a confident model answer that names a
violation** ([ADR 0072](../adr/0072-the-arbiter-blocks-only-on-machine-facts-and-confident-model-answers.md)).
When it cannot decide, the dispatch proceeds and the reason is logged, never a block:

| What happened | What the dispatch sees | Where it is recorded |
|---|---|---|
| A header, plan or report line the parser could not read | Allowed, unless the model confidently names a violation | The decision record: the rule's step-1 row and its answer |
| Provider `none` | Allowed | Step-1 rows read `not-evaluated` |
| Provider error, timeout, or a request over budget | Allowed | Provider status `error` or `over-budget`; the hook log carries `KW-ARB-HOOK-001` for an error |
| An answer below the rule's confidence floor | Allowed | The step-1 row reads `undecidable` beside the confidence it scored |
| An exception in the evaluator, the hook host, or the process | Allowed | The hook log (stderr) carries `KW-ARB-HOOK-001` with the message; the ledger event appended before evaluation stays |
| A usage error (`--harness` missing or unknown) | Exit 1, which Claude and Copilot treat as non-blocking | stderr |
| The project's `kyber-weave.yml` does not load | **A task dispatch is denied**; every other event is allowed | The deny names the file and the error, and the user sees it where the harness shows one; stderr carries `KW-ARB-HOOK-001` |

The last row is the one exception to allow and log. Without it the worker would start with only its
header lines. It covers broken YAML, a value the loader refuses (an invalid `arbiter:` key included)
and a file that cannot be read. Only a dispatch with a `TASK:` or `TECHNOLOGY:` header is denied. A
dispatch with neither goes through as written, without its role's skill list. Fix the file and
dispatch again.

Look for `KW-ARB-HOOK-001` in the hook output your harness keeps, and for `undecidable` and
`not-evaluated` rows in `artifacts/arbiter/decisions.jsonl`, to see what went unjudged.

A block is still an escalation envelope. On conductor triggers the conductor dispatches architect
with it and never retries the blocked dispatch unchanged. The exception is a refused planner dispatch
(`KW-ARB-PLANNER-001` answered `malformed`): the conductor re-issues that planner dispatch as planning
work instead of sending it to architect.

Timeouts are bounded by `provider.timeout-ms` plus the harness budget. The hook timeout is rendered
as `ceil(timeout-ms / 1000) + 2` seconds from the repository's configuration, and never below 30
seconds. The floor is what a burst needs: a hook also starts a process, reads a plan and the git facts,
and appends to the project ledger, and a fan-out of review lenses runs twelve to twenty at once on a
machine that is already building. The shipped 3-second budget used to render 5 seconds, and a live run
logged 55 hook timeouts, almost all in same-second bursts. A user override that
raises `timeout-ms` without re-rendering the hooks makes the hook log, and `arbiter doctor` report,
`KW-ARB-CONFIG-016`. A hook the harness kills mid-evaluation still leaves its ledger event, which
`audit` reports as a decision-less entry, and the dispatch proceeds as the harness treats a killed hook.

The project ledger's lock is held for the append alone, so a burst of hooks queues for milliseconds per
row. A killed return hook used to leave its dispatch in flight with no way to close it, and
`KW-ARB-READY-001` then answered `overlaps-in-flight` for every later attempt at that task. The
harness's stop event now closes that one dispatch with a post row marked `recovered`, and a report that
arrives after the stop still pairs with the same dispatch, so the row never steals a real return; see
[Recovered returns](architecture.md#recovered-returns). If the same agent has several dispatches still
open, the hook logs how many matched and closes none, because it cannot tell which one ended.

If a hook still times out, check the machine first: the hook log says which phase was killed and the
decision log says whether that dispatch's return was recorded. Do not raise the harness timeout by hand
in the hook file; re-render it with `kyber-weave squad update` or `kyber-weave arbiter install` so the
recorded block and the config agree.

Pre-dispatch denies block on every target. Post-dispatch limits differ by harness: some
targets deliver outcomes only as context, and Antigravity and Devin deliver none. The
[harness notes](architecture.md#harness-facts) state each limit, and the
[degradation taxonomy](../kyber-squad/requirements.md#degradation-taxonomy) lists the records.
Antigravity cannot observe returns, so `READY-001`'s completion check answers
`returns-unobservable` there, which allows and is logged; the in-flight overlap
check finds nothing there, since no dispatch ever closes.
Devin's dispatch target and prompt are read from `tool_input.profile` and
`tool_input.prompt`. The vendor documents only that the tool "takes a profile", so those
argument names rest on the undocumented fact F12. A `run_subagent` dispatch missing either
is logged as unmarked, and `audit` reports it as `KW-ARB-AUDIT-002`, including when the
target is absent: a Squad dispatch whose profile the harness did not send is still flagged.
If Devin renames the arguments, every dispatch goes unmarked until the adapter is updated.
`arbiter doctor` prints one informational line for each of copilot-cli, codex and cursor.

## The MCP fallback (Warp and project-scope ZCode)

Warp documents no hooks, and project-level hooks are not executed in ZCode's current version, so
the marker fallback is advisory there and the MCP fallback is the enforcement surface. Squad
writes no MCP configuration for them, so declare the server yourself in the harness's own MCP
configuration under the key `kw-arbiter`, launched as:

```bash
kyber-weave-arbiter serve --repo-root <root>
```

The key and the executable are separate contracts: `kw-arbiter` is the value of
`McpServerNames.Arbiter`, so it is the same spelling every renderer grants, while the argv above
is unchanged.

`serve` exposes five tools. `arbiter_evaluate_agent_dispatch_or_return(trigger, facts)` evaluates
one event
exactly as the hook would — same facts, rules, ledger append and decision record — and
returns the same allow, envelope or review note; the caller asserts the routing facts and
the log records `caller-source: asserted`, so this path is advisory.
`arbiter_list_effective_rules_by_trigger(trigger?)` lists the rule catalogue,
`arbiter_check_configuration_and_key_readiness()` reports the
root, rule-set hash, rule count and provider state, never the key, and
`arbiter_select_relevant_document_sections` and `arbiter_classify_bot_review_comment` answer the
section and bot-comment triage (see [phase 3 facts](architecture.md#phase-3-facts-review-shortcuts-stores-and-comments)).
The evaluate and classify tools write decision records; the other three only read. Every
response leads with a provenance line naming the root it answered from; the root is
resolved from `--repo-root`, then `KYBER_WEAVE_REPO_ROOT`, then the working directory. The
conductor calls `arbiter_evaluate_agent_dispatch_or_return` before each dispatch and after each
return, and
code-reviewer calls it once before the lens fan-out and once before the refutation
fan-out. On Squad-rendered fallback targets the tools are granted through the
`decision.query` capability, allowed only for the `orchestrator` and `reviewer` profiles —
the conductor and code-reviewer.

## Reading a run-start refusal

`KW-ARB-RUN-001` stops an orchestrator (`conductor` or `bug-crusher`) handing a specialist that writes
project files (capability profile `worker`, `documentation`, `root-fixer` or `root-fixer-copilot`, or a planner:
`architect`, `architect-copilot`, `architect-devin`, `product-planning` or
`product-planning-devin`) any work while no run is live for the repository. Without it, a conductor that skipped
run start sent every developer to edit the canonical checkout on the default branch, and a conductor that
planned first left the plan and its task file untracked there. `NEXT` names the fix: run
`kyber-weave run start --harness <harness> --type <type> --slug <slug>`, or dispatch `devops` with
`RUN-START: true` and that command, then send the dispatch again.

A run is live when a record under `~/.kyber-weave/runs/` names this repository's common git directory and
its recorded worktree still has the run's branch checked out. `run start` writes that record. The check
reads only those facts:

- Read-only and `devops` dispatches are never refused, nor is the run-start dispatch itself.
- A caller that is not a Squad orchestrator is never refused: a developer agent a person invokes directly
  has no `delegates-to` list.
- When git cannot name the repository or the records cannot be read, the dispatch is allowed and the
  answer is `undecidable`.
- A run left live by an earlier session also counts, because nothing on disk ties a run to a harness
  session. A record written before `run start` recorded its worktree is skipped.

On Copilot CLI the payload names no caller for the root agent, so the conductor guard below makes the same
check on the conductor's own `task` calls, and logs instead of denying when it cannot read the evidence.

## Reading a canonical-checkout refusal

A subagent starts in the repository's canonical checkout (its main worktree) and is told the run's worktree
in prose, so it can write to, or run a command in, the wrong one. `KW-ARB-CHECKOUT-001` catches that on machine
facts, in two places:

- **Before the write or command, where the harness hooks it.** `kyber-weave-arbiter worker-guard` runs on every
  Copilot CLI tool call (the user-level `~/.copilot/hooks/kyber-arbiter.json` only, because the CLI runs the project
  file too and a call would count twice) and every Claude tool call (the user-level settings block). It checks
  Copilot CLI's `edit`, `create`, `bash` and `powershell` and Claude's `Edit`, `Write`, `MultiEdit`,
  `NotebookEdit` and `Bash`. It denies a Squad subagent's write into the canonical checkout while a live run of
  that repository works in a worktree of its own, and the reason names the same path in the run worktree. It also
  denies a shell command that would run there: the call's working directory is inside the canonical checkout, or
  one of its `cd`, `pushd` or `git -C` steps moves into it, wherever in the command that step sits, and the reason
  names the canonical checkout and the run worktree and tells the agent to start the command with
  `cd <run worktree> && `, so every step runs in the worktree. A working directory inside the canonical
  checkout does not count when no step of the command runs there: a `cd` or `pushd` into a directory moves the
  shell before every later step, and a `git` step that names its own directory with `-C` runs there, so the guard
  judges those directories instead. The walk follows the shell: a `cd` inside `( … )` ends at the closing `)`, so
  a later step still runs in the outer directory; a pipeline stage starts in the directory the pipeline did, so a
  `cd` in an earlier stage does not carry; and a step after `||` may run in the directory the previous step
  started in, because the left side may have failed. A `cd` or `pushd` it cannot place (a bare `pushd`, `cd -`, or
  a variable such as `$WT`) and any other step do run in the working directory, so it is judged on that. A root
  agent (a person's own session) is never checked, and a project that sets `arbiter.enabled: false` is never
  refused. The guard reads only the run records and the checkout's git files, starts no process, and allows
  anything it cannot read. A read through a grep tool carries no command, so this check never refuses one; a read
  through a view or read tool is judged only by [the secret rule](#reading-a-secret-refusal). A write a
  command makes to a path it does not name is left to the return check below.
- **On the return, everywhere returns are observed.** Before a dispatch to a specialist that writes files,
  the hook snapshots the canonical checkout; on the return it diffs it. Paths that changed are listed in the
  escalation's evidence, and `NEXT` asks for the same specialist to move them into the run worktree and
  restore them in the canonical checkout. Only paths still dirty there count, so the clean-up dispatch
  passes, and `.agent_scratchpad/` never counts. A person editing the canonical checkout during the dispatch
  is counted too, because git cannot tell who wrote a file. On Copilot CLI a root conductor names no caller,
  so its dispatch to a developer returns as `investigate.returned`, which the rule also covers.

A run that branched in place works in the canonical checkout, so neither check applies to it.

## Reading a secret refusal

`KW-ARB-SECRET-001` stops a subagent's call that would put a secret into the transcript, which the model provider
receives. It runs in the same worker-guard hook as the two rules above, on every Copilot CLI, Claude and
Factory tool call from a Squad subagent, for every capability profile; a root agent is never checked, and `arbiter.enabled: false`
turns it off with the rest of the Arbiter. It reads no file and starts no process: the call's own text decides it,
and a command whose text it cannot read is refused rather than allowed. It refuses three things:

- **Reading a secret file.** A shell command reads one with `cat`, `head`, `tail`, `less`, `more`, `type`,
  `Get-Content`, `gc`, `bat`, `xxd`, `strings` or `base64`, by copying it with `cp` or `scp`, with `grep`, `rg`,
  `egrep`, `fgrep`, `awk`, `sed`, `sort`, `uniq`, `od`, `hexdump`, `nl`, `jq`, `yq`, `openssl`, `diff`, `cut` or
  `tr`, with `dd if=`, with PowerShell's `Select-String -Path`, by opening it from a one-line script, or with a
  single `<` redirect (not a `<<` heredoc); the harness's own read tool (`view` on Copilot CLI, `Read` on Claude)
  counts too. A secret file is one whose name holds `password`, `passwd`, `secret`, `credential`, `token`,
  `apikey`, `api-key` or `api_key` when it has no extension or a configuration or data extension (`.txt`, `.json`,
  `.yaml`, `.yml`, `.xml`, `.ini`, `.conf`, `.cfg`, `.config`, `.properties`, `.toml`, `.env`, `.secret`, `.pass`),
  so a source or documentation file such as `TokenService.cs` or `secret-handling.md` is not refused for its name;
  a `.env` file other than `.env.example`, `.env.sample` and `.env.template`; a file under
  `~/.microsoft/usersecrets/`, `~/.ssh/` (except a `.pub` key, `known_hosts` and `config`),
  `~/.aws/credentials`, `~/.azure/`, `~/.docker/config.json` or `~/.kube/config`, or one named
  `~/.netrc`, `~/.git-credentials`, `~/.npmrc` or `~/.pypirc`; and any `*.pem`, `*.key`, `*.pfx` or `*.p12`.
  Listing a directory or testing whether a file exists is allowed.
  `grep` and `rg` are read by their options, so the pattern is never taken for a file: in `grep -A 3 token f` and
  `rg -g '*.yml' token`, `token` is the pattern, and a quoted multi-word pattern is one pattern. A file named by
  `-f`, `--file`, `--exclude-from`, `--include-from` or `--ignore-file` is judged as a file, and `-e` or `--regexp`
  makes the next free word a file. A heredoc body is read as a script, not as shell lines, only when a known script
  interpreter (`python`, `python3`, `py`, `node`, `ruby`, `perl`) opens it; `open(...)` and `Path(...)` in it are
  judged by every quoted literal and assigned value in their argument, so a path held in an identifier is judged by
  what it was assigned, and a literal secret path is refused. A heredoc to any other program stays shell lines.
- **Printing a secret from a store.** `dotnet user-secrets list`; `docker inspect` unless its `--format`/`-f`
  template names no environment value; `env` or `printenv` with nothing to print, or `printenv` of a secret-named
  variable; `echo`, `printf`, `Write-Output` or `Write-Host` of one; `Get-ChildItem env:`, `gci env:` or
  `dir env:`; `security find-generic-password` or `find-internet-password` with `-w` or `-g`; `gh auth token`;
  `az account get-access-token`; `kubectl get secret … -o yaml|json|jsonpath`; `cat /proc/*/environ`; and a Python
  or Node one-liner that prints `os.environ` or `process.env`.
- **Putting a literal secret on the command line.** A `NAME=value` (or `-e`/`--env` `NAME=value`) whose name says
  it holds a secret and whose value is a literal rather than a reference; a `Password=` or `Pwd=` literal in a
  connection string; `sqlcmd -P <literal>`; `mysql -p<literal>` or `--password=<literal>`;
  `curl -u user:<literal>`; or `Authorization: Bearer <literal>`.

The rule matches the whole command text, quotes and nested shell strings included, so `bash -c "cat …"`,
`sh -c "…"` and `pwsh -Command "…"` escape nothing. A value passed by reference, as in
`docker exec c sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" sqlcmd …'`, is allowed, because the value never enters the
transcript. The denial names the rule and the case, and tells the agent to let the tool read its own configuration
or to pass the value by reference; a task that truly needs a secret ends `BLOCKED` with an `Open item:` line.

## Reading a budget stop

`KW-ARB-BUDGET-001` ends a developer or `docs-dev` dispatch that thrashes. The budget measures one turn of
work, not the time since the agent was first dispatched. The worker guard counts each subagent's tool calls
and minutes from the first call of its current turn, keyed by the harness's subagent id, in append-only
files under `~/.kyber-weave/arbiter/budgets/` (swept after two days). A harness may resume the same subagent
for a rework under the same id. On Copilot CLI the user-level hook file runs the guard on `subagentStop`,
which ends the turn and closes its window, so the time the agent then sits idle is not counted and a rework
sent to it later starts a fresh window with its first call. Elsewhere, and on a Copilot hook file rendered
before that entry existed, a window ends when the subagent has been idle longer than the budget's
minutes, or for a minute after it was stopped; the resumed dispatch starts a fresh one. Past `arbiter.dispatch-budget`
(default 15 minutes or 150 tool calls) it denies every further call and tells the worker to return
`STATUS: BUDGET_EXCEEDED` with what is done and what is not. A review council seat (`review-lens` or
`review-triage`, the `review-seat` profile) has its own `arbiter.seat-budget` (default 3 minutes or 30 tool
calls, 2 minutes for one call): past it every read is denied with the instruction to return the findings it has
and a `Budget reached, not examined: …` line, and the write of its seat file is still allowed. Reviewers,
planners and `devops` are not budgeted, because a full test run or a CI wait is long by design.

A single hung call is caught sooner. The guard sees only the start of each call, so when the gap since the
dispatch's previous call is past `dispatch-budget.call-minutes` (default 5; the gap includes the model's own
time after that call) and that previous call started a process, it denies the next call once: the worker is
told to stop the hung process, record `NOT VERIFIED: <command> — timed out` and move on. A wait on a shell
that is still running counts as the call that started it, because that wait is where a hung process shows up.
A file read starts no process and cannot hang, so a gap after one is never judged this way. The denied call is
counted, so the retry that follows is allowed. A gap longer than the budget's minutes starts a fresh window
instead, as above.

The conductor treats the return as a failed attempt, never sends the same packet back to the same worker on
the same model, and sends the rework one model up or to `architect` (the `delivery-execution` skill). The
ladder rule reads `STATUS: BUDGET_EXCEEDED` as `fail`, so under `model-targeting.mode: enforce` the rework
dispatch climbs one rung, but only where the harness takes a per-dispatch model (Claude); elsewhere the
conductor's prose carries the escalation.

Copilot CLI, Claude and Factory run the worker guard: they are the harnesses whose user-level hooks see a
subagent's own tool calls. A Copilot CLI hook file written with the Arbiter off does not carry it and
[only inserts task prompts](architecture.md#a-global-copilot-install-with-the-arbiter-off) while the user
configuration leaves the Arbiter off. `kyber-weave update` adds
the guard once the Arbiter is enabled and `copilot` is in `arbiter.global.targets`, and never removes it. Claude and Copilot name the subagent in the payload. Factory does not, so the guard
joins three events in a small session ledger under `~/.kyber-weave/arbiter/sessions/` (swept after two days):
the root's `Task` dispatch names the type it started, the child's `SessionStart` names the parent through
`calling_session_id`, and the dispatch's `PostToolUse` text names the child session and its type, which also
corrects a guess taken when two dispatches were in flight. The child's entry is removed at `SessionEnd`. A
child whose type is still unknown after three seconds is guarded by `KW-ARB-SECRET-001` and
`KW-ARB-CHECKOUT-001` only; the profile-specific rules are skipped and one log line says so. Every other
harness hooks only the dispatch and its return.

## Reading a planner refusal

A planner refusal is the Arbiter stopping a dispatch to a planner, such as `architect`,
because its decision model was confident the dispatch asks for something other than planning
work. The envelope's `ANSWER` line names the cause, `CALLER` shows the caller the Arbiter
resolved, and `NEXT` says what to do. The conductor re-issues the planner dispatch with the
correction; it does not send the refused dispatch to `architect`. Rule `KW-ARB-PLANNER-001`
gives two answers:

- **`recognised`** is the pass answer. Step 0 gives it for an exact marker (`INTAKE:`,
  `FINDINGS:`, the `STATUS: ARBITER_ESCALATION` envelope, a `FEATURE:` and `PHASE:` pair, or
  `FINALIZE` with a `PLAN_FILE:`) with a `PLAN_FILE:` under the plan, spec or todo directories
  or none at all; the model gives it for anything else that is planning work.
- **`malformed`** (step 1 only): the model was confident the dispatch asks the planner for
  work that is not planning, such as writing code. Re-issue the dispatch as planning work with
  a recognised marker.

A `PLAN_FILE:` that is absolute, has a space, or sits outside the planning directories is no
longer a refusal by itself. Where the planner actually writes is checked on its return by
`KW-ARB-PLANNER-DIFF-001` against git.

`REPEAT` counts earlier refusals from the same session when the dispatch has no
`PLAN_FILE:`, because there is no plan to key on. A refusal that is the first in its session
reads `REPEAT: 1`, whatever other sessions have done. On a harness that sends no session
id, such as Copilot, these refusals always read `REPEAT: 1`. A `REPEAT` of 2 or more means the same
kind of refusal came back in this session, so fix the cause rather than resending the
dispatch unchanged.

## Setup, doctor, audit

The one-command install replaces the old multi-step sequence. The key is never shown and
never stored in a file:

```bash
kyber-weave arbiter install --target kilo --provider "" --arbiter-key "<key>"  # default global scope: config, hooks, provider, key, verify, trust step
kyber-weave arbiter install --project --path . --target kilo --provider "" --key-stdin  # repo-scope opt-in; --path valid only with --project
kyber-weave arbiter uninstall --target kilo  # default global scope: removes only Squad-owned files/blocks; add --project for repo scope, which keeps Kilo's prompt insertion if the repo has a config and Squad's receipt owns the plugin; --remove-key to delete stored key
kyber-weave arbiter setup    # choose provider (none, TypeSafe cloud, local Ollama); stores the key in the OS credential store
kyber-weave arbiter status   # provider, model, endpoint origin, whether a key resolves — never the value; reports by scope
kyber-weave arbiter doctor   # warns on switched-off model rules, untuned models, missing keys, un-ignored log dirs, missing binaries, and missing or stale model targets files (KW-ARB-MODEL-001); notes post-dispatch advisory limitations
```

`--target` is required and validated against the Squad target roster; `--provider ""` means
`none`; the install and uninstall commands default to user/global scope and `--project` is the opt-in for a
repository install. `--path` is valid only with `--project`, and `--global --project` exits
`2` with `KW-ARB-INSTALL-001`. `--dry-run` plans and prints the target's physical files without
writing anything at either scope. A bare install inside a repository that already has a project install prints a migration notice: `Installed at user scope; use --project to manage this repository's install.` A second install is an idempotent no-op. `--arbiter-key` is
visible in argv and shell history (a one-line warning says so); `--key-stdin` and
`TYPESAFE_API_KEY` stay the safer paths. A keyed provider with no resolving key surfaces
`KW-ARB-KEY-001`.

**Install and uninstall key origin.** Install and uninstall work against the
effective provider: the host configuration with the per-user
`~/.config/kyber-weave/arbiter.yml` override applied. The endpoint — and therefore the
origin the key is looked up under — comes from that merged provider, so a machine whose
override names `https://openrouter.ai/api/v1` reads the OpenRouter credential, not the
TypeSafe one. Uninstall resolves no key: `--remove-key` deletes the credential-store
entry for the effective origin directly. Whether a key is demanded still follows the requested or existing provider
kind, not the override's. `uninstall --remove-key` deletes the key for the effective
origin and still warns when another scope shares it. A malformed override fails closed on
both commands: install stops with an error naming the override file, and `--remove-key` prints the error and
deletes nothing. The install only reads the override, never writes it, so a machine's
real provider, model and endpoint stay as they are.

**Environment key and stored key together.** For a remote endpoint, `TYPESAFE_API_KEY` wins over
a stored key, also for an endpoint your own `arbiter.yml` names. A machine that points at OpenRouter
with an OpenRouter key in the credential store must not also export a TypeSafe key in that variable:
the hook would send the TypeSafe key to OpenRouter, and the call would fail. Unset the
variable, or put the OpenRouter key in it.

**When no key is sent.** A loopback endpoint needs no key and is sent none, and no key, environment
or stored, is sent over plain HTTP. `setup` refuses a non-loopback `http` endpoint, and `install`
refuses one that the run or your override would ask a model at, with `KW-ARB-CONFIG-010` before
they prompt for or write anything.

Exit `2` for client-input errors, `1` for operational failures, `0` for
success or no-op.

`arbiter doctor` and `arbiter status` print one line per installed harness that says what gates its dispatches
in this project. A harness is installed when it is in `arbiter.global.targets`, owns an Arbiter hook in the
global Squad receipt, or has a project deployment. The lines are:

| Line | Meaning | Fix shown |
|---|---|---|
| `gated by project hooks` (Claude: with the project sources named) | A project hook file gates the harness's dispatches | none |
| `gated by the global hook under this project's configuration` | Claude: the user-level hook is installed and evaluates the project's dispatches; when project hook sources exist they are listed as gating when they fire | none |
| `gated by the global hook under your user configuration` | The project has no Arbiter config, so the user-level config applies | none |
| `opted out (arbiter.enabled: false)` | The project sets `arbiter.enabled: false` | none |
| `fallback-only: no hook; the Arbiter MCP server is its only gate` | Warp and ZCode have no hook to install | none |
| `ungated` | Nothing gates the harness here | `kyber-weave arbiter install --project --target <token>`; Claude: `kyber-weave arbiter install --target claude` |

Two diagnostics accompany them. `KW-ARB-PROJECT-001` (warning) is raised once per ungated harness while the
project enables Arbiter. `KW-ARB-GLOBAL-001` (warning) is raised when the global Squad receipt owns a hook block,
or a harness's own shim hook file, for a harness missing from `arbiter.global.targets`: `kyber-weave update` would
never refresh it. A Copilot hook file written with the Arbiter off does not count while the user
configuration leaves the Arbiter off. The hint for `KW-ARB-GLOBAL-001` is `kyber-weave arbiter install --target <token>`.

A line also names a user configuration that does not load, when the harness's global hook is listed or owned and
the project leaves the Arbiter unset. For a Copilot project deployment with no dispatch hook of its own, a line
says when the user-level hook inserts the prompt. Doctor no longer prints
`Project hooks: installed.`, and status no longer prints `project overrides global`.

Read-only inspection:

```bash
kyber-weave arbiter validate [path]  # arbiter: section, user override, and shipped rules
kyber-weave arbiter rules [--trigger <t>]
kyber-weave arbiter plan <file>      # what the parser understood, with KW-ARB-PARSE-00x; the file is a plan or a spec's tasks.md; also reports the execution digest for a plan with parsed tasks that drops no dependency token (KW-ARB-PARSE-001) (-f json: metrics.execution-digest)
kyber-weave arbiter eval --trigger <t> --event <file> [--provider none]  # offline dry run; writes nothing
kyber-weave arbiter audit [--plan <file>] [--session <id>] [--since <ISO-8601>]
kyber-weave arbiter tune [path] [--rule <id>] [--thresholds 0.5,0.6,0.7] [--json]  # read-only score report; see below
```

`audit` reports decision-less events, unmarked dispatches to Squad agents, unpaired
pre/post events, and implementation packets whose body names a planning path
(`KW-ARB-AUDIT-001`…`-004`), and lists attestations for information. code-reviewer runs
`audit --plan <PLAN_FILE>` at the end of a run and cites the result.

## Overriding a shipped rule in a folder

The 36 shipped rules live in three role files (`conductor` 21, `architect` 2, `reviewer` 13).
A host's own copy of a role or technology folder sits under
`<docs-root>/standards/<name>/<name>.arbiter-rules.yml`, and its declarations apply over the
shipped ones before `arbiter.rules`. A technology folder's rule judges only an event whose task names
that technology or a technology that builds on it; an event that names no task technology, such as a
task-less dispatch, is judged by the role folders and `arbiter.rules` alone. A technology folder's
restatement of an id a role folder or another technology already declares is an override for its own
technology and the technologies that build on it; the earlier rule stays in force for the others. A
read-only dispatch's
command allow-list follows the technology named on its dispatch and the technologies it builds on:
the worker guard reads the dispatch's `technology` header from its ledger pre event, and falls back to
every declared list when the dispatch names none, names a technology the host does not declare, or
cannot be identified. To get the folder to edit, install it:

```bash
kyber-weave docs init . --standards conductor
```

**Replace one rule in the folder.** A folder declaration with a shipped id replaces the whole
rule, keeping its position in the set, so the entry restates the rule. To turn
`KW-ARB-ROSTER-001` down to log only, write the rule as it ships with `enabled: false`:

```yaml
# docs/standards/conductor/conductor.arbiter-rules.yml
rules:
  - id: KW-ARB-ROSTER-001
    enabled: false
    trigger: [delegate, investigate]
    question: Is the target in the caller's delegates-to?
    answers: [listed, no-roster, not-listed]
    decide:
      - when: { fact: delegation.target, in: roster.caller.delegates-to }
        answer: listed
      - when: { fact: roster.caller.delegates-to, count: 0 }
        answer: no-roster
      - when: { fact: caller, exists: true }
        answer: not-listed
    effects: { listed: allow, no-roster: allow, not-listed: escalate }
```

`id` and `enabled: false` on their own are not enough: a rule with no trigger, question and
answers is not a rule, and `arbiter validate` refuses the file as `KW-ARB-CONFIG-017`. To adjust
effects instead, restate the rule the same way with the `effects` you want. Keep the trigger,
question and answers as the rule ships: changing them puts a different question under a shipped
id, and the informational finding is the only warning that you did.

**Turn one rule down without restating it.** `arbiter.rules` in
`.kyber-weave/kyber-weave.yml` tunes the loaded rule in place, so it needs only the fields that
change:

```yaml
arbiter:
  rules:
    - id: KW-ARB-ROSTER-001
      enabled: false
```

`arbiter.rules` is applied after every folder, so it wins over a folder declaration of the same
rule. The two model rules are the exception: their shadow state belongs to
`arbiter.model-targeting.mode`. In `arbiter.rules`, `shadow` on either is refused as
`KW-ARB-CONFIG-014`; in a folder file the mode overwrites it, and a folder restatement of a model
rule is refused anyway because its `retarget` effects are reserved to shipped rules (`-015`).

**Check the result.** Either route is reported and takes effect; no rule is locked, including the
six that guard the tree and the run order. Run:

```bash
kyber-weave arbiter validate .
```

A folder declaration of a shipped id is listed as `KW-ARB-CONFIG-020` at informational severity,
saying which file replaces or disables which rule; `--no-info` hides it. A host that installs a
role folder verbatim gets one such finding per rule, because the copied template declares every
shipped id — that is expected, not a fault.

A file that cannot be read or parsed, or that names a trigger the Arbiter does not have,
is `KW-ARB-CONFIG-017` naming the file and the rule, and the shipped rules for that folder stay
in force. A rule that reads a fact its trigger does not supply is `KW-ARB-CONFIG-002`, and a
folder entry with a reserved id, a rule-level `for-each` or an effect only a shipped rule may use
is `-005` or `-015`; those are errors too, and skip the file the same way. `KW-ARB-CONFIG-018`
reports a `builds-on` parent with no standard, `-019` a
`builds-on` cycle, `-021` one file declaring an id twice (the last wins), and `-022` a key the
file shape does not have (the key is ignored). `arbiter validate` exits non-zero on an error; a
run itself still loads, with the shipped rules for that folder.

## Tuning thresholds (`arbiter tune`)

`arbiter tune` reads `decisions.jsonl` and `ledger.jsonl` from the Arbiter directory and writes
nothing. It scores the step-1 answers so a threshold can be chosen from evidence rather than from
the shipped defaults. Each step-1 rule gets:

- the count of scored answers, split into shadow and enforced;
- a confidence histogram in tenths (`confidence (tenths)`);
- for each candidate threshold, how many answers would change side (`threshold 0.70: 3 flip(s)`);
- one line per scored answer, with its decision id, score and the `RESULT:` the worker reported.

`--rule <id>` limits the report to one rule. `--thresholds` takes values between 0 and 1 and
defaults to `0.5,0.6,0.7,0.8,0.9`. `--json` writes the same figures as JSON. A log with no scored
answers prints `no scored answers.`. A log with a malformed line exits `1` and reads nothing
partial, so repair or remove the line and run again.

Two limits, both known:

- The report pairs a decision with the `RESULT:` line only. The `TASK_GATE:` outcome is not paired
  yet; that pairing is not wired.
- A `delegate.model` row shows the profile, the token and `delivered`. Read them as described in
  [Switching model targeting to enforce](#switching-model-targeting-to-enforce).
- Shadow and enforced answers are counted apart, but a threshold's flip count is computed from the
  scores alone, so a shadow answer that would flip is counted the same way as an enforced one.

### Reading shadow entries

A rule in shadow is evaluated and logged in full. Its entry in `decisions.jsonl` carries
`"shadow": true` and `would-effect`, the effect it would have contributed if it were enforced. The
outcome it produced for the dispatch is the family's neutral effect (`keep`, `spawn` or `allow`), so
a shadow entry never blocked or changed anything. Read it as "this rule would have said X". When
`would-effect` names `escalate`, `skip`, `verify`, `retarget`, `answer`, `drop` or `duplicate`, the
rule's answer is the evidence to weigh before turning it on with `shadow: false`.

An entry whose evidence reads `suppressed: primary <outcome>` is a secondary judgement that was not
delivered because the primary dispatch was not `allow`. It is recorded so you can see what the
judgement would have said.

### `KW-ARB-MODEL-001`: model targets file missing or stale

`kyber-weave arbiter doctor` raises `KW-ARB-MODEL-001` (warning) when model targeting is not `off`,
a hooked global target is installed, and its `model-targets.<harness>.json` file is missing,
unreadable, or not the table the last Squad update wrote. The doctor compares the table's bytes with
the digest the deployment recorded for it, so a table an update left untouched because its content
did not change is current. The remedy is the one the message names:

```bash
kyber-weave squad update
```

The update rewrites the table only when the render changes it, which is why the check reads the
recorded digest rather than the file's write time. A stale table changes what a retarget is
pointed at, so refresh it after changing a preset. A project-scope target is not checked by this
diagnostic.

## Switching model targeting to enforce

`arbiter.model-targeting.mode` has three values. The default is `shadow`.

| Mode | What happens |
|---|---|
| `off` | Both model rules are disabled. No `model` block is written. |
| `shadow` | The rules run and each `delegate.model` decision records a `model` block with `reason: shadow`. Nothing is delivered. |
| `enforce` | A retarget is written onto the dispatch, unless a reason above holds. |

To move from shadow to enforce:

1. Run `kyber-weave arbiter tune` and check the rows that carry a model block. Each shows the profile
   the Arbiter chose, its token, and whether it was delivered.
2. Confirm the table exists for the harness: `kyber-weave arbiter doctor` must not raise
   `KW-ARB-MODEL-001`.
3. Set `arbiter.model-targeting.mode: enforce` in the configuration. This is the only switch for the
   two model rules: a per-rule `shadow` override on either in `arbiter.rules` fails
   `KW-ARB-CONFIG-014`, and a folder file cannot set it either.
4. Run `kyber-weave arbiter doctor` and `kyber-weave arbiter validate` to check the configuration.

### Reading the `tune` profile column

Each `delegate.model` row reads like this:

```text
decision <id> score 0.82 profile general token claude-sonnet-5-5 delivered true RESULT: pass
```

- `profile` is the semantic profile the target chose (`fast`, `general`, `deep-planning` and so on).
- `token` is the model token the table names for that profile, or `none` when the profile has no token.
- `delivered` is `true` when the Claude adapter wrote the model field and no reason blocked the write. It is
  not proof the model ran. In `shadow`, `delivered` is always `false`.
- `RESULT:` is the worker's own report, paired from the ledger.

A row appears only for a scored answer that carries a model block. The text report does not print the
`reason`; the `--json` report does not carry it either. To see why a dispatch was kept, read its
`model.reason` in `decisions.jsonl`.

### What `delivered: true` does and does not mean

`delivered: true` means the Arbiter wrote the model field onto the Claude `Agent` dispatch, and the decision
records it only after that write held. It does not mean the model ran. Two settings can override it after the write:

- An installed mod's `agent.spawn` hook can replace the model.
- The `CLAUDE_CODE_SUBAGENT_MODEL_FORCE` environment variable forces a model on every sub-agent.

Check the dispatch's own transcript if you need to know which model ran.

### When a retarget is not written

- A token that is neither an accepted alias nor a full Claude id of an accepted family is not written. The
  decision records `delivered: false` with `model.reason: token-not-accepted`, and the dispatch runs as it
  would with no model block.
- A write that throws is recorded as `delivered: false` with `model.reason: model-write-failed`. The hook log
  has a line beginning `model-write-failed`. The dispatch runs without the model field, and its routing header
  is stripped. Check `decisions.jsonl` first, then the hook log, when a retarget looks wrong.

## Phase 3 rules: reading and enforcing

Seven phase 3 rules ship in shadow: `KW-ARB-NITPICK-002`, `KW-ARB-TRIAGE-001`, `KW-ARB-INTAKE-001`, `KW-ARB-DOCIMPACT-001`, `KW-ARB-FAILURE-001`,
`KW-ARB-TRIM-001` and `KW-ARB-COMMENT-001`. Until a rule is enforced, a dispatch behaves as it did
before: the lens is still spawned, the finding still reaches the host, and the investigator, planner
or docs-dev still runs. Read the shadow entries in `decisions.jsonl` first.

- `KW-ARB-NITPICK-001` and `KW-ARB-DUP-001` are asked by `review verdict` and enforced there. Their
  decisions carry the finding id as `candidate` and the effect in `evidence` (`review command: dropped
  as nitpick`, `merged`). Set `shadow: true` on either under `arbiter.rules` to return it to logging only.
- A `would-effect` of `answer` on a shortcut means the worker would have been withheld and the
  substitute digest returned. Check the digest's `ARBITER_DECISION` against the worker's own report
  before trusting it.
- A `would-effect` of `same-failure` means the rework would have carried an `ARBITER_SAME_FAILURE`
  advisory. It never denies, so it is safe to enforce once the advisory reads correctly.
- A `would-effect` of `advise` on `KW-ARB-TRIM-001` or `KW-ARB-COMMENT-001` means a section would have
  been trimmed or a bot comment advised as a nitpick or already fixed. Check each one before enforcing.

To enforce one rule, set `shadow: false` on its entry under `arbiter.rules` in the project config, as
[configuration](../configuration.md#savings-keys) describes. Enforce one rule at a time and read its
entries after each change.

Stores hold the text of review findings and worker failures under `<arbiter-dir>/stores/`. Each item
is limited to `arbiter.stores.max-item-bytes` (default 16384), and an oversized item is refused, not
cut short. `arbiter.stores.retain-days` (default 14, clamped to 1 to 3650 at run time) sets how long a
store directory is kept. A directory's age is the time of its newest file, so an active run is not
swept mid-review; a directory whose newest file is older than that is removed on a later append. A
failed store write is reported as `unavailable`, never thrown.

Two evidence lines appear in a decision record's notes, and neither drops a finding:

- `review-run-missing` — a lens dispatch arrived with no `REVIEW_RUN` header, so its findings are
  judged but not stored, and duplicate detection has no store to compare them against. Check that the
  lens dispatch carries the header.
- `findings-over-cap` — a return carried more findings than the 64-question budget. The findings past
  the budget were not judged and are kept, not dropped.

Two advisory commands run outside a dispatch:

- `kyber-weave arbiter sections --path <FILE> --task <TEXT>` lists the sections of one markdown document
  a task needs. It fails safe to every section.
- `kyber-weave arbiter comment --path <FILE> --line <N> --body <TEXT> [--commit-sha <SHA>]` classifies
  one bot review comment as `real`, `nitpick` or `already-fixed`. Each call records a decision, and any
  unsure answer is `real`. While the rule is in shadow the class printed is always `real`, and a
  `shadow: would have been <class>` line says what the model gave.
- `kyber-weave arbiter comment --summary --body <TEXT> --author <LOGIN>` classifies each row of a bot's
  PR-level summary table (`Severity | File | Line | Issue`); `--path` and `--line` are ignored. Only a
  login listed in `arbiter.comment-triage.bot-logins`, or one ending `[bot]`, is classified. Every
  other row is `real` and unasked. Rows past 50 are `real` and unasked too. A missing or unreadable
  table keeps the whole comment `real`.

## Recording a harness defect

Support is claimed from vendor documentation, so a misbehaving hook is a defect against the
vendor's stated behaviour — record each one with three facts:

1. **Harness and version** — the harness token and the exact harness version observed.
2. **The contradicted documented cell** — which cell of the
   [harness table](architecture.md#harness-facts) the behaviour contradicts.
3. **The affected trigger** — recorded as `arbiter-not-enforced` for that trigger on that
   harness until the defect is fixed or the fallback covers it.

## Related

- [Architecture](architecture.md) — engine, rules, configuration, harness facts
- [Kyber-Squad onboarding](../kyber-squad/onboarding.md) — installing hooks, trust, scopes
- [Rule reference](../ci-pipelines/rule-reference.md) — every diagnostic id
