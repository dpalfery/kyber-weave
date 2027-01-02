---
id: dash/onboarding
title: KyberDash adoption guide — install, update, and configure
doc-type: onboarding
component: KyberDash
source-root: dash
owner: dpalfery
last-reviewed: 2027-01-02
status: current
---

# KyberDash adoption guide — install, update, and configure

KyberDash is the local telemetry and context-tuning product in this repository: one OTLP
receiver and one canonical store (`~/.kyberdash/canon.db`) feeding three surfaces — the
`kyberdash` terminal report, the browser dashboard (`kyberdash web`), and a macOS/Windows
tray. Nothing leaves your machine; the receiver binds loopback. This guide takes you from
nothing installed to a configured dashboard. For building KyberDash from source, running the
test suites, and operating the store, read the [runbook](runbook.md) instead.

The tray and the web dashboard are display layers over the shared engine (the `kyberdash` CLI
and the `kyberdash web` server); all scheduling, import, clean, pause, the shared settings,
and the OTLP receiver live in that engine, never in a surface. See
[`rules/kyberdash-display-layer`](../rules/kyberdash-display-layer.md) and
[ADR 0033](../adr/0033-kyberdash-surfaces-are-display-layers.md) for the boundary.

---

## Install

The `kyberdash` binary is installed alongside the Kyber-Weave CLI by the same one-line
installer. It is a self-contained single executable: no Node toolchain and no checkout are
needed to run it.

```bash
curl -fsSL https://raw.githubusercontent.com/dpalfery/kyber-weave/main/scripts/install.sh \
  | sh -s -- --prerelease
```

`--prerelease` is required until `0.1.7` is promoted to stable, because `kyberdash-<rid>`
assets first appear in `0.1.7-rc.9` and the installer skips KyberDash on any release below
that floor. Verify the download against the published checksums before running it — the same
procedure as the CLI, documented in
[Verifying a download](../install.md#verifying-a-download). For the full set of installer
flags, the `kyberdash-<rid>` asset names, and how `kyber-weave update` treats an installed `kyberdash`,
see [KyberDash and the version floor](../install.md#kyberdash-and-the-version-floor).

To skip KyberDash and install only the CLI, pass `--no-kyberdash`.

### First run

The released binary carries the three engine entry points and the embedded web dashboard:

```bash
kyberdash kyber otel        # OTLP receiver on 127.0.0.1:4318
kyberdash web               # browser dashboard on http://127.0.0.1:4747
kyberdash report            # terminal report, formatted from the canonical store
```

`kyberdash web` serves the dashboard from a packed asset inside the binary, so it needs no
`npm` and no checkout. `KYBERDASH_DASH_DIR` overrides it with a directory of your own build.

### OpenCode capture plugin

> **Not in the current program (2026-12-31).** Nothing installs this plugin today, and the Settings
> switch does not turn it on ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696)). A plugin that is already installed keeps
> sending. The text below describes the design.

KyberDash captures OpenCode 2.x only. OpenCode 1.x is not supported. `install.sh` does not install the
OpenCode capture plugin. Squad installs it. Run `kyber-weave squad install --global` or
`kyber-weave squad update --global` with the OpenCode target, and it is written to OpenCode's global
plugin directory. Pass `--no-capture-plugin` to skip it. If new OpenCode sessions do not appear, restart
OpenCode. Usage, cost and timings flow once the plugin is installed and the KyberDash receiver is running. Content capture
(system prompt, tool definitions, skills, prompt text) stays off until
`~/.kyberdash/opencode-plugin.json` holds `{ "version": 1, "content": true }`. The environment variable
`KYBERDASH_OPENCODE_CONTEXT` overrides that file: `1` turns content on and `0` turns it off. Create or edit that file
yourself; the Settings drawer does not turn it on today ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696)). The [runbook](runbook.md#1b-opencode-capture-enable-and-verify) describes the consent
file and the live gate.

### Factory capture plugin

> **Install is current; uninstall and the Settings switch are not.**
> `kyberdash kyber capture plugin install --harness factory` publishes the marketplace tree and
> asks Droid to install it. Nothing removes this plugin today, and the Settings switch does not
> turn it on. The consent verb writes the consent file: a plugin that reads `"version": 1` with
> `"content": true` does not read what that verb writes.

KyberDash captures Factory (Droid) through a Kyber-owned **hooks plugin**, published as a
marketplace tree that Factory installs from, so the plugin that runs is the harness's cached copy
of it. It declares no Factory config key: your `~/.factory/settings.json` and
`~/.factory/hooks.json` are never written by KyberDash — Factory's own commands add the
marketplace and enabled-plugin entries to the settings file during an install KyberDash requests —
and uninstall is not restored: remove an installed plugin with the two `droid plugin` commands in the [runbook](runbook.md#1c-factory-droid-capture-enable-and-verify).

**What it collects.** The plugin turns Factory's hook events into session, turn and tool spans:
the turn boundary, the tool names and their sizes, the timing and the model. It posts those spans
to the loopback receiver. A missing or empty `KYBER_OTLP_PORT` uses port 4318. A present value
is used only when it is an integer from 1 to 65535. An invalid value does not fall back: the
runner makes no network route and spools the span. Factory's own hook
payload carries no token counter, so the plugin reports none — the counters come from the Factory
session file's companion settings, joined to the plugin's rows on the session id.

**What consent governs.** The prompt text is content, and it is **off by default**. The consent
file is `~/.kyberdash/factory-plugin.json`. The current program counts consent as on only when the file
holds `contentCapture: true`. A plugin the retired engine installed reads `"version": 1` with
`"content": true` instead.

**In the design, the Settings switch that turns the capture on also turns the prompt recording on.**
The confirmed switch is the consent, as it is for OpenCode
([ADR 0055](../adr/0055-factory-capture-is-a-hooks-plugin-pipeline.md)). That switch does not work
today. The consent verb writes the current key. It replaces the whole file, so it stops the
recording of a plugin the retired engine installed:

```bash
kyberdash kyber capture plugin consent --harness factory --on
```

Everything else — the turn structure, the tools, the timings, the model — flows whether or not
consent is on.

**How to turn it on.** Squad installs the plugin for you when you deploy globally with the
Factory target:

```bash
kyber-weave squad install --global   # with the factory target resolved
```

`install.sh` does not install the Factory capture plugin.

If new Factory sessions do not appear, restart Factory — KyberDash cannot restart it for you.
The [runbook](runbook.md#1c-factory-droid-capture-enable-and-verify) describes the consent verb,
the live check and the uninstall procedure.

### Install the tray

The tray ships as its own release asset from `0.1.7-rc.13`. On macOS and Windows:

```bash
kyberdash menubar
```

`menubar` downloads the tray, checks its SHA-256, and on macOS also checks its code
signature, team id, and Gatekeeper acceptance before installing it. On macOS the installer
can do this in the same run with `install.sh --with-menubar`. On Linux `kyberdash menubar`
exits `1`: the tray ships for macOS and Windows only.

---

## Update

One command updates KyberDash. Run `kyber-weave update`, and no other command is needed:

- It replaces the `kyberdash` binary beside the CLI, along with the CLI and MCP server.
- It restarts the KyberDash engine. A running engine of an older version is replaced by the new one,
  and this also runs when the release is unchanged. Nothing starts if no engine is running.
- It relaunches the tray when a tray is installed. The tray is quit, replaced, and relaunched, and
  the previous app is restored if a step fails.
- It upgrades an already installed Factory capture plugin with
  `kyberdash kyber capture plugin install --harness factory --preserve --if-installed`. The OpenCode
  step still only reports the plugin's path
  ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696)).

In the design, when the plugin file changed, the output says to restart OpenCode if new sessions do not appear. KyberDash
cannot restart your OpenCode process. The engine then re-projects the store on its own start, so you do not run
`kyber build` after an update.

To update the tray alone, use `kyberdash menubar --update`.

Flags: `--no-restart` replaces the binaries and leaves the engine and tray running as they are.
`--no-kyberdash`, `--no-mcp`, and `--no-menubar` narrow what the command touches. `kyber-weave update --help`
lists them all.

---

## Configure

KyberDash's configure surface is a small set of **shared settings** stored in
`canon.db`, so every surface sees the same answer. Read them from the shipped binary:

```bash
kyberdash kyber settings              # print every setting and its value
kyberdash kyber settings --json       # the same, as a JSON object
```

Change them in the dashboard (receiver, port and the deletion of old text in the Settings drawer; scheduled import, pause and cadence in
the Maintenance panel), in the tray (all but the port and the deletion of old text), or with `PUT /api/kyber/settings`. A value that is out of range or
of the wrong type is refused, and nothing is changed.

| Setting (short form) | Default | Effect |
|---|---|---|
| `folder_import.scheduled` | `off` | Whether the **scheduled** refresh reads local harness folders. An import you ask for (`kyber import-history`, or the dashboard or tray) is never gated by it — a person asking for their own history always gets it. |
| `jobs.paused` | `off` | Pauses the engine's scheduled jobs and refuses a manual refresh. Import and clean, the OTLP receiver's ingest, and the deletion of old text (if turned on) all carry on. |
| `jobs.refresh_cadence_minutes` | `5` | How often the job host looks for work; a whole number of minutes, `1` to `1440`. |
| `receiver.hosted` | `off` | Changes only the receiver status that the dashboard and the tray show. `kyberdash web` runs the OTLP receiver either way, unless it is started with `--no-otlp`. |
| `dashboard.port` | `4747` | The loopback port `kyberdash web` listens on. Applies on the next engine restart, not to the running server. |
| Delete old text | `off` | Whether the engine deletes the stored prompt, reply and tool text of sessions with no activity for the days you choose. Set it in the **Settings** drawer or over HTTP. |
| Days to keep text | `14` | How many days of text to keep while deletion is on; `1` to `3650`. |

Over HTTP the same seven settings are `GET /api/kyber/settings` and `PUT /api/kyber/settings`. A change made in one place is the
change every surface sees.

`dashboard.port` takes effect on the next engine start. Startup precedence is an explicit
`--port` for that run, then the `KYBER_DASH_PORT` environment variable, then the persisted `dashboard.port`, then `4747`. When the configured
port is already taken, the start is refused with an error naming the port and the remedy
rather than sliding onto a random port.

### Pricing and per-tool options

The shared settings cover behavior, not prices. Model pricing is bundled with the release and
refreshed by maintainers. Where a source needs a rate that is not bundled — Devin ACU pricing,
today — set it in `~/.kyberdash/config.json` (for example `devin.acuUsdRate`); until it is
set, Devin cost is reported as unpriced rather than as a measured zero. See the
[telemetry inventory](telemetry-inventory.md) for which sources require a rate.

---

## KyberDash MCP (`kw-dash`)

The read-only analytics MCP server is a separate product surface from the Kyber-Weave
documentation server (`kw-docs`). **Setup — engine first, client key `kw-dash`, repository
declaration, and every harness the install guide names — is on the dedicated page
[KyberDash MCP (`kw-dash`) — what it is and how to set it up](mcp.md).** The architecture
guide still holds the tool contract and limits.

### What is (and is not) validated

The stdio shape is verified on every release path: `dash/scripts/sea-mcp-smoke.mjs`
initializes over the SDK client, lists exactly the eight tools, calls
`dash_list_available_analytics_operations` against an isolated fixture engine, then
observes a clean exit — run from both the npm build and the staged single-executable
binary with no checkout and no access to your state (`scripts/release-local.sh` and
`.github/workflows/release.yml` wire it alongside the web smoke). What that proves is the
protocol, the tool list, and the attach-only boundary — not that every host client renders
them.

> **[NOT LIVE-VERIFIED]** No host-client integration (Claude Code/Desktop, Cursor,
> Copilot, or any other MCP host) has been observed against this surface. The SDK smoke
> above is necessary but does not prove every host client works. If you connect one,
> record the product and client versions, one successful question, one
> unavailable-data answer, and the clean disconnect — and never authorize a real-data
> analysis merely to satisfy that check.

## Check the KyberDash version

Three places show the version. They agree when the engine and the surfaces come from the same release:

- **Web dashboard:** open **Settings** in the header. The drawer ends with `KyberDash version <version>`. It is read once, when the drawer opens.
- **Tray:** open the popover and choose **Settings**. The same line sits above **Back**.
- **Terminal:** run `kyberdash --version`.

The tray shows the engine's version, not the version of the tray app bundle. If a surface shows `KyberDash version unknown`, it could not reach the engine, or the engine predates the version route. Update KyberDash, then reopen the surface.

---

## Where KyberDash keeps its data

| Path | Holds |
|---|---|
| `~/.kyberdash/canon.db` | The single canonical store: raw records and every derived table. Rebuildable without re-ingesting. |
| `~/.kyberdash/config.json` | Per-tool options that are not shared settings, such as a pricing rate. |
| `~/.kyberdash/tray.json` | The tray's own record, including the `kyberdashPath` it launches. |

Stored text is kept until you turn on **Delete old text** in Settings and choose the days. Sessions,
token counts and costs always stay — see [ADR 0018](../adr/0018-kyberdash-content-retention-purge.md).

---

## Next steps

- [KyberDash MCP (`kw-dash`)](mcp.md) — register `kyberdash mcp` in every harness you use
- [KyberDash overview](README.md) — the value proposition and the three surfaces
- [Architecture](architecture.md) — ingest, canonical store, analyses, and the display-layer boundary
- [Telemetry inventory](telemetry-inventory.md) — what each harness actually makes available
- [Runbook](runbook.md) — building from source, operating the store, and the test suites
- [Requirements](requirements.md) — the numbered requirements contract
