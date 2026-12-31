---
id: adr/0099-uninstalling-the-arbiter-keeps-the-prompt-insertion-hook
title: Uninstalling the Arbiter keeps the hook that inserts the task prompt and turns the Arbiter off for the target
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2026-12-30
component: KyberArbiter
decided-by: []
supersedes: []
code-refs:
  - ArbiterUninstaller
  - ArbiterDisabledTargets
  - HookCommand
  - ConductorGuard
---

# ADR 0099: Uninstalling the Arbiter keeps the hook that inserts the task prompt and turns the Arbiter off for the target

## Status

Accepted, 2026-12-30. It refines [ADR 0085](0085-tasks-carry-a-difficulty-and-one-technology-and-a-hook-inserts-the-task-prompt.md):
prompt insertion is not an Arbiter action, so removing the Arbiter must leave it working.

## Context

One command, `kyber-weave-arbiter hook`, inserts a worker's task prompt and judges the dispatch. Squad writes that
hook whether or not the Arbiter is on. `arbiter uninstall` deleted the hook file or block, so insertion stopped with
the Arbiter until the next `squad update`.

## Decision

1. **The hooks Squad writes with the Arbiter off stay.** Squad writes one for every harness that has hooks, at project
   and at user scope, so uninstall keeps every hook file, plugin and hook block and cuts only the worker and file guard
   entries from them. The one block it deletes is Claude's at project scope, whose hooks sit in agent files. With a
   Squad receipt the decision covers the entries it owns, and others are left in place. Without one the hooks are
   deleted, except the user-level Copilot hook file, which only loses its worker guard entries. (Amended 2026-12-30:
   the list was shorter while Squad wrote fewer hooks with the Arbiter off.)
2. **The target is listed in `arbiter.disabled-targets`** in the project's configuration, or the user configuration
   for a global uninstall. A global uninstall creates the user configuration when there is none, so a later install
   cannot turn a kept hook back on. A project with no configuration keeps no hook and gets no file, because a project
   hook cannot insert without one, and a file holding only the list would make `docs init` treat the repository as
   already set up. A kept hook inserts the prompt and evaluates nothing for a listed target, the worker guard refuses nothing, and
   the Copilot conductor guard says nothing. A project that sets `arbiter.enabled: true` overrides the user list, and
   the guards treat a project configuration that cannot be read as not off.
3. **A listed target renders as with the Arbiter off**, so `squad update` writes nothing the uninstall removed.
4. **`arbiter install` for the target removes it from the list.**

## Alternatives Considered

- **Delete the hook and tell the operator to run `squad update`.** Insertion stays broken until they do. Rejected.
- **Set `arbiter.enabled: false`.** It turns the Arbiter off for every target, not the one named. Rejected.
- **Render a separate insert-only command.** It needs every shim and block rewritten at uninstall time and a second
  hook entry point. Rejected.

## Consequences

- A project uninstall now edits the project's configuration file, which the whole team shares when it is committed.
- The worker guard reads that configuration before it judges a call, including a call it would have allowed.
- A hook in an agent file stays there until the next `squad update`, silenced by the list. The conductor guard still
  does not read `arbiter.enabled`.
