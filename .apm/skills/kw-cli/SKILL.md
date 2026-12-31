---
name: kw-cli
description: "Use when installing, updating, or configuring the Kyber-Weave CLI or the KyberDash engine: canonical install, update, and configure commands for both products, with flags and exit codes. Do NOT use for authoring governed documents — that is `kw-docs-authoring`."
license: MIT
metadata:
  author: dpalfery
  version: 0.1.0
---

# Installing, updating, and configuring Kyber-Weave and KyberDash

Two products ship from this repository. **Kyber-Weave** is the governance CLI and its
sibling MCP server. **KyberDash** is the telemetry engine behind the terminal report, the
web dashboard, and the tray. Getting either one onto a machine, keeping it current, or
pointing it at a configuration is a set of commands, and those commands are here.

The canonical page is `docs/cli-command-surface.md` — `<docs-root>/cli-command-surface.md`
under the Config Reg, where `<docs-root>` resolves to `docs` in this repository. Read it
before running a verb this skill does not list. It is the authority for the complete flag
and exit-code contract; this skill is the entry point, not a second copy of that page.

If you are here to author or validate governed documents rather than run the products,
stop — that is the `kw-docs-authoring` skill. This skill does not write documentation.

For a first-time setup, use the `kw-onboarding` skill instead: it walks the user through the
doctor, the MCP servers, harness installs, every setting, models, and the Arbiter key, asking
before each change.

## Install

Both binaries install from the same one-liner on macOS and Linux:

```bash
curl -fsSL https://raw.githubusercontent.com/dpalfery/kyber-weave/main/scripts/install.sh | sh
```

It places `kyber-weave`, `kyber-weave-mcp`, and — from releases that publish it —
`kyberdash` in `~/.local/bin`. No .NET runtime and no sudo are needed. On Windows,
download the `.zip` archives from Releases, verify the SHA-256 hash, and extract them
onto `PATH`.

`install.sh` is the only supported user install path. npm, Homebrew, and `dotnet tool`
are **not** supported; do not offer them. See the install decision block and the
unsupported-channel note in `docs/install.md`, and the flag table at
`docs/cli-command-surface.md#installsh-flags`.

## Verify the download

```bash
sha256sum -c SHA256SUMS.txt          # Linux
shasum -a 256 -c SHA256SUMS.txt      # macOS
kyber-weave --version
kyberdash --version
```

The one-liner verifies the checksum itself. For a manual download see
`docs/cli-command-surface.md#verify-the-download` and `docs/install.md`.

## Update

`kyber-weave update` replaces the running Release binaries after SHA-256 verification:
the CLI, the sibling `kyber-weave-mcp`, an installed `kyberdash`, and an installed
KyberDash tray. Tray-only updates go through the KyberDash binary.

```bash
kyber-weave update                      # latest stable, all components
kyber-weave update --release-candidate  # newest release, including RC and -dev tags
kyber-weave update --no-kyberdash       # leave the KyberDash binary alone
kyber-weave update --no-menubar         # leave the tray alone
kyberdash menubar --update              # update the tray alone
```

With a tray installed, `kyber-weave update` quits the tray, stops the engine, updates or relaunches
the tray so it owns a fresh engine, then verifies the engine version and exactly one tray. With no
tray it runs `kyberdash engine ensure --if-running` as before. The verbs it uses:

```bash
kyberdash engine stop                          # exit 0 stopped/not-running, 1 failed
kyberdash engine verify --version <v> [--wait <s>]  # 0 ok, 1 not running, 3 other version, 4 unresponsive, 2 usage
kyberdash menubar --quit | --launch | --running     # 0 or 1; --running needs exactly one tray; unknown option exits 2
```

`engine ensure` fails when the replacement reports the wrong version. The version comes only from
the root `Directory.Build.props`; `KYBERDASH_VERSION` is gone.

`kyber-weave update` does not wrap `install.sh`, and it refuses `dotnet run` and
`dotnet tool` installs. Details: `docs/cli-command-surface.md#update` and the Updating
section of `docs/install.md`.

## Configure

Kyber-Weave reads `.kyber-weave/kyber-weave.yml` at the repository root. The `docs init`
verb scaffolds it along with the catalog and the ontology reference, then deploys the
authoring skill through APM.

```bash
kyber-weave docs init .                       # scaffold config, catalog, ontology; deploy the skill
kyber-weave docs init . --docs-root docs --target agent-skills
```

Older installs register the MCP servers under their former keys. Preview the rename
with `docs mcp-migrate`, then name the harness target to write it. It renames the old
server keys (`kyber-weave`, `kyberdash`, `kyber-weave-arbiter`) to the new ones
(`kw-docs`, `kw-dash`, `kw-arbiter`) in repository-scope configuration.

```bash
kyber-weave docs mcp-migrate [path] [--target <slugs>] [--dry-run]
```

- With no `--target`, it previews and writes nothing.
- A named `--target` writes that file and migrates the `.kyber-weave/kyber-weave.yml`
  declaration. `declaration` is a valid slug for a host with no harness files.
- `--dry-run` reports the same result and writes no bytes and no receipt.
- Exit 0 for a preview, a success, or nothing to do. Exit 1 when any named target was
  refused.
- It changes only an entry it can prove is ours, by old key and launch command. It never
  reads or writes user-scope files such as `~/.claude.json`.

KyberDash shares one settings store across the CLI, the web dashboard, and the tray. The CLI
only reads it. The user changes a setting in the dashboard, or in the tray (all but the port
and the deletion of old text) — never by editing the store directly.

```bash
kyberdash kyber settings
kyberdash kyber settings --json
```

The Kyber-Weave key surface is in `docs/configuration.md`; the initialization walkthrough
is in `docs/docgraph/onboarding.md`. KyberDash install, update, and configure are in
`docs/dash/onboarding.md`. The configure flow for both products is at
`docs/cli-command-surface.md#configure`.

## Check the machine

`kyber-weave doctor` checks a repository's CodeGraph index and docs server, and recommends
machine settings. If the user runs GitHub Copilot CLI it warns, without failing, when
`COPILOT_LARGE_OUTPUT_THRESHOLD_BYTES` is unset or below 32000: Copilot CLI then saves large tool
results to a file instead of showing them to the agent, and agents stop using the code index.
Tell the user to set it themselves in the shell Copilot CLI starts from; never edit their profile.

```bash
export COPILOT_LARGE_OUTPUT_THRESHOLD_BYTES=32000   # PowerShell: $env:COPILOT_LARGE_OUTPUT_THRESHOLD_BYTES = "32000"
```

Details: `docs/docgraph/mcp-runbook.md#the-copilot-cli-large-output-limit`.

## Where the full surface lives

Every entry below is a section of `docs/cli-command-surface.md`. Follow the anchor rather
than re-deriving a flag.

| Need | Anchor |
|---|---|
| Canonical install, verify, update, and configure flows for both products | `docs/cli-command-surface.md#canonical-flows` |
| Copy-ready command sequences for an agent | `docs/cli-command-surface.md#command-sequences-for-agents` |
| Every `kyber-weave` branch, verb, and flag | `docs/cli-command-surface.md#kyber-weave-reference` |
| Every `kyberdash` verb and flag | `docs/cli-command-surface.md#kyberdash-reference` |
| Exit-code contract for both binaries | `docs/cli-command-surface.md#exit-codes` |
| `install.sh` flags and environment variables | `docs/cli-command-surface.md#installsh-flags` |

## Example

A user asks which port the KyberDash dashboard uses. The answer is one verb, not a file
read. To change the port, send the user to the dashboard's settings:

```bash
kyberdash kyber settings
```

A user asks to take a new Kyber-Weave release without touching KyberDash:

```bash
kyber-weave update --no-kyberdash
```

## Never

- **ALWAYS** read the owning page before running a verb this skill does not list; do not
  invent a flag or a subcommand.
- **NEVER** offer npm, Homebrew, or `dotnet tool` as an install path for either product —
  `install.sh` is the only supported user path.
- **NEVER** edit KyberDash's settings store by hand; the user changes a setting in the
  dashboard, or in the tray, which has no control for the port or the deletion of old text.
- **NEVER** author, rewrite, or validate governed documentation from this skill — that is
  the `kw-docs-authoring` skill.
