---
id: adr/0055-factory-capture-is-a-hooks-plugin-pipeline
title: Factory (Droid) Capture Is a Hooks-Plugin Pipeline
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2027-01-02
code-refs:
  - CanonAdapters
  - IsSupportedDroidEnvelope
  - FactoryHookMapper
  - FactoryKeys
  - MapHookEvent
  - DroidContractVersion
---

# ADR 0055: Factory (Droid) Capture Is a Hooks-Plugin Pipeline

## Status

Accepted, 2026-11-02, with the Factory (Droid) capture plan. It amends
[ADR 0031](0031-kyberdash-capture-command-owns-harness-telemetry-keys.md) in place for the
Factory writer.

Amended 2026-11-02: the plugin's `SubagentStop` event produces no span, because Factory's
documented payload for that event carries no child session id; and the native **span** claim is
withdrawn, so the native **metrics** path is what remains of the native path.

Amended 2026-11-02: the plugin's `SubagentStop` event is **not registered** at all. A
registration that produces no span buys nothing and costs a process per subagent stop. The
plugin's `hooks/hooks.json` is keyed **directly by event name**, the shape Factory's own
documentation shows for a plugin's hooks file; the earlier top-level `hooks` wrapper was the
shape Factory documents for the `hooks` key inside `settings.json`, and it worked only through
undocumented tolerance.

Amended 2026-11-02: the owned unit is a Kyber-owned **marketplace tree** that KyberDash
publishes and then installs through the harness's own plugin commands, not a plugin directory
KyberDash writes into the Factory root. The plugin that runs is the harness's **cached copy** of
that tree, and `${DROID_PLUGIN_ROOT}` expands to the cached path. The route this record first
recorded was measured to be false: a plugin directory written under `~/.factory/plugins/` was
never loaded by the harness.

Amended 2026-11-03: the owner's consent is enforced at a **third** point — the store's gate
strips the plugin envelope's own prompt text while the consent is off, so a span the plugin
parked under consent-on and re-delivered after consent-off is not stored with the text.

Amended 2026-11-03: the file source's counters are read **live** for the sessions the plugin
captured, not only by a folder import. The live counter pass
(`CanonSessionProjectorEngine.SplitDroidSessionRecords`) reads the same companion file data the file
source reads,
for the captured sessions, while those sessions run, and writes the same records under the same
identity — so a later folder import replaces them rather than adding to them, and nothing is
counted twice. Without it a live Factory session reached the dashboard with its turns and **no
counters**, because an unattended refresh reads no folder sources at all
(`settings.folder_import.scheduled` is off by default).

Amended 2026-11-03: the **Settings switch is the content consent**. Turning the capture on in
Settings turns the prompt text on with it, and the confirm states what the switch does to the
owner's text before it is applied. The separate consent verb stays, as the way to turn the
prompt text off without disabling the capture. The earlier decision — that installing the
capture never turned the consent on — is withdrawn: the owner had already said yes twice (the
switch and the confirm), and a third gate on the same decision was friction, not privacy.

Amended 2026-11-04: the prompt text reaches the **canonical session payload**, not only the raw
payload. The `droid` adapter files `factory.turn.prompt.text` as a `conversation_history` part,
the way the OpenCode adapter files its prompt, so the session view shows what was asked. The
**prompt turn** whose prompt the consent withheld declares it `not_measurable` with a reason that
names the consent, so the absence is stated rather than shown as a blank; the plugin's
**completion turn** for the same turn carries no prompt by construction, so it says nothing about
one. The projected prompt is a content part like every other, so the operator's deletion of old text
([ADR 0018](0018-kyberdash-content-retention-purge.md)) applies to it. Until 2026-12-31 that was a 14-day purge.

Amended 2026-11-04: a turn stored **before** that mapping is repaired by the next
renormalization, and the repair keeps the content it collected. The renormalize re-derives
attribution and the token conversion from the stored raw payload, and it restores the content
the record already held — the restore used to overwrite the freshly derived parts with it, so a
mapping the adapter had learned since the span was stored never reached the stored turns, and a
record could carry the measurability the derivation declared with no content behind it. The
derived content now fills the buckets the collected content left empty, and the collected
content still wins every bucket it holds.

Note, 2026-12-31: that repair ran in the retired TypeScript engine. The C# engine
([ADR 0084](0084-kyberdash-csharp-engine.md)) has no renormalization command.

Note, 2027-01-02: the C# engine again publishes the Kyber-owned marketplace tree and asks
Droid to install `kyberdash-factory@kyberdash` through
`kyberdash kyber capture plugin install --harness factory`. The marketplace route, the six
registered hook events, the contract-1 `factory.*` envelope, and the rule that KyberDash
never writes the owner's Factory settings or hooks files are unchanged. `capture enable`,
`capture disable`, uninstall, and the Settings switch are not restored by that install.
The consent-key mismatch between the current consent verb and a plugin that reads
`"version": 1` with `"content": true` is unchanged. Install never creates `factory-plugin.json`.
A missing or empty `KYBER_OTLP_PORT` uses loopback port 4318. An invalid value does not fall
back: the runner spools the span and makes no network route. Ownership of the marketplace tree
requires the ready receipt; matching bytes without that receipt do not. A ready receipt outranks
leftover staging. Incomplete recovery replaces a managed file only when it is absent or matches
the staging receipt's prior or expected hash.

Amended 2026-11-09 (measured evidence): Factory's documented hook payloads carry no
`tool_call_id` (https://docs.factory.com/reference/hooks-reference, retrieved 2026-11-09).
`PreToolUse` carries `tool_name` and `tool_input`, and `PostToolUse` adds `tool_response`. The
plugin's tool span therefore anchors on the session id, and every tool call of a session collapses
onto one span. The plugin also stamps start equal to end on every span, so it measures no duration.
The premise above that the plugin owns tool timing holds for turns and prompts only.

Amended 2026-11-09 (the file source's transcript reader): the transcript synthesis path
(`CanonSynth`) is part of the **existing file source**, not a new collection
source. It turns each assistant message's `tool_use` and `tool_result` blocks into tool records,
gives each assistant call its active duration, and carries the session's own title. The `droid`
parser contract is 2, so stored sessions re-synthesise. No plugin or hook changed.

Amended 2026-11-09 (the double-count rule, which answers this record's requirement for any future
Factory collection source): **one source per session owns tool calls.** The file transcript owns
them when it has any tool record for the session; otherwise the plugin's tool records count. A
paired session's duration is the sum of the file source's llm-call active durations, with its tool records excluded because their time already lies inside those durations. Turns, prompts and the prompt
consent are unchanged.

Amended 2026-11-24 (the no-estimate rule): the file source no longer splits the session's
`tokenUsage` across assistant calls. The "known lossy approximation" that the Context and
Consequences below accept is withdrawn, because KyberDash never estimates the data it collects
and displays ([honest unobservability](../rules/honest-unobservability.md#hard-rule-kyberdash-never-estimates)).
Droid per-call tokens are **not measured**: the session totals are a session fact, stored once as
session usage, and no per-call or per-turn token figure is derived from them. Factory documents no
per-request token source for built-in models, so the per-call data that the earlier text expected
to remove the approximation does not exist for them. The exact-session-id join, the source
precedence and the plugin's `not_measurable` counters are unchanged.

## Context

Factory (`droid`) was already a Kyber-Squad target and KyberDash already ingested it — but only
as a **file** source, with no Settings row and no capture plugin. The file source loses the turn
and tool timing (it originally split one session-level token total evenly across the session's assistant
calls; the 2026-11-24 amendment above withdrew that split), and the model it attributes is the session's model rather than the per-turn one.

Four collection paths were available, and the choice is expensive to revisit:

1. A status-only row: the harness is reported, nothing is captured.
2. Factory's own native OpenTelemetry export: Factory's documentation confirms the endpoint is
   configurable by machine environment variables, and `export OTEL_TELEMETRY_ENDPOINT="http://localhost:4318"`
   is Factory's own example — the loopback address the KyberDash receiver listens on. No collector
   is needed, because Droid pushes OTLP/HTTP directly.
3. A merge into the owner's `~/.factory/hooks.json`.
4. A hooks-based plugin KyberDash owns, published as a marketplace and installed by the
   harness's own plugin commands.

The native export is real, but it is tokenless by Factory's own documentation — token and cost
data "are not exported as customer OTEL metrics" — and its `genai` format carries no subagent
lineage: a subagent's trace is a separate trace root, so it cannot be joined to its parent's. The
Factory transcript's own `parentId` does carry that linkage; the plugin's `SubagentStop` event
does not — its documented payload names `task_name`, `task_result`, `task_error` and
`stop_hook_active`, and no child session id — so that event produces no span and is not
registered.

## Decision

KyberDash captures Factory through one hooks-plugin pipeline:

Factory's hook events, then the Kyber-owned `kyberdash-factory` plugin, then OTLP/HTTP JSON spans
at contract `1`, then the `droid` canon adapter, then the canonical store, then the shared
projection, then `/api/kyber/*`.

- **The owned unit is a Kyber-owned marketplace tree.** KyberDash publishes the tree under
  its own state directory and asks the harness to install the plugin from it: `droid plugin
  marketplace add <the tree>`, then `droid plugin install kyberdash-factory@kyberdash --scope
  user`. The tree carries the marketplace manifest and the plugin payload — the manifest's
  `plugins[]` entry names the plugin and points at the payload by a **relative** path — and the
  payload holds `.factory-plugin/plugin.json`, `hooks/hooks.json` and
  `hooks/kyberdash-factory.mjs`. The registered marketplace name is the **source directory's
  basename**, not the `name` field inside the manifest, so the tree's directory name is
  load-bearing and the plugin identity is `kyberdash-factory@kyberdash`. The tree is owned and
  removed as one unit with one receipt, `~/.kyberdash/factory-plugin-receipt.json`, which records
  the SHA-256 digest of every file KyberDash wrote; the harness's cache copy and its own plugin
  record are the harness's files, and KyberDash never writes or deletes them by hand — it asks
  the harness to. The teardown is `droid plugin uninstall kyberdash-factory@kyberdash --scope
  user` followed by `droid plugin marketplace remove kyberdash`, and KyberDash removes its own
  tree afterwards, because a local marketplace's source directory survives the harness's
  removal. Project scope is not used: the capture is per-user, and the owner may work in many
  projects.
- **The tree is upgraded, not left where it was.** A tree KyberDash wrote, whose bytes still
  match its receipt, and whose content is not the current bundle is recognised as an **upgrade**:
  the published tree and its receipt are rewritten, and the harness's **cached copy** — the copy
  that actually runs — is refreshed with `droid plugin update kyberdash-factory@kyberdash
  --scope user`. Two harness behaviours make that the exact sequence. `droid plugin install` is
  **refused** for a plugin that is already installed ("already installed at user scope"), so it
  is never run against one; and `droid plugin update` **fails without the marketplace
  registration** ("Marketplace \"kyberdash\" not found"), so the registration is restored first
  when the harness holds the plugin but not the marketplace. A tree whose bytes the owner
  changed stays the owner's and is never overwritten, and a tree no receipt proves is not
  KyberDash's at all.
- **The wire contract is Factory's own.** Version `1`, the `factory.*` attribute namespace, its
  own span names (`factory.session`, `factory.turn`, `factory.tool`),
  and deterministic id derivations. The OpenCode contract-3 keys are not reused: the OpenCode
  adapter claims every span carrying them, so an `opencode.*` key here would attribute every
  Factory row to OpenCode. The `SubagentStop` event produces no span: Factory's documented
  payload for it names `task_name`, `task_result`, `task_error` and `stop_hook_active`, and no
  child session id, while the common `session_id` is the session the hook fires in — the
  **parent's**, for a subagent's stop. A span there would name the parent as the child, so none
  is written, and a child session's own turns arrive as the child's own plugin spans. The event
  is **not registered** either: a registration that produces no span buys nothing and costs a
  process per subagent stop. The plugin's `hooks/hooks.json` is keyed **directly by event
  name**, the shape Factory's own documentation shows for a plugin's hooks file; the earlier
  top-level `hooks` wrapper was the shape Factory documents for the `hooks` key inside
  `settings.json`, and it worked only through undocumented tolerance.
- **One canonical harness id: `droid`.** It is the id the Factory file source already stores, so
  the dashboard shows Factory once and the plugin's turns sit beside the file source's counters.
  One adapter, named `droid`, claims the plugin envelope (`factory.contract_version = 1`) and
  nothing else.
- **The native span claim is withdrawn; the plugin envelope is the only Factory span claimed.**
  No adapter claims a native span. The `droid` adapter used to recognise the native `genai`
  fingerprint by attribute — never by the span's source name — and that fingerprint
  (`gen_ai.agent.name` = `droid`) sits on the trace **root alone**. The registry normalises a
  group's score by the group's span count, so a trace of one root and `k` children scores
  `1/(1+k)` against the registry's 0.6 threshold, and a real turn's trace scores at most 0.5.
  The `legacy` format's content-shaped spans carry no attribute fingerprint at all — only span
  names, which no adapter may claim. A native span therefore leaves the corpus for quarantine as
  `unclaimed`, its decoded packet kept as the audit evidence. Measured against real captured
  spans: accepted 0, quarantined 2.
- **Native OpenTelemetry is an authorized second path, never the primary one — and only its
  metrics are collected.** The receiver serves `POST /v1/metrics` beside `/v1/traces` and
  `/v1/logs`, and the decoded metric points are persisted in the canon store's own
  `metric_point` table. The native path carries no token or cost counter
  and no subagent lineage, so it complements the plugin rows and the file source's counters; it
  replaces neither. Factory's endpoint is set by machine environment variables
  (`OTEL_TELEMETRY_ENDPOINT` and its siblings), and an organisation-managed `telemetry` block
  overrides them, so a deployment under such an override exports nothing locally and the plugin
  path is unaffected.
- **The Settings switch is the content consent.** The consent file is
  `~/.kyberdash/factory-plugin.json` (`{ "version": 1, "content": <boolean> }`). Turning the
  capture on in Settings turns the prompt text on with it, because the owner confirmed that
  switch and the confirmation is the consent — one decision, not two. The confirm states what
  the switch does to the owner's text before it is applied, so the decision is informed. Turning
  the capture off turns the prompt text off with it. The consent verb
  (`kyberdash kyber capture plugin consent --harness factory --on|--off`) turns the prompt text
  off without disabling the capture, and the owner editing the file has the same effect.
  `KYBERDASH_FACTORY_CONTEXT=1|0` overrides the file. This is the OpenCode writer's rule, and
  the earlier Factory-only difference is withdrawn: a capture install that is a second gate on
  the same decision is friction, not privacy.
- **KyberDash never writes the owner's Factory files; the harness does, on request.**
  `~/.factory/settings.json`, `~/.factory/hooks.json`, `.factory/settings.json` and
  `.factory/hooks.json` are never created, read, merged, rewritten or restored **by KyberDash** —
  not by enable, not by disable, not by Squad, not by `kyber-weave update`. The Factory writer
  owns the marketplace tree and a consent file, declares no config key, and receipted no key.
  What changes the owner's settings file is the **delegated install**: the harness's own commands
  write the `extraKnownMarketplaces` and `enabledPlugins` entries into it, and the harness's
  uninstall removes the `enabledPlugins` entry. That delegated write is safe because the writer
  owns a whole separate file and never a shared settings file — KyberDash holds no merge of the
  owner's settings and no partial edit to restore. The restore criterion is therefore
  **semantic**, not byte-identity: no entry the install added remains, no entry the owner had is
  lost, and every other key is unchanged in content. Because the harness's uninstall deletes a
  pre-existing `enabledPlugins: false` rather than restoring it, the uninstaller handles that
  case itself rather than assume the harness's commands satisfy the criterion on their own. Any
  residue the harness's uninstall leaves behind is reported with the exact command that removes
  it, and is never patched by hand.
- **Install modes are strict and preserve.** `capture enable` refuses an owned tree it cannot
  prove — a foreign or owner-edited one, or a name the harness already holds under another owner
  — with exit 1 and writes nothing; Squad and `kyber-weave update` keep such a tree with a
  warning and exit 0. Removal requires every recorded digest to match, so an edited file is left
  in place.

## Alternatives considered

1. **A status-only row.** Rejected. It reports a harness KyberDash can already read, and leaves
   the turn and tool timing unmeasured for the same reason as before.
2. **Native OpenTelemetry as the primary path.** Rejected. It is tokenless by Factory's own
   documentation, so it can never carry a session's token totals, and its `genai` format carries
   no subagent lineage, so a subagent's turn cannot be joined to its parent. It is authorized as
   a complementary path for its metrics instead, and no native span is claimed.
3. **Merging into the owner's `~/.factory/hooks.json`.** Rejected. It edits a shared harness
   settings file, which is exactly what ADR 0026 forbids and what ADR 0031's file-plugin
   amendments avoid by owning a separate tree.
4. **File-only ingest.** Rejected as an end state. It stays the token source, because it is the
   only source of Factory's counters, but it cannot observe a turn boundary.
5. **Reusing the OpenCode contract-3 keys.** Rejected. The OpenCode adapter claims any span
   carrying them, so the reuse would mis-attribute every Factory row to OpenCode.
6. **A plugin directory written into the Factory root.** Rejected, and disproven by measurement.
   `~/.factory/plugins/kyberdash-factory/` looked like the OpenCode writer's shape, but Factory
   never loaded it: after that install `droid plugin list` reported "No plugins installed" and a
   real Droid turn produced no plugin spans at all. Factory loads a plugin that came from a
   marketplace, and the marketplace route is also the harness's own supported lifecycle, so it is
   the route most likely to survive a Factory upgrade.

## Consequences

- The plugin is a one-shot process per hook event, not a long-lived one, so it parks an
  undelivered event in a bounded file-backed spool under KyberDash's own state directory and
  drains it on the next run. It never fails the host: every error is swallowed and the hook
  exits 0.
- Factory's token totals come from the file source, joined to the plugin's rows on **exact
  session-id equality** — no fuzzy join, no time window, no counter-equality join. A plugin
  row's own counters are never measured and never zero: it declares them `not_measurable` with
  a reason that names the file source and the session-id pairing as where the number comes
  from. No token value is ever fabricated and none is reported as zero.
- The file source is read over: the refresh reads it under the history window, and the live
  counter pass reads it for the sessions the plugin captured while they run. Both reads write
  the same records under the same identity, so the counters arrive with the turns rather than
  waiting for a folder import, and a later folder import replaces those records instead of
  adding a second copy of the same counters.
- The prompt text is recorded when the owner turns the capture on, and the confirm says so
  before it is applied. The consent file still records the decision, so the consent verb can
  turn the text off again without disabling the capture.
- The prompt text is the session's own content: the adapter files it as a
  `conversation_history` part, so a reader of the session view sees what was asked. A turn
  without it declares the prompt `not_measurable` with a reason that names the consent, so the
  absence is stated rather than shown as a blank.
- The Factory file source's even split of the session's token total across its assistant calls
  was withdrawn by the 2026-11-24 amendment above: the total is stored once as session usage
  and no per-call figure is derived from it.
- Where an organisation pins a telemetry endpoint, the native path is silently absent. KyberDash
  reports what it observes, and the plugin path is unaffected.
- The live proof of capture is an owner-run check, like the OpenCode live gate: a live Droid
  turn calls a model and cannot be a CI gate. The recorded replay through the production
  pipeline proves what the dashboard renders from that replay, not that a live turn is captured.
- Any future Factory collection source is a new decision, and it must state how it avoids double
  counting against the plugin and the file source.

## Related

- [ADR 0031: The KyberDash Capture Command Owns Harness Telemetry Keys](0031-kyberdash-capture-command-owns-harness-telemetry-keys.md)
  — the record this one amends for the Factory writer
- [ADR 0026: Kyber Utilities Deploys Owned Files and Never Owns Harness Settings](0026-kyber-utilities-owned-files-not-settings.md)
  — the bar on writing a shared harness settings file
- [ADR 0048: OpenCode Capture Is a V2-Only Plugin Pipeline](0048-opencode-capture-is-a-v2-only-plugin-pipeline.md)
  — the precedent this pipeline follows
- [KyberDash architecture](../dash/architecture.md) — the pipeline in detail
