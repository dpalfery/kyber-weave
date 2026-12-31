---
id: install
title: Installing Kyber-Weave
doc-type: runbook
status: current
component: Distribution
owner: dpalfery
last-reviewed: 2026-12-31
---

# Installing Kyber-Weave

Kyber-Weave ships as **self-contained platform binaries**. There is no .NET runtime to
install and no SDK requirement.

```bash
curl -fsSL https://raw.githubusercontent.com/dpalfery/kyber-weave/main/scripts/install.sh | sh
```

This installs the **latest stable release tag** to `~/.local/bin` without sudo, placing up to
four binaries on your PATH:

| Binary | Purpose |
|---|---|
| `kyber-weave` | The CLI — [docs](docgraph/governance.md), [skill](context-hygiene/skills.md), [agent](context-hygiene/agents.md), and [squad](kyber-squad/onboarding.md) commands |
| `kyber-weave-mcp` | The [MCP server](docgraph/mcp-runbook.md) that serves documentation to an agent |
| `kyber-weave-arbiter` | The [Kyber Arbiter](kyber-arbiter/runbook.md) hook binary that gates Squad delegations and review fan-out |
| `kyberdash` | [KyberDash](dash/README.md) — token, cost, and context observability across agentic coding harnesses ([runbook](dash/runbook.md)) |

`kyber-weave-arbiter` installs from releases at or above its version floor, and
`kyberdash` only from releases that publish it — see
[the version floors](#kyberdash-and-the-version-floor).

Make sure `~/.local/bin` is on your PATH:

```bash
export PATH="$HOME/.local/bin:$PATH"
```

## Which product, and which install path

Two products ship from this repository, and the same installer places both. Choose by what
you are trying to do:

| Product | What it is | Start with |
|---|---|---|
| **Kyber-Weave** | The `kyber-weave` CLI and `kyber-weave-mcp` server: documentation governance, skill and agent linting, multi-harness deployment, and CI diagnostics. | This page |
| **KyberDash** | The `kyberdash` binary: local token, cost, and context observability across coding harnesses. | [KyberDash adoption guide](dash/onboarding.md) |

There is one documented first-install path per platform; the KyberDash tray is a
post-install add-on, not a peer path. Everything else is deliberately unsupported:

| Path | Platform | How |
|---|---|---|
| Installer script (**the documented path**) | Linux, macOS | the one-liner above |
| Release `.zip` | Windows | [download and verify](#verifying-a-download) |
| KyberDash tray (post-install add-on) | macOS, Windows | `kyberdash menubar`, or `install.sh --with-menubar` on macOS |

After installing, run [Verify](#verify), then read [Updating](#updating). For a guided setup
of a machine and a repository, deploy the squad for your harness
(`kyber-weave squad install --global --target <harness>`), then ask your agent to run the
`kw-onboarding` skill: it runs the doctor, wires the docs and code-index MCP servers, installs
the squad and Arbiter hooks for the harnesses you choose, and walks the settings with you
([Kyber-Squad adoption guide](kyber-squad/onboarding.md)). Configuration
splits the same way as the products: [Configuration](configuration.md) for Kyber-Weave, and
[KyberDash configure](dash/onboarding.md#configure) for KyberDash.

## Install channels that are not supported

Only the paths in the table above are supported. The rest are stated here so that
"unsupported" is distinguishable from "undocumented":

- **npm.** The `npm/` wrapper in the repository (`@dpalfery/kyber-weave`) is in-tree for
  local experiments and manual packaging; the release workflow does not publish it, and it
  does not carry KyberDash. There is no public npm package for `kyberdash` either
  (`npm view kyberdash` returns 404), so there is no `npm install` path for either product.
- **Homebrew.** The in-tree `homebrew/` formula is unpublished for the same reason. There is
  no `brew install` path.
- **`dotnet tool`.** Tool packages are published, when they are, to **GitHub Packages** — an
  authenticated registry — for maintainers and .NET specialists, not for installing
  Kyber-Weave on a fresh machine. `kyber-weave update` also refuses `dotnet run` and
  `dotnet tool` installs. See [Other published artifacts](distribution.md#other-published-artifacts)
  for the maintainer view.

The supported path remains `scripts/install.sh`, or the Windows `.zip` from
[Releases](https://github.com/dpalfery/kyber-weave/releases).

## Options

| Flag | Environment variable | Effect |
|---|---|---|
| `--version <v>` | `KYBER_WEAVE_VERSION` | Install a specific release (e.g. `0.1.1` or `0.2.0-rc.1`) instead of latest |
| `--prerelease` | `KYBER_WEAVE_PRERELEASE=1` | Resolve and install candidate/pre-release builds (e.g. `v*-rc.*`, `v*-dev.*`) |
| `--install-dir <d>` | `KYBER_WEAVE_INSTALL_DIR` | Target directory (default `~/.local/bin`) |
| `--no-mcp` | `KYBER_WEAVE_NO_MCP=1` | CLI only; skip the MCP server |
| `--no-arbiter` | `KYBER_WEAVE_NO_ARBITER=1` | CLI + MCP; skip the Arbiter hook binary |
| `--no-kyberdash` | `KYBER_WEAVE_NO_KYBERDASH=1` | CLI + MCP; skip the KyberDash binary |
| `--with-menubar` | `KYBER_WEAVE_WITH_MENUBAR=1` | macOS only; also install the signed menubar app to `~/Applications` after verifying its SHA-256 and code signature |
| — | `KYBER_WEAVE_RELEASE_ORIGIN` | Install from a loopback stand-in instead of GitHub. Unset keeps the GitHub release roots |

`KYBER_WEAVE_RELEASE_ORIGIN` has no flag. `scripts/install.sh` reads it. A legal origin is only `http` or
`https`, with no userinfo, and host `127.0.0.1`, `localhost`, or `[::1]`, with an optional
port. Every other value is rejected, including other `127.*` addresses. While an `http`
override is active, curl uses `--proto '=http,https'` and keeps `--proto-redir '=https'`.
An `http` origin refuses wget. An `https` loopback origin keeps
`curl --proto '=https' --proto-redir '=https'` and `wget --https-only`. Unset configuration
still refuses any URL that is not HTTPS. A non-loopback value is rejected before a
download, so it installs nothing and does not fetch a non-HTTPS URL.

Pinning a specific version or install directory:

```bash
curl -fsSL https://raw.githubusercontent.com/dpalfery/kyber-weave/main/scripts/install.sh \
  | sh -s -- --version 0.1.1 --install-dir /usr/local/bin
```

Installing the latest pre-release (Release Candidate or development build):

```bash
# Using CLI flag
curl -fsSL https://raw.githubusercontent.com/dpalfery/kyber-weave/main/scripts/install.sh \
  | sh -s -- --prerelease

# Using environment variable
curl -fsSL https://raw.githubusercontent.com/dpalfery/kyber-weave/main/scripts/install.sh \
  | KYBER_WEAVE_PRERELEASE=1 sh
```

## What the script does

1. Detects your OS and architecture and picks the matching RID
2. Resolves the latest stable release tag (or newest pre-release tag when `--prerelease` is active), unless `--version` pinned an explicit version
3. Downloads `SHA256SUMS.txt` and each binary archive over HTTPS, following HTTPS-only redirects. A legal `KYBER_WEAVE_RELEASE_ORIGIN` is the only case that may start on plain HTTP, and redirects stay HTTPS-only
4. **Verifies every binary against its published checksum** before installing
5. Extracts into the install directory

A checksum mismatch aborts the install. The script never needs sudo when installing to the
default location.

## KyberDash and the version floor

KyberDash compiles from `dash/server/` as a self-contained single-file `.NET 10` executable,
preserving its historical `kyberdash-<rid>` archive names for compatibility with existing installers —
`darwin-x64` and `darwin-arm64` where the CLI/MCP binaries use `osx-x64` and `osx-arm64`. The
script maps your platform to both names and verifies every archive against the same
`SHA256SUMS.txt`.

`kyberdash-<rid>` assets first appear in **0.1.7-rc.9**. Releases before that publish none, so
the script checks the resolved version against that floor and installs the CLI and MCP alone
when it is not met:

```
kyber-weave: release 0.1.6 predates KyberDash (first published in 0.1.7-rc.9); skipping kyberdash
```

This is why the floor exists rather than an unconditional download: `install.sh` is served
unversioned from the default branch and has to stay installable against every tag it can
resolve. All archives are verified before any binary is placed, so one missing asset would
otherwise abort the whole install and leave you with no CLI either.

Until 0.1.7 is promoted to stable, reach KyberDash with `--prerelease`:

```bash
curl -fsSL https://raw.githubusercontent.com/dpalfery/kyber-weave/main/scripts/install.sh \
  | sh -s -- --prerelease
```

`kyberdash --version` reports the KyberDash product version (for example `0.9.23`), not the
Kyber-Weave release tag it shipped in. The two version lines are independent.

The Arbiter has its own floor on the same pattern: `kyber-weave-arbiter-<rid>` assets first
appear in **0.1.7-rc.17**. Releases before that publish none, so the script installs the CLI
and MCP alone when it is not met. `kyber-weave-arbiter --version` prints
`kyber-weave-arbiter <semver>`; `squad doctor` and `arbiter doctor` probe it. The Arbiter
install command defaults to global scope, records the target in `arbiter.global.targets` in
`~/.kyber-weave/kyber-weave.yml`, and keeps project scope as the opt-in path with
`--project` and `--path` (project only). See [distribution](distribution.md#per-asset-version-floors)
for the shared mechanism.

## The KyberDash tray

KyberDash ships a macOS and Windows tray as its own release asset, from `0.1.7-rc.13`. The
tray is a display layer over the same engine as the CLI and the browser dashboard, so
install it only after `kyberdash` is on your PATH:

```bash
kyberdash menubar            # download, verify, install, and launch the tray
```

On macOS you can fold the tray into the initial install with `--with-menubar`, which
downloads the signed app, verifies its SHA-256 and its code signature, and places it in
`~/Applications`:

```bash
curl -fsSL https://raw.githubusercontent.com/dpalfery/kyber-weave/main/scripts/install.sh \
  | sh -s -- --prerelease --with-menubar
```

`--with-menubar` is macOS only, and it cannot be combined with `--no-kyberdash`: the tray is
installed by the `kyberdash` binary itself, so skipping that binary would leave nothing to run
it. On Linux, `kyberdash menubar` exits `1` — the tray ships for macOS and Windows only. For
the rest of the tray flow, see [Install the tray](dash/onboarding.md#install-the-tray) in the
KyberDash adoption guide.

## Supported platforms

`linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64` — and for KyberDash, the same platforms
under Node's names: `linux-x64`, `linux-arm64`, `darwin-x64`, `darwin-arm64`.

Windows binaries (`win-x64`) are published on the release, but the install script does not
handle `.zip` extraction — download the asset from
[Releases](https://github.com/dpalfery/kyber-weave/releases) and place it on your PATH
manually. After that, `kyber-weave update` replaces the Windows binaries in place.

## Verifying a download

Every release publishes `SHA256SUMS.txt`, a manifest of SHA-256 hashes for all assets.
Verify any downloaded archive or installer before extracting or running it.

**Windows PowerShell:**

Run from the directory containing your downloaded files and `SHA256SUMS.txt`. To verify a single file:

```powershell
$name = "kyber-weave-win-x64.zip"
$expected = (Get-Content SHA256SUMS.txt | Select-String -SimpleMatch $name) -split '  ' | Select-Object -First 1
$hash = (Get-FileHash $name -Algorithm SHA256).Hash
if ($hash -eq $expected) { Write-Host "OK: $name" } else { Write-Host "FAILED: $name" }
```

To verify all downloaded files at once (skipping missing ones, like `--ignore-missing` in bash):

```powershell
(Get-Content SHA256SUMS.txt) | foreach {
    $parts = $_ -split '  '
    $name = $parts[1]
    if (Test-Path $name) {
        $hash = (Get-FileHash $name -Algorithm SHA256).Hash
        if ($hash -eq $parts[0]) { Write-Host "OK: $name" } else { Write-Host "FAILED: $name" }
    }
}
```

**macOS and Linux:**

Run from the directory containing your downloaded files and `SHA256SUMS.txt`. On macOS, use `shasum`:

```bash
shasum -a 256 --ignore-missing -c SHA256SUMS.txt
```

On Linux, use `sha256sum`:

```bash
sha256sum --ignore-missing -c SHA256SUMS.txt
```

The `--ignore-missing` flag allows you to verify a subset of files if you downloaded
only some of the release assets. A mismatch causes the command to exit with a non-zero
status and print a `FAILED` line.

## The SBOM: what each release ships

Every release publishes `kyber-weave-sbom-<version>.cdx.json` — a **Software Bill of
Materials** in [CycloneDX](https://cyclonedx.org/) JSON, format version 1.6 — plus
one per-artifact SBOM per published archive (`<archive-stem>.cdx.json`, 20 in
total). Both shapes are CycloneDX 1.6. The aggregate is a machine-readable
inventory of the third-party components the release depends on, across
the three ecosystems this repository ships; each per-artifact SBOM is a
byte-level file inventory of one archive:

| Ecosystem | What the aggregate SBOM covers | Where it comes from |
|---|---|---|
| .NET (NuGet) | `KyberWeave.Cli`, `KyberWeave.Mcp`, `KyberWeave.Core` | the resolved `*.deps.json` of a throwaway publish |
| Node (npm) | KyberDash, the web dashboard, the tray UI, the npm wrapper | `package-lock.json` |
| Rust (Cargo) | the KyberDash tray | `Cargo.lock` |

The aggregate exists so that the inventory can be fed to a vulnerability scanner
or a licence audit without unpacking every binary. The per-artifact SBOMs exist
so that each archive's shipped bytes are listed even where no package cataloger
can read a runtime closure. See
[issue #383](https://github.com/dpalfery/kyber-weave/issues/383) for the
aggregate rationale and
[issue #417](https://github.com/dpalfery/kyber-weave/issues/417) for the
per-artifact follow-up.

### Per-artifact SBOMs

Each published archive ships beside a sibling named by stripping its archive
suffix and appending `.cdx.json` (`artifact_sbom_name` in
`scripts/syft-bootstrap.sh`, so the generator and the checksum manifest share
one mapping): `kyber-weave-linux-x64.tar.gz` →
`kyber-weave-linux-x64.cdx.json`, `kyberdash-tray-win-x64-setup.exe` →
`kyberdash-tray-win-x64-setup.cdx.json`, `kyber-squad-<version>.zip` →
`kyber-squad-<version>.cdx.json`. The aggregate keeps its versioned name and is
built by `scripts/generate-sbom.sh` instead.

Each one is produced by unpacking its archive into a throwaway directory and
scanning the extracted tree with the pinned Syft (`scripts/generate-artifact-sboms.sh`,
Syft 1.55.0 via `scripts/syft-bootstrap.sh`) with the file cataloger enabled
(`SYFT_FILE_METADATA_SELECTION=all`), so every shipped byte is listed as a file
component even when no lockfile or binary cataloger fires.

What a per-artifact SBOM covers is exactly that file list: which bytes shipped
in that archive. What it does not cover is the runtime closure those bytes may
hide. A single-file .NET publish folds its dependency closure into the
executable, a single-file .NET publish folds its dependency closure (and for `kyberdash-*`
the packed `web.json` dashboard) into the executable, and
a Tauri bundle/installer is an opaque binary — none of them leaves anything for
a package cataloger to read. Those archives therefore carry a loud
`kyber-weave:sbom:not-measured` marker rather than a quietly incomplete package
list:

- `kyber-weave-*` / `kyber-weave-mcp-*` / `kyber-weave-arbiter-*` / `kyberdash-*` — `dotnet-single-file`,
  carrying **both** the file catalogue entry **and** the not-measured marker: the bytes are
  listed, and the document states that runtime coverage was not measurable
- `kyberdash-tray-*` — `tauri-bundle`
- `kyber-squad-*.zip` — no marker: a skill bundle's file list *is* its content,
  with no hidden runtime closure to disclaim

### Verifying the SBOM

The aggregate SBOM and every per-artifact SBOM are listed in `SHA256SUMS.txt`
like every other asset, so the same command that verifies the binaries verifies
them — there is nothing extra to download or trust:

```bash
sha256sum --ignore-missing -c SHA256SUMS.txt
```

### Verifying SBOM attestations

Every SBOM is attested at release time with its archive as the subject and the
SBOM as the predicate (`actions/attest` in SBOM mode, predicate type
`https://cyclonedx.org/bom`). To verify that a downloaded archive is the one
its SBOM was attested against:

```bash
gh attestation verify <archive> -R dpalfery/kyber-weave --predicate-type https://cyclonedx.org/bom
```

For example:

```bash
gh attestation verify kyber-weave-linux-x64.tar.gz -R dpalfery/kyber-weave --predicate-type https://cyclonedx.org/bom
```

The aggregate SBOM is attested once against all archives; each per-artifact
SBOM is attested against its own archive. See
[the SBOM asset](distribution.md#the-sbom-asset) for the maintainer view.

### Verifying build provenance

Every published archive also carries a signed SLSA build-provenance attestation,
minted by the same release job (`actions/attest` in provenance mode, predicate
type `https://slsa.dev/provenance/v1`). It binds the archive to this
repository's release workflow — that the bytes were built there, from that
workflow run — without making any claim about what is inside them:

```bash
gh attestation verify <archive> -R dpalfery/kyber-weave --predicate-type https://slsa.dev/provenance/v1
```

For example:

```bash
gh attestation verify kyber-weave-linux-x64.tar.gz -R dpalfery/kyber-weave --predicate-type https://slsa.dev/provenance/v1
```

The two predicates are not interchangeable: the SBOM check pins
`https://cyclonedx.org/bom` and the provenance check pins
`https://slsa.dev/provenance/v1`, so neither can be satisfied by the other
attestation. A re-run of a release that publishes nothing new verifies both
against the published archives — see
[Re-running a release](distribution.md#re-running-a-release-the-chain-receipt).

### What the SBOMs do and do not tell you

The aggregate SBOM is a dependency inventory, not a statement about what is
running on your machine, and not a scan of the published archives. Four limits
are worth stating plainly.

- **It describes the repository's dependency closure, not any individual RID's binary.**
  Every asset in a release is built from the same locked dependency set, so the closure
  is the same for all of them — but this is an inventory of the inputs, not a
  measurement of the bytes inside an archive.
- **The embedded .NET runtime is not in it.** The shipped `kyber-weave` and
  `kyber-weave-mcp` binaries are self-contained: they embed the entire .NET runtime,
  which is the single largest component of what actually ships. The SBOM is built from
  a *framework-dependent* publish, because that is what produces the readable
  dependency manifest, and a framework-dependent manifest lists NuGet packages only.
  The .NET runtime therefore does not appear as a component.
- **The embedded Node runtime is not in it either.** `kyberdash` is a Node
  single-executable, and the runtime is a platform input rather than an npm
  dependency.
- **Test-only dependencies are not in it.** The SBOM covers what the release ships,
  not the test suite.

So: the aggregate SBOM answers *"which third-party libraries does this release depend on?"*.
A per-artifact SBOM answers *"which files are in this archive?"* — and states
plainly, via `kyber-weave:sbom:not-measured`, where the embedded runtime it
cannot measure begins. Neither answers *"what is running on your machine?"*.
For the runtimes themselves, the file inventory is the provenance; the runtime
closure remains not-measured by design.

## Windows: unsigned binaries and SmartScreen

The Windows tray installer (`kyberdash-tray-win-x64-setup.exe`) and all Windows `.exe`
files inside release archives (`kyber-weave`, `kyber-weave-mcp`, `kyber-weave-arbiter`, and
`kyberdash` in
`win-x64` archives) are **not Authenticode-signed**. Signing has been deferred
([issue #132](https://github.com/dpalfery/kyber-weave/issues/132)); see
[Code signing status](distribution.md#code-signing-status) for the rationale and integrity
model.

### SmartScreen warning and **More info -> Run anyway**

When you run an unsigned Windows `.exe`, SmartScreen typically displays **"Windows protected
your PC"**. To proceed:

1. Click **More info** to expand the prompt.
2. Click **Run anyway** at the bottom of the expanded panel.

This is normal for unsigned binaries downloaded from the internet. SmartScreen reputation is
tracked per file, so binaries from a new release will typically warn again. Verifying the
SHA-256 hash first (see [Verifying a download](#verifying-a-download) above) confirms the
binary is intact and matches the published manifest.

### Mark-of-the-Web and extracted `.exe` files

When you extract a `.zip` file containing Windows binaries on NTFS, Windows marks the
extracted files with the "Mark-of-the-Web" (MOTW) attribute to indicate they came from
an untrusted source. This causes SmartScreen to show the warning above on first run.

To remove the MOTW attribute:

- **In File Explorer**: Right-click the `.exe` file, select **Properties**, check
  **Unblock** at the bottom of the **General** tab, and click **Apply**.
- **In PowerShell**:
  ```powershell
  Unblock-File -Path "path\to\kyber-weave.exe"
  ```

### Automated verification

If you use `kyberdash menubar` to install the tray, it verifies the SHA-256 hash of the
installer and confirms its code signature on macOS before running it. Manual downloads
from [Releases](https://github.com/dpalfery/kyber-weave/releases) have no built-in
verification; hash verification is your responsibility.

## Verify

Verify the installation and output the build-stamped binary version:

```bash
kyber-weave --version
# or short flag
kyber-weave -v
```

Output is exactly `kyber-weave <version>`, with no build metadata. Example: `kyber-weave 0.2.0-rc.1`.

Verify the MCP server binary version:

```bash
kyber-weave-mcp --version
# or short flag
kyber-weave-mcp -v
```

Verify the Arbiter hook binary, when it was installed:

```bash
kyber-weave-arbiter --version
```

Verify KyberDash, when it was installed:

```bash
kyberdash --version
```

View CLI general help:

```bash
kyber-weave --help
```

## Updating

`kyber-weave update` replaces the running CLI, the sibling `kyber-weave-mcp`, an installed
`kyber-weave-arbiter`, and an
installed `kyberdash` in the same directory from GitHub Release assets, after verifying
SHA-256 against `SHA256SUMS.txt`. It is the self-update path for binaries installed by this
script (or placed from a Release by hand). It refuses `dotnet run` and `dotnet tool` installs.

```bash
kyber-weave update                    # latest stable Release
kyber-weave update --release-candidate  # newest listed Release, including -rc and -dev
kyber-weave update 0.2.0              # pin a tag (leading v is optional)
kyber-weave update --no-mcp           # CLI only
kyber-weave update --no-arbiter       # leave an installed arbiter unchanged
kyber-weave update --no-kyberdash     # leave an installed kyberdash unchanged
kyber-weave update --no-menubar       # leave an installed KyberDash tray unchanged
kyber-weave update --no-restart       # replace binaries; do not restart the KyberDash engine or tray
```

When a KyberDash binary is installed, `kyber-weave update` finishes the KyberDash side in the same
run, with no second command:

- **Engine and tray, tray installed.** The tray owns the engine, so the update restarts the tray
  rather than starting a detached engine. It runs `kyberdash menubar --quit`, `kyberdash engine stop`,
  then `kyberdash menubar --update --version <v>` (or `kyberdash menubar --launch` when the tray is
  already current), so the relaunched tray starts and owns a fresh engine. It then checks, with
  `kyberdash engine verify --version <v> --wait 60` and `kyberdash menubar --running`, that the engine
  reports the new version and exactly one tray runs. A release that did not change still restarts a
  running tray whose engine is down or on another version; with no tray running, nothing is started.
  If a step fails after the quit, the message says the tray and engine are stopped and names the
  command that starts them again (`kyberdash menubar --launch`, or `kyberdash menubar --update
  --version <v>` when the tray update failed).
- **Engine, no tray.** With no tray recorded (or `--no-menubar`), it runs `kyberdash engine ensure
  --if-running`. A live engine of another version is replaced by the new one, and the replacement
  must report the expected version or the step fails. When no engine is running, nothing starts.
  A `kyberdash` that predates the new verbs gets this path too, with `menubar --update` when due.
- **Capture plugins.** **As of 2026-12-31 this step installs and upgrades nothing**: the verb it runs only
  reports the plugin's path ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696), [issue 697](https://github.com/dpalfery/kyber-weave/issues/697)). The next two items describe the design.
- **OpenCode capture plugin.** It runs `kyberdash kyber capture plugin install --harness opencode
  --preserve --if-installed`. An installed plugin is upgraded. A plugin you never installed is not
  added. An edited plugin file is kept with a warning.
- **Factory capture plugin.** It runs `kyberdash kyber capture plugin install --harness factory
  --preserve --if-installed`. An installed plugin tree is upgraded; one you never installed
  is not added. An edited plugin tree is kept with a warning. The step relays KyberDash's
  own Factory lines, including the consent reminder: `factory: the prompt text is captured only
  after the content consent is turned on: kyberdash kyber capture plugin consent --harness factory --on`.
  The update never turns the Factory content consent on — the prompt text stays uncaptured until
  you run that verb yourself or edit `~/.kyberdash/factory-plugin.json`.

`--no-restart` skips the engine and tray steps. The plugin step still runs when the plugin is
installed. `--no-kyberdash` skips all three. A failed step is reported by name and does not roll back
the binaries. In the design, when the plugin file changed, the output says: `OpenCode 2.x picks up the capture plugin for new
sessions; if KyberDash shows no new OpenCode sessions, restart OpenCode.` Today the plugin step changes no file and never
prints that line. KyberDash cannot restart OpenCode itself.

Update the tray directly with:

```bash
kyberdash menubar --update
```

The tray and engine report the release version, taken from the repository's single
`Directory.Build.props` version (the `KYBERDASH_VERSION` override no longer exists), so the
tray's Settings shows the same version as `kyber-weave --version`.

KyberDash is **replaced, never introduced**: update touches `kyberdash` only when it already
sits beside the CLI. The Arbiter follows the same rule: update replaces an installed
arbiter and reports an absent one rather than creating it. After replacing binaries, update
also re-renders the arbiter hooks/scripts for global targets registered under `arbiter.global.targets` in `~/.kyber-weave/kyber-weave.yml` and for each registered project with `arbiter.enabled`
(reusing the Squad update path); `--no-arbiter` or an absent arbiter skips the re-render. The re-render
runs in the new release after the swap, so it writes the hook source that release ships, not the source of
the release you updated from.
`--no-kyberdash` at install time is an opt-out that update respects, and
a machine that installed before KyberDash existed never chose to run it. Both skips are
logged. To add it later, re-run `install.sh`. Updating to a release below the version floor
leaves `kyberdash` alone for the same reason the install skips it.

`--release-candidate` matches `install.sh --prerelease`: it reads the GitHub Releases
list (not `/releases/latest`) and takes the newest non-draft tag. Do not combine it with
a pinned version — pin the candidate tag instead (`kyber-weave update 0.2.0-rc.1`).

**If an update ends with an error after the binaries were installed.** The message begins with
`kyber-weave <version> is installed, but ...`, which means the binaries are already updated and only the
final steps did not finish. Run `kyber-weave update <version>` with the version you are on (for example
`kyber-weave update 0.1.8-rc.21`) to finish them. That pinned run takes the "already on" path and finishes the
post-update steps. It re-renders the hooks when the KyberDash steps succeed, because a failed engine step ends
the run before the hook refresh. Do not use bare `kyber-weave update` for this: it resolves the latest stable
release, not the build you run, so on a pre-release build it can install an older stable release that predates
`--finish-update`. A hook warning `warning: arbiter hooks were not refreshed: ...` exits 0 and says the same
thing. If you updated from a build older than this change, its own updater can show
`Could not load file or assembly` once. The binaries are installed; run `kyber-weave update <version>` with
that same version once more.

Global `kyber-weave --version` still prints the running binary; pinning is a positional
argument so the two do not collide.

## Upgrading

### On-demand skills that no longer ship

Kyber-Weave no longer ships the on-demand skills the standard templates used to list:
`aws-cli-queries`, `azure-resource-inspection`, `dotnet-build-diagnostics`, `go-gates`,
`maui-environment-doctor`, `pylance-tooling`, `rust-cross-build`, `sql-server-reference` and
`tauri-v2-reference`. The templates now state that guidance. If a `<name>.skills.yml` of yours
still lists one and you have no skill of that name in `standards/skills/`, `docs validate` warns
(`KW-DOC-SKILL-008`). Run `kyber-weave docs standards diff` to see the added text, then remove the
name. A copy `docs init` placed in your repository is yours: nothing deletes it, and it still loads.

### Retired skills

These thirteen skills were renamed to start with `kw-`; the other skills Kyber-Squad installs keep
their names for now. There is no alias: `squad update` deploys the new name and deletes the old copy
unless you edited it. `squad doctor` names any that remain, except five common names, listed below the
table, which it reports only from a deployment receipt.

| Old name | New name |
|---|---|
| `app-docs-standard` | `kw-app-docs-standard` |
| `architecture-decision-record` | `kw-architecture-decision-record` |
| `codegraph` | `kw-codegraph` |
| `create-pull-request` | `kw-create-pull-request` |
| `kyber-docs-authoring` | `kw-docs-authoring` |
| `kyber-docs-integrity-review` | `kw-docs-integrity-review` |
| `kyber-docs-onboarding-and-assessment` | `kw-docs-onboarding` |
| `kyber-weave-cli` | `kw-cli` |
| `kyber-weave-model-profile` | `kw-model-profile` |
| `review-council` | `kw-review-council` |
| `security-review` | `kw-security-review` |
| `setup-dev-environment` | `kw-setup-dev-environment` |
| `spec-conductor` | `kw-spec-conductor` |

For `architecture-decision-record`, `codegraph`, `create-pull-request`, `security-review` and
`setup-dev-environment`, other tools and your own repository may use the same name, so
`squad doctor` reports them only where a deployment receipt shows Squad installed them.

Earlier releases renamed `kyber-weave-docs` (now `kw-docs-authoring`) and
`doc-corpus-integrity-review` (now `kw-docs-integrity-review`), and moved the Squad
`second-brain` skill to Kyber-Docs (now `kw-docs-onboarding`)
(deployed by `docs init`, and by `kyber-weave squad install` and `squad update`). The old copies keep working, so the upgrade is cleanup,
not repair — but remove them so the stale copy is not the one an agent finds.

APM prunes a retired skill only when a lockfile records the install. That
lockfile-gated pruning was observed on both 0.28.0 and 0.35.0: with a lockfile
present, a plain `apm install` pruned the stale directory; without a lockfile,
both versions left it standing. No version gate is encoded — neither a minimum
APM version nor a "this version never prunes" rule — because none was observed.
If the stale directory is still there after the deploy step, delete it by hand.

Kyber-Docs skills (default `agent-skills` target, `.agents/skills/` root):

```bash
rm -rf ".agents/skills/kyber-weave-docs" ".agents/skills/doc-corpus-integrity-review"
kyber-weave docs init .   # deploys kw-docs-authoring, kw-docs-integrity-review, kw-docs-onboarding
```

For a `claude` target the roots are `.claude/skills/kyber-weave-docs` and
`.claude/skills/doc-corpus-integrity-review`; the `rm -rf` shape is the same.
`docs init` warns when a retired directory is still present after the deploy
step and prints the exact removal command.

Squad `second-brain` (retired from `products/kyber-squad/`):

```bash
rm -rf ".claude/skills/second-brain" ".agents/skills/second-brain"
kyber-weave squad update   # reconcile the receipt once the stale directory is gone
```

The nine technology skills — `csharp-dev`, `dal-dev`, `maui-dev`, `typescript-dev`,
`rust-dev`, `python-dev`, `go-dev`, `github-devops` and `csp-security` — were retired the
same way: their rules moved into the Kyber Squad standards templates (`github-devops`
split across `github-actions` and `csharp`; `csp-security` moved into `csharp`).
`squad update` deletes a receipt-owned copy that is unchanged, but keeps one you edited
and never removes one no receipt owns. Delete the stale directory under the skills root
that holds it — `~/.claude/skills/csharp-dev` for a user-level Claude deployment, for
example — then run `kyber-weave squad update` again.

```bash
rm -rf ~/.claude/skills/csharp-dev
kyber-weave squad update
```

`kyber-weave squad doctor` warns about a stale directory for every retired skill, in a
project skills root or in a target's user-level skills directory, and about a project or
global deployment receipt that still claims its files; in every case it prints the
delete-then-`squad update` steps. For `second-brain` it points at the Kyber-Docs skills
(`kw-docs-*`, see `kw-docs-onboarding`). For a retired technology
skill it names the standards template whose rules replaced it (the nine above), which a
worker receives through `docs_get_coding_standard_for_technology`; a repository adopts
one with `kyber-weave docs init . --standards <tech>`.

It also warns (`KW-SQUAD-SHADOW-001`, exit code unchanged) when a skill folder the repository keeps
for itself, in any location a renderer writes skills to (`.agents/skills`, `.github/skills`,
`.claude/skills`, ...), has the same name as an installed squad skill but different content. Workers
may load that project copy instead of the installed one. The warning names both paths; delete the
project copy, or re-run `squad install` for the project. A copy that differs only in frontmatter or
line endings is not reported.

### Renamed MCP servers and tools

**This is a breaking change.** The three MCP servers are configured under new keys, and their
nineteen tools are renamed to say what they do. Nothing about a launch changed, so an old wiring
still starts a server — it starts one the repository no longer declares. The recommended release
is a **minor** tag: the automatic version bump is patch-only, and a patch tag would understate
what an operator has to do.

#### Which MCP server answers which question

Documentation lookup tools and KyberDash analytics are **different servers**. Do not wire one
when you mean the other.

| Client key | Launch | Answers |
|---|---|---|
| `kw-docs` | `kyber-weave-mcp --repo-root <repo>` | Governed documentation for a repository — [DocGraph MCP runbook](docgraph/mcp-runbook.md) |
| `kw-dash` | `kyberdash mcp` | Read-only KyberDash analytics against a **running** engine — [KyberDash MCP setup](dash/mcp.md) |
| `kw-arbiter` | `kyber-weave-arbiter serve` | Arbiter gates when enabled — [Kyber Arbiter](kyber-arbiter/README.md) |

Prerequisite for `kw-dash`: run `kyberdash web --no-open` before `kyberdash mcp` can attach.

| Old server key | New server key | Executable (unchanged) |
|---|---|---|
| `kyber-weave` | `kw-docs` | `kyber-weave-mcp` |
| `kyberdash` | `kw-dash` | `kyberdash mcp` |
| `kyber-weave-arbiter` | `kw-arbiter` | `kyber-weave-arbiter serve` |

The executables, the CLI commands, KyberDash's operation strings and its `/api/kyber/analytics/*`
routes, every `KW-*` rule id, and every `doctor` check id are unchanged. MCP `serverInfo` still
reports `kyber-weave-mcp`, `kyber-weave-arbiter` and `kyberdash-analytics`.

**kw-docs** — eight tools:

| Old tool name | New tool name |
|---|---|
| `docs_explore` | `docs_answer_question_from_repo_documentation` |
| `docs_for_symbol` | `docs_find_documents_citing_code_symbol` |
| `docs_glossary` | `docs_look_up_glossary_term_definition` |
| `docs_analysis_candidates` | `docs_find_duplicates_conflicts_ambiguous_terms` |
| `docs_validate` | `docs_validate_governed_document_schema` |
| `docs_drift` | `docs_detect_drift_between_documents_and_code` |
| `docs_status` | `docs_get_source_repository_and_revision` |
| `agent_coding_standards` | `docs_get_coding_standard_for_technology` |

**kw-arbiter** — renamed tools (the server now exposes five, listed in the Arbiter architecture):

| Old tool name | New tool name |
|---|---|
| `arbiter_evaluate` | `arbiter_evaluate_agent_dispatch_or_return` |
| `arbiter_rules` | `arbiter_list_effective_rules_by_trigger` |
| `arbiter_status` | `arbiter_check_configuration_and_key_readiness` |

**kw-dash** — eight tools:

| Old tool name | New tool name |
|---|---|
| `dash_status` | `dash_list_available_analytics_operations` |
| `dash_catalog` | `dash_list_queryable_metrics_dimensions_limits` |
| `dash_query` | `dash_query_session_cost_tokens_and_duration` |
| `dash_search_sessions` | `dash_search_sessions_by_text_and_scope` |
| `dash_inspect` | `dash_read_captured_run_session_or_turn_context` |
| `dash_findings` | `dash_list_detected_context_and_tool_problems` |
| `dash_compare` | `dash_compare_metrics_between_two_scopes` |
| `dash_outcomes` | `dash_get_run_success_or_failure_outcomes` |

#### Upgrade steps

1. `kyber-weave update`. Binaries now serve the new names. Arbiter-enabled projects re-render and warn.
2. In each repository: `kyber-weave docs mcp-migrate .` to preview, then `kyber-weave docs mcp-migrate . --target <harnesses>`. Commit the diff; it is key-only.
3. `kyber-weave squad update` (add `--global` if you deployed globally).
4. By hand, for files no tool reads: user-scope files (`~/.claude.json` through `claude mcp`, `~/.cursor/mcp.json`, `~/.codex/config.toml`, `~/.config/opencode/opencode.json`, `~/.factory/mcp.json`, `~/.copilot/mcp-config.json`, Kilo's and ZCode's), `kilo.json`, Copilot repository settings, and any harness permission allow-list naming an old tool.
5. Restart the harness. Claude Code will likely ask to approve the renamed `.mcp.json` server (`claude mcp reset-project-choices` resets; the docs do not say approval is keyed by name, so this is an inference). Cursor's per-server toggles are worth a look; Factory and OpenCode document no per-server state.

`docs mcp-migrate` renames an old key only where the entry also proves the launch — the
shipped binary's file name as `argv[0]`, plus `serve` for the arbiter and `mcp` for the dash. An
entry it cannot prove is reported with the edit to make by hand and left exactly as it stands.
The proof rules, the states table, and `KW-MCP-WIRE-007` to `-009` are in the [MCP
runbook](docgraph/mcp-runbook.md#docs-mcp-migrate).

## Then initialize your repository

For an Arbiter-enforced repository, one command does everything the old multi-step
sequence did (`docs init`, hand-edit `arbiter.enabled: true`, `squad install --target <t>`,
`arbiter setup`):

```bash
kyber-weave arbiter install --target kilo --provider "" --arbiter-key "<key>"
```

It defaults to global scope, writes `~/.kyber-weave/kyber-weave.yml` (reusing the `docs init`
scaffold), records the target in `arbiter.global.targets`, sets `arbiter.enabled: true`
non-destructively, renders the target through the existing Squad install pipeline, applies the
provider (`--provider ""` means `none`), stores the key in the OS credential store,
verifies, and prints the target's trust step. `--project` opts into repository scope, `--path`
is valid only with it, `--global --project` exits `2` with `KW-ARB-INSTALL-001`, and a second
run is an idempotent no-op. `--arbiter-key` is visible in argv and shell history —
`--key-stdin` and `TYPESAFE_API_KEY` stay the safer paths. See the [Kyber Arbiter runbook](kyber-arbiter/runbook.md#setup-doctor-audit) and [ADR 0053](adr/0053-kyber-arbiter-three-step-decision-gates.md).

Without the Arbiter, scaffold the repository directly:

```bash
kyber-weave docs init .
```

This scaffolds host config, the catalog, and the ontology reference; safely merges the
narrow `.kyber-weave/.gitignore` entry for local analysis cache state; and deploys the
`kw-docs-authoring` authoring skill via APM. Pass `--kyber-standards` to seed the full suite
of 11 Kyber Squad coding standards templates. It does not create an empty glossary. See
[Adopting DocGraph](docgraph/onboarding.md) for the whole path.

What an installing repository gets, and which step writes it:

- **`docs init` writes editable gates for the declared technologies.** The `review:`
  section of `.kyber-weave/kyber-weave.yml` carries the format, lint, typecheck, build
  and test gates rendered from the product's shipped catalogue — see [Review council
  architecture](code-review/architecture.md#the-shipped-gate-catalogue). The block is
  yours: edit, remove or add gates freely. Pass `--no-review-gates` to write none.
- **The CI workflow is a copy-ready template.** Copy
  `templates/github-actions/kyber-weave-review-gate.yml` into `.github/workflows/` and
  enable the toolchain steps for your stacks — see [the review-gate
  template](ci-pipelines/workflows-runbook.md#the-review-gate-template). No command
  writes `.github/workflows/`; the file is copied by the host, never generated.
- **Upgrading never changes the gates a host already has.** Re-running `docs init`
  never edits an existing `review:` section, even with `--force`, and a newer binary
  never alters what runs for an unchanged configuration. `kyber-weave review catalogue`
  prints the catalogue for newer releases, to copy in by hand.
- **`docs init` declares and checks the MCP servers your instructions rely on.** It
  scaffolds one server, `kw-docs`, into the host config's `mcp:` section, then reports harness by
  harness whether each declared server is wired in that harness's repository-scope
  configuration, with a copy-ready `docs mcp-wire --target <harness>` command per fixable gap
  — an entry whose launch command differs, a configuration that is a symbolic link, or one
  the process may not inspect is reported with the edit to make by hand and is never offered
  as a repair — and, at a terminal, a yes/no offer to perform the repair. It writes nothing in
  CI, changes no exit code, and `--no-mcp-check` skips it. See the [MCP
  runbook](docgraph/mcp-runbook.md#checking-and-wiring).

## External dependencies

Two features reach for host-owned tools. **Kyber-Weave installs neither of them** — it
detects them, uses them if present, and degrades with a clear message if not. Nothing is
installed on your machine behind your back.

| Tool | Needed by | Without it |
|---|---|---|
| [APM](https://microsoft.github.io/apm) | `docs init` skill deployment; `squad install` and `squad pack` target compilation | Docs corpus is still scaffolded; Squad commands report missing APM toolchain |
| CodeGraph + `sqlite3` | `docs drift`, `docs export-graph` | Everything else works, including all of [retrieval](docgraph/retrieval.md) |

### APM

The Agent Package Manager distributes the Kyber-Weave skills in `.apm/skills/` (among them the
`kw-docs-authoring` authoring skill), resolves the harness layout for each runtime, and powers
target compilation for `kyber-weave squad`.
Install it once:

```bash
curl -sSL https://aka.ms/apm-unix | sh
```

Windows PowerShell: `irm https://aka.ms/apm-windows | iex`. Homebrew:
`brew install microsoft/apm/apm`. Verify with `apm --version`.

If you would rather not install it for docs, run `kyber-weave docs init . --no-skill` — the
scaffolding is the part that matters, and the skill can be added at any time. Where Kyber-Squad is
deployed, use `--no-skill` as well: `kyber-weave squad install` and `squad update` already deploy the
same skills.

### CodeGraph

[`docs drift`](docgraph/governance.md) resolves documented symbols against a **CodeGraph
index** at `.codegraph/codegraph.db`. CodeGraph is a separate, host-owned tool;
Kyber-Weave opens that index read-only and never creates or writes it. The `sqlite3` CLI
must also be on PATH.

On GitHub Copilot CLI, also raise its large-output limit so CodeGraph answers are shown to the agent
instead of saved to a file: `export COPILOT_LARGE_OUTPUT_THRESHOLD_BYTES=32000` (PowerShell:
`$env:COPILOT_LARGE_OUTPUT_THRESHOLD_BYTES = "32000"`), set in the environment Copilot CLI starts from.
`kyber-weave doctor` checks it. See [the runbook](docgraph/mcp-runbook.md#the-copilot-cli-large-output-limit).

## Installing in CI

See the [workflow runbook](ci-pipelines/workflows-runbook.md).

### Codex Cloud

Set the Codex Cloud environment setup script to:

```bash
bash scripts/codex-cloud-setup.sh
```

The script installs a compatible .NET 10 SDK and `sqlite3` for repository tooling,
then installs the Kyber-Weave CLI and MCP binaries without KyberDash. It installs
APM, runs `docs init` for the Codex target to deploy the documentation skill, and
installs or updates Kyber-Squad in the cloud user's global Codex home. It also
adds the CLI install directory to `~/.bashrc` so it remains on `PATH` in later
cloud sessions.

By default, the script installs the latest prerelease. Set `KYBER_WEAVE_VERSION`
to pin a release, or set `KYBER_WEAVE_PRERELEASE=0` to select the latest stable
release.

## From source

Requires .NET SDK 10 (pinned in `global.json`).

```bash
dotnet restore KyberWeave.sln
dotnet build KyberWeave.sln -c Release
dotnet test --solution KyberWeave.Unit.slnf -c Release --no-build
```

`.NET` commands run directly via `dotnet` so Roslyn/MSBuild build servers stay warm. KyberDash (`dash/`)
and tray commands (`npm --prefix dash …`, `cargo … --manifest-path dash/tray/src-tauri/Cargo.toml …`)
run directly too, with no process wrapper; see
[Running tests safely](dash/runbook.md#running-tests-safely).

## Related

- [Distribution and release flow](distribution.md) — how binaries are built and published
- [Deploying Kyber-Squad](kyber-squad/onboarding.md) — installing and managing multi-harness agent squads
- [Configuration](configuration.md) — adapting Kyber-Weave to your repository
- [KyberDash adoption guide](dash/onboarding.md) — installing, updating, and configuring KyberDash
