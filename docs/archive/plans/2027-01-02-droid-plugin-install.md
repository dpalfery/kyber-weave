---
id: plans/2027-01-02-droid-plugin-install
title: Restore Factory Droid capture plugin install and hook runner
doc-type: plan
status: archived
component: KyberDash
owner: dpalfery
last-reviewed: 2027-01-02
task-file: none
documentation-impact: extends-component
impact-components: [KyberDash]
---

# Restore Factory Droid capture plugin install and hook runner

Status: Completed
Date: 2027-01-02
Goal: Make `kyberdash kyber capture plugin install --harness factory` write the managed Droid plugin and hooks, report a failed install as a failure, and let a live Droid turn produce capture records in a scratch HOME.

## Request

Issue 697: after the C# engine rewrite (pull request 612) the Factory (Droid) plugin install writes nothing, and the plugin plus hook runner were deleted. `FactoryHookMapper` is now called only by the e2e seeder.

- R1. `kyberdash kyber capture plugin install --harness factory` writes the Kyber-owned marketplace tree (plugin manifest, `hooks/hooks.json`, hook runner) and asks Droid to install `kyberdash-factory@kyberdash` at user scope.
- R2. The install is idempotent: a second run against a current owned tree and an installed harness copy writes nothing and reports that nothing changed.
- R3. KyberDash never creates, reads, merges, rewrites or restores the owner's `~/.factory/settings.json` or `~/.factory/hooks.json`. The harness's own commands change those files.
- R4. A tree KyberDash cannot prove it owns, or whose bytes the owner edited, is left in place. Strict install refuses with a non-zero exit and writes nothing. `--preserve` keeps the tree, warns, and exits 0.
- R5. A failed write or a failed `droid` command is reported as a failure with a non-zero exit. The command never prints `unchanged` when it wrote nothing because the install did not happen.
- R6. The restored hook runner maps Factory hook events through the existing contract-1 `factory.*` envelope and posts them to the loopback receiver. A value the harness did not report stays absent. Token counts stay `not_measurable`. The runner never fails the host.
- R7. `--if-installed` acts only when the harness registry reports the plugin installed.
- R8. `--preserve` has the preserve-mode meaning Squad and `kyber-weave update` already pass.
- R9. Factory capture status reports whether the managed plugin is installed, from the harness registry and the owned tree, not from the presence of `~/.factory`.
- R10. Disk, process, environment and home-directory access go through seams so unit tests stay in memory.
- R11. A live Droid turn in a scratch HOME produces capture records when an isolated Droid setup can run without copying credentials or touching the owner's normal HOME. If that setup cannot run, the blocker is reported and no record is fabricated.
- R12. Issues 698, 699, 932 and 947 stay out of this change except where 697's install contract cannot stand without a fact they also name.

## Decisions

| ID | Question | Answer / decision | Supporting information | Status |
| --- | --- | --- | --- | --- |
| D1 | Where does the plugin live, and how is it installed? | Restore ADR 0055's marketplace route: publish `~/.kyberdash/marketplaces/kyberdash/` and run `droid plugin marketplace add` then `droid plugin install kyberdash-factory@kyberdash --scope user`. Do not write `~/.factory/plugins/`. | Current `CaptureService.InstallPlugin` probes `plugins/kyberdash` under the Factory root and writes nothing. ADR 0055 records that a plugin directory under `~/.factory/plugins/` was never loaded. Factory docs still require a marketplace wrapper. Droid 1.6.0 on this machine still exposes `plugin marketplace add` and `plugin install`. | Approved for delivery |
| D2 | What is the hook runner? | Restore a self-contained Node ESM script `hooks/kyberdash-factory.mjs` invoked as `node "${DROID_PLUGIN_ROOT}/hooks/kyberdash-factory.mjs"`. Register `SessionStart`, `UserPromptSubmit`, `PreToolUse`, `PostToolUse`, `Stop` and `SessionEnd`. Do not register `SubagentStop` or `PreCompact`. | ADR 0055 and current Factory plugin docs: plugin hooks live in `hooks/hooks.json` keyed by event name; `${DROID_PLUGIN_ROOT}` is the cached plugin path. `FactoryHookMapper` already maps those six events and yields no span for `SubagentStop` or `PreCompact`. | Approved for delivery |
| D3 | Who maps hook payloads to spans? | The hook runner maps with the same contract-1 rules as `FactoryHookMapper`. C# unit tests pin the mapper; a Node contract test pins the shipped script against the same fixtures. The e2e seeder keeps calling `FactoryHookMapper`. | The live path is a one-shot hook process. Droid runs a command, not the C# engine. Duplicating the mapper in the script is the previous shipped shape; the C# mapper stays the engine's source of truth for ingest and replay. | Approved for delivery |
| D4 | How are disk and `droid` reached? | Add a writable capture file-system seam and a Droid plugin CLI seam. Application code does not call `System.IO`, `Process` or `Environment` directly. | `IHarnessFileSystem` is read-only. Capture install must write the tree and receipt and must start `droid`. User instruction: follow repository I/O seams. | Approved for delivery |
| D5 | What does `--preserve` do? | Honour it: keep a foreign, edited or unreadable tree with a warning and exit 0. Without it, refuse with exit 1 and write nothing. | CLI help currently says `--preserve` is accepted with no effect. Squad and update already pass `--preserve`. Issue 932 owns the rest of the outcome vocabulary. | Approved for delivery |
| D6 | How much of uninstall belongs here? | Install, upgrade of an owned matching tree, and truthful failure only. Do not restore uninstall, org-managed reporting, or disabled-plugin restore. | Issue 697's done-when is install, live records, and reported failure. Issue 932 owns uninstall outcomes. | Approved for delivery |
| D7 | Live proof receiver | Use `kyberdash otel` (or `kyberdash kyber otel`) against a scratch state directory and database. Do not start `kyberdash web`. | User instruction: never start the dashboard just to test. The standalone receiver is the documented ingest host. | Approved for delivery |
| D8 | Isolated Droid HOME | Run live proof only with `HOME` and Factory roots pointed at a scratch directory. Do not copy credentials into the workspace or the scratch HOME. If Droid cannot authenticate from the existing OS credential store, stop and report that blocker. | User instruction: supported isolated setup, no credential copy, no change to the owner's normal HOME, no auth-setup change. | Approved for delivery |

## Design harvest

| ID | Durable behaviour | Component |
| --- | --- | --- |
| H1 | Factory plugin install publishes the Kyber-owned marketplace tree under the KyberDash state directory and installs it through Droid's own marketplace and plugin commands. | KyberDash |
| H2 | The owned files are the marketplace manifest, plugin manifest, `hooks/hooks.json` and `hooks/kyberdash-factory.mjs`, receipted in `factory-plugin-receipt.json`. | KyberDash |
| H3 | The hook runner posts contract-1 `factory.*` spans named `factory.session`, `factory.turn` and `factory.tool` to the loopback receiver, with prompt text only under consent. | KyberDash |
| H4 | Install is idempotent when the owned tree matches the current bundle and the harness registry reports the plugin installed. | KyberDash |
| H5 | Strict install refuses a foreign or owner-edited tree with exit 1 and writes nothing; `--preserve` keeps it with a warning and exit 0. | KyberDash |
| H6 | A missing `droid` binary, a failed marketplace or plugin command, or a failed tree write exits non-zero and names the failure. | KyberDash |
| H7 | Factory capture status treats the harness plugin registry, not the presence of `~/.factory`, as install evidence. | KyberDash |

## Tasks

- [x] T1. Add capture file-system and Droid CLI seams, physical adapters, and in-memory fakes. Tests: seam fakes used by later installer tests.
- [x] T2. Write failing tests for Factory marketplace tree bytes, receipt, idempotent install, preserve/refuse, `--if-installed`, and truthful command failure. Then implement the installer behind `CaptureService.InstallPlugin` for `--harness factory`. Files: `CaptureService.cs`, new Factory capture types, `Program.cs` preserve flag, DI registration.
- [x] T3. Restore the hook runner script and ship it as the bytes the installer writes. Tests: mapper/script contract for the six events, consent, absent fields, host-safe exit 0.
- [x] T4. Make Factory capture status report plugin install evidence. Tests: status with and without registry/tree.
- [x] T5. Targeted unit tests and scoped `kyber-weave review gates`.
- [ ] T6. Live scratch-HOME Droid turn producing capture records. Deferred: scratch HOME is not signed in. Credentials were not copied. This task is not passed.

## Test plan

- `FactoryPluginInstallTests` in `dash/server.tests/KyberDash.Application.Tests`: writes the tree, calls the fake Droid CLI, second install is unchanged, `--if-installed` skips, missing CLI fails, preserve keeps a foreign tree, strict refuses it, owner Factory settings are never written.
- `dash-factory-hook-test`: native Node test of the shipped `kyberdash-factory.mjs`. It maps the six registered events, omits unreported fields, honours consent, uses anonymous ids, exits 0 on bad stdin, and delivers or spools without opening a socket.
- Existing `CapturePluginInstallRefusesUnknownHarnessesAndWrongRoots` stays green.
- Existing `FactoryHookMapper` tests stay green.
- Live: scratch HOME, `kyberdash otel`, install, one `droid exec` turn, records present. No dashboard. No credential copy.

## Documentation to update

From `docs_find_documents_citing_code_symbol` for `FactoryHookMapper` and `CanonAdapters`, plus prose that currently describes the stub:

- `docs/adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md` — note that the C# engine again installs the marketplace plugin; do not reopen 698/947 claims.
- `docs/dash/architecture.md` — Factory plugin pipeline and the cutover stub notes.
- `docs/dash/runbook.md` — install, live check, and the "writes nothing" warning.
- `docs/cli-command-surface.md` — `kyber capture plugin install` for factory.
- `docs/dash/telemetry-inventory.md` — plugin source restored.
- `docs/rules/kyberdash-harness-collection.md` — factory plugin row if it still describes a missing installer.
- `docs/install.md`, `docs/kyber-squad/architecture.md`, `docs/kyber-squad/onboarding.md` — factory `--preserve` install step, if they still say the command writes nothing.

## Risks

- Droid 1.6.0 may have changed marketplace registration or `plugin list` output since the 1.1.0 live proof. The installer must parse current CLI output and fail truthfully if it cannot.
- A scratch HOME may not see Factory auth stored for the real HOME. That is a live-proof blocker, not a reason to copy credentials.
- Node must be on PATH for the hook command. A missing interpreter is a reported install or live-proof failure.
- OpenCode install remains a stub (issue 696) and is out of scope.

## Completion summary

**Outstanding live acceptance:** a live authenticated Droid turn in a scratch HOME that produces capture records is **not proved**. Scratch HOME is not signed in. Credentials were not copied. No live capture record was fabricated. Issue 697 stays open until that turn is shown.

Grok Code Skeptic cleared the implementation and the recorded evidence (review `0e218d69-6055-4a9c-a0ac-d95323207a97`). That clearance does not cover the live turn.

Factory plugin install now writes the Kyber-owned marketplace tree, asks Droid 1.6.0 to install `kyberdash-factory@kyberdash`, stays idempotent, and reports a missing `droid` binary or a failed harness command as a non-zero failure. The hook runner `hooks/kyberdash-factory.mjs` is the last shipped contract-1 script.

A missing or empty `KYBER_OTLP_PORT` uses loopback port 4318. An invalid value does not fall back: the runner spools the span and makes no network route. Ownership requires the ready receipt; a missing receipt plus matching bytes is foreign. A ready receipt outranks leftover staging. Incomplete recovery replaces a managed file only when it is absent or matches the staging receipt's prior or expected hash. Edited or foreign data stays protected. Install never creates `factory-plugin.json`. `--state-dir` selects the Factory state directory. A `droid` timeout is reported as a failure. Anonymous payloads use `anon-` plus a 16-hex payload digest for trace and span ids; the JS and C# serializers are not claimed to produce identical anonymous ids.

Application unit tests: `FactoryPluginInstallTests` (in-memory seams) and `FactoryShippedHookContractTests` (embedded runner is the shipped source; no Node, no socket). Domain tests: `FactoryHookMapperContractTests`. These unit tests do not start a real process or open a socket.

Executed native Node test of the shipped JS, separate targeted gate `dash-factory-hook-test`: `node --test dash/server.tests/factory-hook/kyberdash-factory.hook.test.mjs` — 6/6. Injected fetch, no sockets, no owner HOME.

Scoped checks for this restore passed. Older isolated scratch-HOME install wrote the four owned files, receipt, and Droid registry entries; the owner's Factory settings and marketplace tree were unchanged.

Older scratch synthetic receiver proof, recorded separately: a synthetic SessionStart through the shipped runner reached a standalone scratch KyberDash receiver on port 55109 and wrote one `droid` `factory.session` record, with 0 quarantine rows and 0 problems. The owner's receiver was not used. This is not a live Droid turn and not CI proof.

Live Droid turn: **not proved**. Scratch HOME is not signed in. Credentials were not copied. No live capture record was fabricated. T6 stays unchecked.

NOT VERIFIED: live authenticated Droid turn producing capture records — scratch HOME is not signed in; credentials were not copied.

Advisory `slop-scan` crashed in Node during the scoped gate run and did not fail that run. CI results are not claimed here.

Docs harvest recorded D1–D8 and H1–H7 in the Closeout mapping below. Catalog overview was left unchanged: it does not name the Factory installer.

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [ADR 0055, 2027-01-02 note](../../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md); [KyberDash architecture, Factory plugin pipeline](../../dash/architecture.md#factory-droid-capture-plugin-pipeline-kyberdash-factory) | extends-component | KyberDash | 2027-01-02 | archived | [ADR 0055](../../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md) |
| D2 | [KyberDash architecture, Factory plugin pipeline](../../dash/architecture.md#factory-droid-capture-plugin-pipeline-kyberdash-factory); [ADR 0055](../../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: restores the hook runner ADR 0055 already records |
| D3 | [KyberDash architecture, install and consent contract](../../dash/architecture.md#factory-droid-capture-plugin-pipeline-kyberdash-factory) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: the live path is the shipped hook script; the C# mapper stays the ingest source of truth |
| D4 | [KyberDash architecture, install and consent contract](../../dash/architecture.md#factory-droid-capture-plugin-pipeline-kyberdash-factory) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: applies the existing seam rule to capture install |
| D5 | [KyberDash runbook, Factory install modes](../../dash/runbook.md#1c-factory-droid-capture-enable-and-verify); [CLI command surface, `kyber capture plugin install`](../../cli-command-surface.md#canonical-telemetry-commands-kyber); [CLI command surface, `update`](../../cli-command-surface.md#update--replace-the-release-binaries) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: restores the preserve meaning Squad and update already pass |
| D6 | [ADR 0055, 2027-01-02 note](../../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md); [KyberDash runbook, Factory uninstall](../../dash/runbook.md#1c-factory-droid-capture-enable-and-verify) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: scopes this change to install; uninstall stays with issue 932 |
| D7 | [KyberDash runbook, Factory live check](../../dash/runbook.md#1c-factory-droid-capture-enable-and-verify) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: names the standalone receiver as the live-proof host; the hook reaches it through `KYBER_OTLP_PORT` |
| D8 | [KyberDash runbook, Factory live check](../../dash/runbook.md#1c-factory-droid-capture-enable-and-verify) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: isolated HOME procedure; no credential copy |
| H1 | [KyberDash architecture, Factory plugin pipeline](../../dash/architecture.md#factory-droid-capture-plugin-pipeline-kyberdash-factory); [KyberDash runbook, Factory install](../../dash/runbook.md#1c-factory-droid-capture-enable-and-verify); [install.md, Factory capture plugin](../../install.md#updating); [Squad architecture, global capture-plugin step](../../kyber-squad/architecture.md#global-capture-plugin-step); [Squad onboarding](../../kyber-squad/onboarding.md) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: restates ADR 0055's marketplace route as current C# behaviour |
| H2 | [KyberDash architecture, owned marketplace tree](../../dash/architecture.md#factory-droid-capture-plugin-pipeline-kyberdash-factory); [KyberDash runbook, Factory install modes](../../dash/runbook.md#1c-factory-droid-capture-enable-and-verify); [ADR 0055, 2027-01-02 note](../../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md); [telemetry inventory, Factory plugin path](../../dash/telemetry-inventory.md#factory-droid-capture-the-plugin-path-and-the-file-path) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: names the owned files, the ready receipt that proves ownership, and staging recovery that does not overwrite edited files |
| H3 | [KyberDash architecture, install and consent contract](../../dash/architecture.md#factory-droid-capture-plugin-pipeline-kyberdash-factory); [KyberDash runbook, Factory live check](../../dash/runbook.md#1c-factory-droid-capture-enable-and-verify); [telemetry inventory, Factory plugin path](../../dash/telemetry-inventory.md#factory-droid-capture-the-plugin-path-and-the-file-path); [harness collection, factory row](../../rules/kyberdash-harness-collection.md#per-harness-ground-truth); [ADR 0055, 2027-01-02 note](../../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: restates the contract-1 envelope already in ADR 0055; the shipped JS is proved by the native Node gate |
| H4 | [KyberDash architecture, install modes](../../dash/architecture.md#factory-droid-capture-plugin-pipeline-kyberdash-factory); [CLI command surface, `kyber capture plugin install`](../../cli-command-surface.md#canonical-telemetry-commands-kyber) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: idempotent install of an existing route |
| H5 | [KyberDash architecture, install modes](../../dash/architecture.md#factory-droid-capture-plugin-pipeline-kyberdash-factory); [KyberDash runbook, Factory install modes](../../dash/runbook.md#1c-factory-droid-capture-enable-and-verify); [CLI command surface, exit codes](../../cli-command-surface.md#kyberdash) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: strict and preserve modes, including foreign trees with no receipt |
| H6 | [KyberDash runbook, Factory install modes](../../dash/runbook.md#1c-factory-droid-capture-enable-and-verify); [CLI command surface, `kyber capture plugin install`](../../cli-command-surface.md#canonical-telemetry-commands-kyber) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: truthful failure, including a `droid` timeout |
| H7 | [KyberDash architecture, Factory status](../../dash/architecture.md#factory-droid-capture-plugin-pipeline-kyberdash-factory); [harness collection, factory row](../../rules/kyberdash-harness-collection.md#per-harness-ground-truth) | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: install evidence is the harness registry, as ADR 0055 already requires |
