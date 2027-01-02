---
id: adr/0026-kyber-utilities-owned-files-not-settings
title: Kyber Utilities Deploys Owned Files and Never Owns Harness Settings, with Manual Activation
doc-type: adr
status: current
component: KyberUtilities
owner: dpalfery
last-reviewed: 2026-11-26
---

# ADR 0026: Kyber Utilities Deploys Owned Files and Never Owns Harness Settings, with Manual Activation

## Status

Accepted, 2026-09-28. Records decisions A3–A5, D3–D5 and D7 of the
[Kyber Utilities status-line slice](../archive/plans/2026-09-28-kyber-utilities-status-line-slice.md),
approved for execution under A7 on 2026-09-28.

**Amendment, 2026-09-28 (D9).** The harness set in this ADR narrows to Claude Code, `agy`, and
Pi — three harnesses, not four. Under D9 of the
[status-line slice](../archive/plans/2026-09-28-kyber-utilities-status-line-slice.md), OpenCode is
dropped from the slice: T0 found no OpenCode implementation, so shipping it would need fresh
authoring, which the slice's rules forbid. OpenCode support is deferred to
[issue #165](https://github.com/dpalfery/kyber-weave/issues/165). The ownership decision itself
is unchanged; this note only narrows the harness set.

**Amendment, 2026-11-05.** This ADR remains scoped to Kyber Utilities' status-line ownership.
Squad's Arbiter hook installation may add or remove only its own marked/owned hook block or
owned file in a harness's global hook location, including auto-loaded plugin directories such as
OpenCode `~/.config/opencode/plugins/` and Kilo `~/.config/kilo/plugin/`, and only when the
user explicitly runs the install command. Squad never touches any other content in a shared hook
file or file it does not own. The install output names every path written and whether each
harness is enforced or fallback-only. Kyber Utilities' status-line activation stays manual unless
this ADR says otherwise.

**Amendment, 2026-11-26.** Command Code's mods directories join the Squad owned-file exception:
the project directory `.commandcode/mods/` and the user directory `~/.commandcode/mods/`. Squad
writes the one owned file `kyber-arbiter.ts` in it and nothing else, and only when the user runs
the install command — the same shape as the OpenCode and Kilo plugin directories above. Command
Code has no other surface for a decision gate: the hooks in `~/.commandcode/settings.json` match
only `shell`, `read`, `write` and `edit`, so none of them ever sees an `agent` dispatch. **Trust
decides whether the file runs.** A project's mods are trust-gated on first load, so until the
workspace is trusted the mod never loads and dispatches stay ungated; user-scope mods load
without a prompt. The install prints that step because nothing else can observe whether it was
granted. The design check and its live evidence are in the
[Arbiter architecture](../kyber-arbiter/architecture.md#the-command-code-design-check-2026-11-26).

## Context

The developer runs Claude Code, the Antigravity CLI (`agy`), Pi, and OpenCode side by side, each
with a hand-maintained status line. Nothing in Kyber-Weave deploys, versions, or diagnoses those
files, and Kyber-Squad is not a fit: it owns agent and skill files only, and its architecture
explicitly rejects owning settings files ("Squad does not own settings files",
[Kyber-Squad architecture](../kyber-squad/architecture.md) §3, rejected alternatives).

Two facts about the harnesses shape the decision. First, **a status line is activated through a
settings key the user owns** — Claude `statusLine`, `agy` `statusLine`, Pi `settings.json`
`extensions`, OpenCode `tui.json` `plugin` — so the artifact and its activation live in different
places. Second, **some harness roots auto-load**: Pi discovers extensions in
`~/.pi/agent/extensions/`, and OpenCode auto-loads *server* plugins from
`~/.config/opencode/plugins/`. A file placed in an auto-load directory is active the moment it
lands, with no user action and no way to tell whether it was wanted.

The shared settings file boundary still governs Kyber Utilities, and it is worth drawing again
before a second component is tempted to cross it. The user owns the shared settings file, so an
install that writes or merges arbitrary config is a claim of ownership over a file the tool did not
write and cannot safely reason about. The amendment here is narrower: Squad may add or remove
only its own marked/owned Arbiter hook block or owned file in a harness's global hook location,
including auto-loaded plugin directories such as OpenCode `~/.config/opencode/plugins/` and
Kilo `~/.config/kilo/plugin/`, and only when the user explicitly runs the install command.
Squad never touches any other content in the file or writes a new entry outside its own block or
owned file. The status-line path remains the manual-activation path that Kyber Utilities owns; the
Arbiter hook path is a separate decision, and it installs only by explicit user action.

## Decision

1. **Kyber Utilities deploys only Kyber-owned files into a Kyber-owned staging location**, and
   records every file it owns, with its SHA-256 digest, in **its own receipt**. The receipt is
   separate from Kyber-Squad's; the two do not share state.
2. **Kyber Utilities never creates, edits, merges, backs up, restores, or reads a shared harness
   settings file** — for any harness and any command, including `--dry-run`. It deploys nothing
   into a directory a harness auto-loads. That boundary remains true for Kyber Utilities status
   lines, and it is the reason the status-line path stays manual-activation.
3. **Squad-owned Arbiter hook writes are a narrow, explicit-install exception.** When the user
   explicitly runs the install command, Squad may add or remove only its own marked/owned hook
   block or owned file in a harness's global hook location, including auto-loaded plugin
   directories such as OpenCode `~/.config/opencode/plugins/` and Kilo
   `~/.config/kilo/plugin/`. Squad never touches any other content in the shared file or writes
   anywhere else in the harness. The install output lists exactly what was written and whether
   each harness is enforced or fallback-only. The full contract is defined in
   [ADR 0054](0054-squad-owned-blocks-in-shared-hook-files.md).
4. **Activation is manual for Kyber Utilities status lines.** The tool prints the exact snippet,
   with absolute paths, and the user applies it to their own settings. A deployed file is inert
   until then.
5. **`utilities statusline doctor` never reads settings.** It checks receipt checksums, the
   executable bit (macOS and Linux only), and prerequisites (`bash`, `jq`, `git`, and `awk` for
   Claude Code on POSIX, or `pwsh` and `git` on Windows; `python3` or `python` and `git` for `agy`;
   `node` for Pi; `node` and `git` for Command Code; the harness binary and its version; and
   `kyberdash` for the `agy` variant as a warning), then prints the activation snippet.
6. **Scope is per-user on macOS, Linux, and Windows.** Windows support was added under
   [issue #163](https://github.com/dpalfery/kyber-weave/issues/163): `claude` deploys
   `statusline.ps1` via `pwsh -File` (with `pwsh` on `PATH` plus a readable `.ps1` replacing the
   POSIX execute-bit check without invoking `pwsh -File` during `doctor`), `agy` intentionally
   remains Python (`statusline.py`) via `python`, `claude`, `agy`, and `pi` emit JSON-escaped
   snippets, and `commandcode` emits a PowerShell `Copy-Item` command with Windows-safe paths.
7. **It is not a wider utility platform.** No plugin registry, no generic utility schema, and no
   second utility type. The slice is one utility — status lines — for four harnesses (Claude
   Code, agy, Pi, and Command Code; OpenCode is deferred under issue #165).

## Alternatives Considered

- **Extend Kyber-Squad to own the settings keys.** Rejected: it contradicts Squad's own
  architecture and the ownership boundary that keeps a deployment tool out of the user's shared
  state. A second component with a narrower job is cheaper than widening the first.
- **Deploy straight into the auto-load directories, so activation is automatic.** Rejected: it
  breaches manual activation, changes a harness's behaviour the instant `deploy` runs, and makes
  "did the user want this?" unanswerable. Staging stays outside every auto-load path.
- **Write the settings key for the user — create-if-missing or a "helpful" merge.** Rejected: the
  file is the user's, its schema drifts across harness versions, and a merge that guesses wrong is
  hard to reverse. It also makes the tool's success depend on state it does not own.
- **Have `doctor` read the settings file to confirm activation.** Rejected: it would parse a file
  the tool does not own and make the health claim depend on the user's edits, which is exactly the
  read the boundary forbids.
- **A generic utility registry, schema, and loader.** Rejected: there is no second utility type,
  so the schema would be built for one example and would constrain the next one arbitrarily.

## Consequences

- **The user performs one manual step per harness**, and the tool cannot detect whether they did.
  `doctor` reports owned files and prerequisites, not activation. This is a real limit and it is
  the price of not reading settings.
- **`deploy` success is not render success.** Because a deployed file is inert until activated, a
  green `deploy` says the files landed, not that a status line draws. The live check is the
  user's, per harness.
- **Kyber Utilities carries its own receipt and lifecycle**, separate from Kyber-Squad's. The same
  file can be owned by one and not the other, and neither touches the other's state.
- **Windows support is active per-user** under [issue #163](https://github.com/dpalfery/kyber-weave/issues/163)
  (PowerShell 7+ `statusline.ps1` for Claude Code, cross-platform Python/TypeScript for `agy`, Pi,
  and Command Code, with POSIX execute-bit checks skipped on Windows).
- **Snippet drift is undetectable by the tool.** If the printed snippet and the user's actual
  settings diverge, nothing in Kyber Utilities notices, because it does not read the settings.

## Related

- [Kyber Utilities status-line slice plan](../archive/plans/2026-09-28-kyber-utilities-status-line-slice.md)
- [Kyber Utilities overview](../kyber-utilities/README.md)
- [Kyber Utilities adoption and activation guide](../kyber-utilities/onboarding.md)
- [ADR 0054](0054-squad-owned-blocks-in-shared-hook-files.md) — the narrow Squad-owned Arbiter
  hook exception in a shared hook file or auto-loaded plugin directory
- [Kyber-Squad architecture](../kyber-squad/architecture.md) — the sibling boundary that rejects
  owning settings files
- [Kyber Utilities: Windows support for status-line deployment](https://github.com/dpalfery/kyber-weave/issues/163)
