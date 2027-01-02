---
id: adr/0102-kyberdash-reads-the-loaded-context-size-from-lm-studio-at-ingest
title: KyberDash reads the loaded context size from LM Studio when a local OpenCode turn arrives
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2027-01-01
component: KyberDash
decided-by: []
supersedes: []
code-refs:
  - ILoadedModelSizes
  - LmStudioLoadedModels
  - LoadedContextWindows
---

# ADR 0102: KyberDash reads the loaded context size from LM Studio when a local OpenCode turn arrives

## Status

Accepted, 2027-01-01. It extends [ADR 0101](0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md)
and replaces no part of it.

## Context

A model that runs in LM Studio is loaded with a context size the user chose. That size can be smaller than the
largest size the model supports, and it can differ from the size the tool was configured with. The tool does not know the
loaded size, so a local turn showed a wrong fullness or none. LM Studio knows the size, but only while the model is
loaded.

## Decision

1. **Ask only for a model call whose provider is LM Studio.** OpenCode names its provider on the turn
   (`opencode.model.provider`, value `lmstudio` or `lm-studio` in any letter case). The model name alone is not enough:
   a remote service can serve the same model name with another size. A turn that names no such provider is never asked
   about and keeps what its tool sent, so a local run from a tool that names no provider and sends no size stays
   unknown.
2. **Read at ingest, and only for a turn dated at most five minutes from now.** The size exists only while the model is
   loaded. Read later, or for a replayed turn, it could be the size of a later load. A turn is dated by its end, or by
   its start when it has no end. One dated more than five minutes ahead comes from a wrong clock and is not asked about
   either. The read happens before anything of the batch is written, so normalization itself stays free of a network
   call, and old runs are not repaired.
3. **The loaded size replaces the size the tool sent.** The server that runs the model knows its size best. It is
   stored in `record_reported_context_window` with the source `lm-studio:loaded_instances.config.context_length`,
   or `lm-studio:loaded_context_length` from the older model list. No table or rank is added: ADR 0101 stores the
   source as text so that a new source needs neither.
4. **No size is better than a wrong one.** The turn's model must equal a loaded instance id, or a model key whose
   loaded instances all have one size. No match, two sizes, a copy whose size cannot be read, a model that is not
   loaded, and any failure of the call (refused, slow, bad answer, too large) leave the turn with what the tool sent,
   or nothing. Ingest never fails because LM Studio did.
5. **The call is bounded.** Each request has one second, a 4 MiB answer at most, no redirect and no proxy. The answer,
   or the failure, is kept for 15 seconds, so an LM Studio that is off does not slow each batch on the one ingest
   loop.
6. **The address is a process setting, and no token is sent.** The address comes from `KYBERDASH_LM_STUDIO_URL`
   (see the [runbook](../dash/runbook.md#lm-studio-address)). It must be http or https and hold only a host and a port.
   The reader uses nothing else, so a path or a query would be dropped without a word, and a user name or password
   could reach a log. An LM Studio that asks for a token leaves the size unknown, and no token is stored or logged.

## Alternatives rejected

- **Match any turn by model name.** The same name under a remote provider has another size.
- **Read at projection time, or for every turn.** The size of a later load would be given to an old turn.
- **Take the first loaded instance.** A wrong size is worse than an unknown one.
- **A call per turn.** A server that is off would slow every batch.
- **A dashboard setting for the address.** The other process settings are environment variables.
- **A token setting.** Nobody asked for it, and a token needs a place to live.
- **A new table or a new rank for the loaded size.** ADR 0101 already stores the source as text.

## Consequences

- A new turn on a local OpenCode model gets the size the model was loaded with. The checked run gave 753705, the
  loaded size, and not 1048576, the model's maximum, and the same 753705 when the tool had sent 32000.
- A model reloaded with another size between the turn and the read gives the turn the newer size. The window is the
  few seconds the plugin waits before it sends.
- A provider named `lmstudio` that points at another machine is asked about at the configured address. The model is
  normally not loaded there, so the size stays unknown.

## Related

- [ADR 0101](0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md): the table and the source text
- [KyberDash architecture](../dash/architecture.md#context-size-per-turn): where the read sits in ingest
- [Telemetry inventory](../dash/telemetry-inventory.md#where-each-tool-gets-its-context-size): the endpoints and fields read
