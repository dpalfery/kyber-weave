---
id: cli-command-surface
title: CLI command surface
doc-type: reference
status: current
owner: dpalfery
last-reviewed: 2027-01-02
---

# CLI command surface

The complete command surface of the two binaries this repository ships: `kyber-weave` (the
CLI) and `kyberdash` (the KyberDash engine behind the terminal report, the web dashboard,
and the tray). It carries every registered branch, verb, flag, and exit-code rule, plus the
canonical install, verify, update, and configure flows for both products.

This page is an **aggregation index**. Each entry names the feature page that owns it, and
those pages stay canonical — the by-feature rule in
[`src/KyberWeave.Cli/AGENTS.md`](../src/KyberWeave.Cli/AGENTS.md) is preserved, not
replaced. When you change a verb, a flag, or an exit-code rule, update the owning feature
page **and** this page in the same change.

## Two audiences, one page

The first half is for a person deciding what to run and how to get there. The second half
is the same material as stable command sequences an agent can cite, with this page's own
anchors named so the reference is reachable without prose.

### If you are a person

Read [Canonical flows](#canonical-flows) for the install, verify, update, and configure
path of each product, then the per-verb tables for what a specific command does. Start with
[docs/README.md](README.md) if you are new to the corpus, or
[Installing Kyber-Weave](install.md) for the distribution mechanics.

### If you are an agent

Jump to [Command sequences for agents](#command-sequences-for-agents). Every sequence below
is stable and links back to the reference tables: [`kyber-weave` reference](#kyber-weave-reference),
[`kyberdash` reference](#kyberdash-reference), [Exit codes](#exit-codes), and
[`install.sh` flags](#installsh-flags).

## Canonical flows

### Install

Both binaries install from the same one-liner on macOS and Linux:

```bash
curl -fsSL https://raw.githubusercontent.com/dpalfery/kyber-weave/main/scripts/install.sh | sh
```

It places `kyber-weave`, `kyber-weave-mcp`, and — from releases that publish it — `kyberdash`
as self-contained binaries in `~/.local/bin`. No .NET runtime and no sudo are needed. On
Windows, download the `.zip` archives from
[Releases](https://github.com/dpalfery/kyber-weave/releases), verify the SHA-256 hash, and
extract them onto your `PATH`.

`install.sh` is the only supported user install path: npm, Homebrew, and `dotnet tool` are
not. See [Which product, and which install path](install.md#which-product-and-which-install-path),
[Install channels that are not supported](install.md#install-channels-that-are-not-supported),
and the [`install.sh` flags](#installsh-flags) table on this page. The KyberDash binary's
availability per release is governed by
[the version floor](install.md#kyberdash-and-the-version-floor); the optional macOS/Windows
tray is covered by [the KyberDash tray](install.md#the-kyberdash-tray) and the
[KyberDash adoption guide](dash/onboarding.md#install-the-tray).

### Verify the download

```bash
sha256sum -c SHA256SUMS.txt          # Linux
shasum -a 256 -c SHA256SUMS.txt      # macOS
```

`install.sh` verifies the checksum itself for the one-liner path. For a manual download, see
[Verifying a download](install.md#verifying-a-download). Then confirm the binaries run:

```bash
kyber-weave --version
kyberdash --version
```

### Update

`kyber-weave update` replaces the running Release binaries — the CLI, the sibling
`kyber-weave-mcp`, an installed `kyber-weave-arbiter`, the installed `kyberdash`, and an installed KyberDash tray — after
SHA-256 verification. It does not wrap `install.sh`, and it refuses `dotnet run` and `dotnet tool` installs.
The updating process swaps the binaries and then does nothing else: it starts the installed
kyber-weave as `kyber-weave update <version> --finish-update` and relays that process's exit code.
The finishing process runs everything after the swap, so the steps below run in the new release.
When the version is already installed ("already on"), nothing is swapped, and the updating process runs the
same steps itself.
Its wait is 25 minutes, and the process tree is killed on expiry. See
[distribution](distribution.md#the-self-update-sequence) for the full sequence.

`--finish-update` is a hidden option. Only the updater passes it, with the owner's `--no-kyberdash`,
`--no-menubar`, `--no-arbiter` and `--no-restart` forwarded. A person does not run it. It refuses, before
any work, in three cases:

- no version named: `usage: kyber-weave update <version> --finish-update. Name the version the update installed.`
- a version other than the one running: `--finish-update finishes the update to the version that runs it. This kyber-weave is <current>, but <version> was asked for.`
- combined with `--release-candidate`: `--finish-update cannot be combined with --release-candidate. It finishes one named version.`

It downloads nothing and commits nothing. On success it prints no outcome line; the updating process
prints the single line `updated kyber-weave <version> → <path>`.

The finishing process runs the KyberDash steps as a changed release. With a tray
installed it quits the tray, runs `kyberdash engine stop`, updates or relaunches the tray so it owns a fresh
engine (`kyberdash menubar --update --version <v>` or `--launch`), then verifies the engine version and a
single tray with `kyberdash engine verify --version <v> --wait 60` and `kyberdash menubar --running`. With no
tray it runs `kyberdash engine ensure --if-running`. It then runs `kyberdash kyber
capture plugin install --harness opencode --preserve --if-installed` and `kyberdash kyber capture
plugin install --harness factory --preserve --if-installed`. These steps also run when the release is
unchanged ("already on"). It then re-renders the arbiter hooks/scripts for global targets registered
under `arbiter.global.targets` and each registered project with `arbiter.enabled`, using the Squad
update path and this release's hook source. `--no-arbiter` or an absent arbiter skips that.
If KyberDash reconciliation reports a failure, an eligible Arbiter hook refresh is still attempted,
and an installed Copilot system prompt is still refreshed.
The update reports the KyberDash failure with exit 1 and reports the hook outcome separately.
If an unexpected hook error interrupts the command, the earlier KyberDash failure is reported
before the hook error surfaces, and the Copilot prompt refresh and exit-1 return do not run.
This also applies when the requested version is already installed. Cancellation stops the remaining
work and the update opt-outs still apply. A reported hook refresh failure on its own is a warning with
exit 0: `warning: arbiter hooks were not refreshed: <cause>. The binaries are already updated; run
kyber-weave update <version> to retry.`

A failure after the install exits 1 with `kyber-weave <version> is installed, but the last steps did not
finish: <cause>. Run kyber-weave update <version> to finish them.` When the finishing process exits
non-zero, the message reads `kyber-weave <version> is installed, but the post-update steps did not finish:
the new kyber-weave exited <code>, and its output above says why. The binaries are already updated. Run
kyber-weave update <version> to finish them.` A pinned older release that does not know `--finish-update`
fails the hand-off, and the retry it names is `kyber-weave update <version>`.

In the design, when the plugin file changed, it prints a line saying to restart OpenCode if new OpenCode sessions do
not appear. The OpenCode capture-plugin step of `update`, `squad install` and `squad update` still installs and upgrades
nothing ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696)), so that line never appears. The Factory step
runs `kyberdash kyber capture plugin install --harness factory --preserve --if-installed`. See [Updating](install.md#updating).

```bash
kyber-weave update                      # latest stable, all components
kyber-weave update --release-candidate  # newest release, including RC and -dev tags
kyber-weave update --no-kyberdash       # leave the KyberDash binary alone
kyber-weave update --no-menubar         # leave the tray alone
kyber-weave update --no-restart         # replace binaries; skip the engine and tray restart
```

The tray alone updates with `kyberdash menubar --update`. Tray-only details live in the
[KyberDash adoption guide](dash/onboarding.md#update).

### Configure

Kyber-Weave reads `.kyber-weave/kyber-weave.yml` at the repository root; `kyber-weave docs init .`
scaffolds it along with the catalog and the ontology reference, then deploys the authoring
skill through APM. The full key surface is in [Configuration](configuration.md); the
initialization walkthrough is in
[Adopting DocGraph in an existing repository](docgraph/onboarding.md#1-initialize).

```bash
kyber-weave docs init .                       # scaffold config, catalog, ontology; deploy the skill
kyber-weave docs init . --docs-root docs --target agent-skills
```

Then answer the onboarding question once, so `run start` stops asking it. The skill walks each
declared technology's default gates and `## Completion` text and records what you accept or change;
the verb below records only the answer.

```bash
kyber-weave docs onboarding done      # the skill was applied
kyber-weave docs onboarding declined  # this repository chose not to onboard
```

The setting, its two values and what the stop is for are in
[Configuration § Onboarding](configuration.md#onboarding).

KyberDash shares one settings store across the CLI, the web dashboard, and the tray. Read it with
`kyberdash kyber settings` (add `--json` for machine output); change it in the dashboard, in the tray (all but the port and the deletion of old text), or with `PUT /api/kyber/settings`. The seven values are `folder_import.scheduled`,
`jobs.paused`, `jobs.refresh_cadence_minutes`, `receiver.hosted`, `dashboard.port`, `textDeletionEnabled` and `textRetentionDays`. The
configure walkthrough is in the
[KyberDash adoption guide](dash/onboarding.md#configure). The command and the API use camelCase
names, such as `dashboardPort`.

## Command sequences for agents

Stable, copy-ready sequences. Each step names the anchor that documents it; the per-verb
tables below carry flags and exit codes.

**Install both products** ([Canonical flows § Install](#install), [`install.sh` flags](#installsh-flags)):

```bash
curl -fsSL https://raw.githubusercontent.com/dpalfery/kyber-weave/main/scripts/install.sh | sh
```

**Verify a manual download** ([Verify the download](#verify-the-download)):

```bash
sha256sum -c SHA256SUMS.txt
kyber-weave --version
kyberdash --version
```

**Update** ([Update](#update), [Exit codes](#exit-codes)):

```bash
kyber-weave update
kyber-weave update --release-candidate --no-menubar
kyberdash menubar --update
```

**Configure Kyber-Weave** ([Configure](#configure)):

```bash
kyber-weave docs init .
kyber-weave docs validate .
kyber-weave docs drift .
```

**Read KyberDash's settings** ([Configure](#configure)):

```bash
kyberdash kyber settings
```

**Start a run on its branch** ([`run start`](#run--run-start),
[Run controls](configuration.md#run-controls)):

```bash
kyber-weave run start --harness claude --type fix --slug arbiter-global-block-identity
kyber-weave run start --harness claude --type fix --slug arbiter-global-block-identity --json
kyber-weave run start --harness claude --type feat --slug new-gate --resume <branch>
```

**Integrate a finished task** ([`run integrate`](#run--run-integrate)):

```bash
kyber-weave run integrate --task T3
kyber-weave run integrate --task T3 --run-worktree ../run --path ../task
```

The sections that document these sequences in full are
[Canonical flows](#canonical-flows), [`kyber-weave` reference](#kyber-weave-reference),
[`kyberdash` reference](#kyberdash-reference), [Exit codes](#exit-codes), and
[`install.sh` flags](#installsh-flags).

## `kyber-weave` reference

The CLI is a Spectre.Console.Cli application with eight branches — `skill`, `agent`, `docs`,
`squad`, `run`, `arbiter`, `utilities`, and `review` — plus the top-level `update` and `doctor`
verbs. Unknown options are a
hard error: strict parsing is on, so a mistyped flag fails rather than being silently
dropped.

### Global options

| Option | Meaning |
|---|---|
| `-h`, `--help` | Show help for the command or branch. |
| `-v`, `--version` | Print the version (`kyber-weave <version>`). |

Most branches and verbs share two settings bases: `AnalysisSettings` supplies `[path]`,
`-f\|--format <FORMAT>` (`table` \| `lines` \| `json` \| `sarif` \| `markdown`; default `table` in an interactive terminal and `lines` when output is redirected),
`--no-info`, and `-c\|--config <PATH>`; `DocsSettings` extends it with `--docs-root <DIR>`
(repeatable). `--config` defaults to `<path>/.kyber-weave/kyber-weave.yml`.

The `lines` format is what an agent or a script reads: one finding per line, never wrapped, as
`<SEVERITY> <RULE-ID> <location>: <message> → <fix>`, then the summary line. The table wraps a rule id or a message
across several lines when the output is not a terminal, so redirected output defaults to `lines`; an explicit
`--format` (including `table`) is always honoured. Every command that reports findings through the shared renderer
gets it, including `docs validate`, `docs drift`, `docs closeout`, `docs finalize`, `docs tasks`, `review gates`, `arbiter validate`
and `arbiter doctor`.

### Naming a plan

`docs closeout`, `docs finalize`, `docs tasks`, `arbiter plan` and `arbiter audit --plan` resolve their plan or specification argument through one shared
resolver, so a spelling that works for one works for all. It accepts a full path, a path relative to the current
directory, a path relative to the repository root, a bare file name with or without `.md`, a bare slug with or without
its date prefix, and a specification's folder name. A name or slug is searched in the planning folders the
`plan-index` and `specification-index` registry properties name, so a host whose docs root is not `docs` is searched where
its plans are. A slug that matches several active plans is the only error (`KW-DOC-PLANREF-001`): it lists them, and the
command changes nothing. The resolved path is printed (`Plan: <path>`), and carried as the `plan` metric in structured output.

### `skill` — Agent Skills governance

Owned by [Skill governance](context-hygiene/skills.md), with the trust-surface engine under
[Instruction-surface scanning](context-hygiene/security-scanning.md).

| Verb | Flags (beyond `[path]`) | What it does |
|---|---|---|
| [`skill validate`](context-hygiene/skills.md#spec-conformance--kw-skill-spec-001-012) | `-f\|--format`, `--no-info`, `-c\|--config` | Check skills against the Agent Skills open-format spec. |
| [`skill lint`](context-hygiene/skills.md#routing-readiness--kw-skill-lint-001-011) | validate flags + `--min-desc-score <SCORE>` (default `70`), `--explain` | Score routing readiness; detect name/description collisions. |
| [`skill scan`](context-hygiene/security-scanning.md) | validate flags + `--fail-on <SEVERITY>` (default `critical`) | Scan skills as a trust surface (injection, secrets, risky scripts). |
| [`skill route`](context-hygiene/skills.md#routing-simulation--skill-route) | `[prompt]`, `-s\|--skills <PATH>` (default `.`), `--eval <FILE>`, `--min-accuracy <VALUE>` (default `0.9`), `--strategy <NAME>` (default `lexical`), `--threshold <VALUE>` (default `0.08`), `--json` | Simulate which skill fires, or run a routing eval set. |
| [`skill catalog`](context-hygiene/skills.md#commands) | `[path]`, `--json` | Inventory all skills under a path. |
| [`skill pack`](context-hygiene/skills.md#commands) | `<path>`, `-o\|--output <FILE>`, `--skip-validation` | Bundle one skill into a Copilot Studio-compatible `.zip`. |
| [`skill new`](context-hygiene/skills.md#commands) | `<name>`, `-o\|--output <DIR>` (default `.`), `-t\|--template <TEMPLATE>` (default `blank`), `--no-license`, `--no-metadata` | Scaffold a spec-correct skill from a template. |

### `agent` — harness agent definition governance

Owned by [Agent harness governance](context-hygiene/agents.md).

| Verb | Flags (beyond `[path]`) | What it does |
|---|---|---|
| [`agent validate`](context-hygiene/agents.md#manifest-conformance--kw-agent-spec-001-004) | validate flags + `--harness <NAME>` | Validate harness agent manifests discovered as `.harness/agents`. |
| [`agent scan`](context-hygiene/security-scanning.md) | validate flags + `--harness <NAME>`, `--fail-on <SEVERITY>` (default `critical`) | Scan agent prompts as a trust surface. |
| [`agent sync-check`](context-hygiene/agents.md#parity-and-drift--kw-agent-sync--kw-agent-lint-) | validate flags + `--harness <NAME>` | Verify role parity and instruction drift across harness folders. |
| [`agent catalog`](context-hygiene/agents.md#commands) | `[path]`, `-c\|--config` | Display the role x harness governance matrix. |

The three shared `validate` flags (`-f|--format`, `--no-info`, `-c|--config`) come from
[`AnalysisSettings`](#global-options).

### `docs` — DocGraph governance

Owned by [Documentation governance gates](docgraph/governance.md), with analysis under
[Documentation analysis and review](docgraph/analysis.md).

| Verb | Flags (beyond `[path]` and `--docs-root`) | What it does |
|---|---|---|
| [`docs init`](docgraph/onboarding.md#1-initialize) | `--owner <OWNER>` (default `unassigned`), `-t\|--target <TARGETS>` (default `agent-skills`), `--no-skill`, `--force`, `--kyber-standards`, `--standards <NAMES>`, `--no-review-gates`, `--no-mcp-check`, `--provision` | Scaffold host config, the catalog, and the ontology reference; append the catalogue `review:` gates for the declared technologies when none exist (`--no-review-gates` skips this); deploy the authoring skill via APM; check the declared MCP servers against each harness's repository-scope configuration and offer the repair (`--no-mcp-check` skips the check, the prompt, and the repair). `--standards` is a comma list of technology, role and platform template folders to install (for example `csharp,python,reviewer,github`): each named technology or platform joins `ontology.technologies`, each role joins `ontology.roles`, only those folders are written, and the shared rules file is written once. A file the host already has is left byte-for-byte unchanged and reported; a folder whose standard is still `README.md` gets the other three files as stubs and no prefixed standard, so the two names never carry the same id (`docs standards migrate` renames it). Each folder gets a `<name>.skills.yml` listing its [KW skills](kyber-squad/architecture.md#13-kw-skills-the-on-demand-pool), and the shipped skills those lists name (with the parent's) are copied into `<docs-root>/standards/skills/`, never overwriting a skill folder that already exists; no `.skills.md` is written. `--kyber-standards` installs every technology template and is independent of `--standards`. `--provision` runs [`doctor --provision`](#doctor--repository-documentation-tooling) against the git root of the scaffolded path after scaffolding succeeds. `--target` names APM harnesses, not a path, so provisioning always goes to the scaffolded repository. Off by default: scaffolding alone starts no process. |
| [`docs mcp-wire`](docgraph/mcp-runbook.md#docs-mcp-wire) | `-t\|--target <TARGETS>` (comma list of harness slugs: `factory`, `claude-code`, `cursor`, `vscode`, `opencode`), `--dry-run` | Write the declared `mcp.required-servers` entries into the named harnesses' repository-scope configuration. A declared command that names a path is resolved against the repository under inspection, not the working directory. No `--target` previews and writes nothing; `--dry-run` prints the per-file change — file, harness, and the servers it would add — and writes nothing including the receipt. A named target already holding every declared server is reported as `nothing to write` at exit 0. A configuration that is a symbolic link, one this process may not inspect, and a run whose receipt cannot be persisted are refused rather than followed or half-written. |
| [`docs mcp-unwire`](docgraph/mcp-runbook.md#docs-mcp-unwire) | `-t\|--target <TARGETS>` | Restore the files a receipt records as `inserted` and delete the ones it records as `created`. No `--target` lists the recorded files and removes nothing. Refuses when the file changed since the write, when it is a symbolic link, and when it may not be read. A record for a write that never landed is recognised from the bytes on disk and dropped instead of being refused or restored. |
| [`docs mcp-migrate`](docgraph/mcp-runbook.md#docs-mcp-migrate) | `-t\|--target <TARGETS>` (harness slugs, plus `declaration` for a host with no harness files), `--dry-run` | Rename a proven old MCP server key to its new name — `kyber-weave` to `kw-docs`, `kyberdash` to `kw-dash`, `kyber-weave-arbiter` to `kw-arbiter` — in the named harnesses' repository-scope configuration, and migrate the host declaration's `mcp:` section with them. No `--target` previews every old key found with its proof result and the writable targets that would take it, and writes nothing. A key is renamed only where the entry also proves the launch: `argv[0]`'s file name equals the shipped binary, with the next argument `serve` for the arbiter and `mcp` for the dash. An unproven entry is reported with the manual edit and never touched; Codex, ZCode, and the Copilot repository settings are reported with the snippet and never written. `--dry-run` prints the same report and writes nothing, not even the receipt. |
| [`docs onboarding`](configuration.md#onboarding) | `<done\|declined>` (required), `[path]` | Record that this repository has answered the onboarding question, in `.kyber-weave/kyber-weave.yml`, and re-splice the Config Reg block in `AGENTS.md` that publishes it. The value is written in place, so the operator's comments and every other key survive; the block is re-spliced because an answer no agent instruction file carries is one no run can honour. `done` means the onboarding skill was applied; `declined` means the repository chose not to onboard, and it ends the question exactly as `done` does. Exit `0` recorded (an existing identical answer is a no-op at `0`), `2` an answer that is not one of the two — nothing is written, the refusal names both — `1` an operational failure: no configuration to edit, or a file that could not be read or written. |
| [`docs validate`](docgraph/governance.md#schema-conformance--docs-validate) | validate flags + `--docs-root`, `--merge-ready`, `--base <REF>` (default `origin/HEAD`) | Check frontmatter against the ontology schema (`KW-DOC-SPEC-*`); with `--merge-ready` also fail on open work (`KW-DOC-LIFECYCLE-003`) and missing archive closeout (`KW-DOC-LIFECYCLE-004`, scoped to the diff against `--base`). |
| [`docs standards migrate`](docgraph/governance.md#schema-conformance--docs-validate) | validate flags + `--docs-root`, `--dry-run` | Rename each declared technology's or role's legacy `standards/<name>/README.md` to `<name>.standards.md`, add the `<name>.rules.md`, `<name>.skills.yml` (written as `[]`) and `<name>.arbiter-rules.yml` files the folder lacks, and repair an existing rules file whose frontmatter does not declare the folder: it sets `doc-type: rule` and the folder's `technology` or `role` line, printing `repaired <path>`, and leaves every other frontmatter line and the whole body byte for byte (`KW-DOC-SPEC-015` is what it clears). A standard whose own `##` headings are not the six the ontology requires is reshaped, never shortened: each authored section stays, in order, as a `###` section under the required heading it best fits (or under `Coding standards` when nothing fits), and the command prints every move as `moved '<heading>' under '## <heading>'`. The six headings already in order are left byte-for-byte alone. The rename moves the path each `<technology>-coding-standard` registry property names, so the root `AGENTS.md` generated Config Reg block is re-rendered in the same run, printing `refreshed AGENTS.md`; everything outside its markers, and `.kyber-weave/kyber-weave.yml` itself, is left alone, and a repository with no such block gains none. `--dry-run` prints every rename, addition, repair, move and refresh and writes nothing. A legacy `<name>.skills.md` is left in place for the `KW-DOC-SKILL-005` warning to retire. A second run finds nothing to change. A stub's frontmatter copies the folder standard's `owner`, so the corpus stays within its catalog vocabulary. |
| [`docs standards diff`](docgraph/governance.md#schema-conformance--docs-validate) | validate flags + `--docs-root`, `[name]` (the second positional, after the path) | Compare each installed standards folder with the current shipped template and write nothing. Reports the template files the host lacks, the files only the host has, and the files present in both whose content differs. `owner`, `status` and `last-reviewed` are host choices and are ignored. With no name every declared folder that is installed is covered. Exits `0` even when the folders differ; exits `1` only when the named folder is not declared. |
| [`docs closeout`](ci-pipelines/rule-reference.md#plan-closeout--docs-closeout) | `<plan>`, `--archive`, `--dry-run`, `--date <DATE>`, `--docs-root` | Check a finished plan's closeout evidence with the archive gate (`KW-DOC-LIFECYCLE-004`, run on the plan as it would be archived) and report what `--archive` would do; one run reports every missing condition as its own finding with an example fix, and `--dry-run` with `--archive` previews every change (including a missing archived plan inventory that `--archive` creates with the required table header) without making any; with `--archive`, set the plan's status to archived, move it to `<docs-root>/archive/plans/` (rewriting its relative links for the archive folder, which is one folder deeper), remove its `<plan>.tasks.yml`, take its row out of the plan index, add its line at the top of the archived plan inventory (destinations from its Closeout mapping), and stage the touched files. The plan may be written any natural way (see *Naming a plan* below). Nothing changes unless the evidence is complete. Exits `0` when the evidence is complete (and the plan archived under `--archive`); exits `1` naming each missing condition, on a slug that matches several plans (`KW-DOC-PLANREF-001`), on a plan that is not an active plan (`KW-DOC-CLOSEOUT-001`), an existing archive file (`-002`), a missing plan index (`-003`), a `--date` that is not `yyyy-MM-dd` (`-005`), a plan whose task list still has unchecked tasks (`-006`), or on a usage or I/O error. |
| [`docs finalize`](ci-pipelines/rule-reference.md#plan-finalize--docs-finalize-and-docs_finalize_approved_plan_and_write_task_file) | `<plan>`, `--approval-mode <autonomous\|supervised>`, `--approval <TEXT>`, `--date <DATE>`, `--docs-root` | Finalize an approved Draft plan: record the approval in its Decisions table, set the plan and its index row to Ready, and write its task file. Refuses, changing nothing, on a plan that is not Draft, an open decision, a missing approval, or a plan the task file cannot be written from (`KW-DOC-FINALIZE-*`). The docs server tool `docs_finalize_approved_plan_and_write_task_file` runs the same step. |
| [`docs tasks`](ci-pipelines/rule-reference.md#plan-task-files--docs-validate-and-the-docs-mcp-validate-tool) | `<plan>`, `--write`, `--check`, `--convert`, `--list`, `--docs-root` | Derive a plan's task file `<plan>.tasks.yml` (a specification's `tasks.yml` from its `tasks.md`) and its execution digest from the plan; nobody writes either by hand. Each task prompt carries, verbatim under sub-headings, the plan's Test contract row for the task, every Decisions row it cites and any plan section it names (about 6,000 characters at most; anything left out is named in the prompt), because a worker cannot open the plan. Warnings `KW-DOC-TASKS-008`/`-009` report unresolved or vague references; `--check` also asks the Arbiter model (when a key is configured) whether each packet is self-contained (`-011`). None of these three changes the exit code. With a decision model configured, `--write` also asks, in the same request as each agent pick, whether the architect's difficulty fits the task by the rubric in `products/kyber-squad/shared/difficulty-rubric.md`; a confident `not-agreed` is `KW-DOC-TASKS-020`, which says to re-rate the task or add a Decisions row `<task id> difficulty` that says why, and that row stops it being raised again. The model never changes the rating or its source, and `--write` prints one info line per task, `<task id> difficulty <value>: agreed\|not-agreed (confidence x)\|unchecked`. `--list` prints one line per task (id, `needs=` capabilities, `role=` only when the plan assigned one, depends-on, session, file count) and nothing else. Entries in a task's file list that are not repository paths (URLs, routes, calls) are left out and reported at info level (`-012`); the entry's text alone decides, never whether the path exists yet. No other flag prints the derived file; `--write` writes it beside the plan as YAML and leaves it untouched when already current; `--check` writes nothing and says what differs; `--convert` rewrites the JSON task file an older release wrote as `<plan>.tasks.yml` and removes the JSON file. A JSON task file with no YAML beside it is still read, with one warning that names `--convert`. Exits `0` when written, current or previewed; exits `1` when the plan lacks a command, acceptance criteria, or both capabilities and an explicit role for a task (`KW-DOC-TASKS-004`, naming the task and the line to add), a task's files name a path under the scratch folder `.agent_scratchpad/` (`-013`), a dependency names no task, `--check` finds a difference (`-001`/`-002`/`-003`/`-006`), or on a usage or I/O error. |
| [`docs packet`](ci-pipelines/rule-reference.md#plan-task-files--docs-validate-and-the-docs-mcp-validate-tool) | `<task>`, `--agent <name>`, `--plan <plan>`, `--prior-results <file>`, `--config` | The worker's own first action: print one task's packet and nothing else. The task id may be written `T1`, `t1`, `task 1` or `1`. Without `--plan` the one Ready or In progress plan under the planning folders is used (several are listed, `KW-DOC-TASKS-CLI-002`). When this checkout has no active plan, the repository's other git worktrees are searched: the one with an active plan containing the task id supplies the packet (its `Worktree:` line names where to work); several matches fail with `-002` listing each `cd <worktree> && kyber-weave docs packet <id>`, and none names the directory searched. The task file is checked against the plan first and a stale one is refused with the fix (`-004`). `{worktree}` is filled in; `{prior_results}` is filled from `--prior-results` or says none were supplied. The packet is the task prompt exactly as `docs_build_task_prompt_for_agent_dispatch` describes it and the dispatch hook inserts it, nothing added at print time and nothing written into the task file: the task's own prompt inside `<task>`, with `{worktree}` filled in and the prior-results slot filled from `--prior-results` (or labelled as empty), then `<host-facts>` (the task's scratchpad, the Config Reg paths, the task gates resolved for the task's technology, and every root `AGENTS.md` section whose heading names rules, up to 6,000 characters), then `<shared-rules>`, the parent technology's `<parent-rules>` when the standard names one, and the task technology's `<technology-rules>`, `<skills>` and `<standard>`, each inside its own tag, then `<left-out>` naming what the prompt budget cut. A technology with no standards folder says so in its part and the rest is still built. Nothing a matched `AGENTS.md` rules section lists is dropped silently: a section over the budget is cut to its first-level bullets when those fit, and the rest are named in the host-facts line that points at them. It reads the plan itself, so a worker that may not open a plan can run it, and the Read guard allows the command even with a `--plan` path. Exits `0` after printing; exits `1` with the finding otherwise (`-002` to `-005`). |
| [`docs drift`](docgraph/governance.md#entity-drift--docs-drift) | validate flags + `--docs-root` | Resolve documented symbols against the CodeGraph index (`KW-DOC-DRIFT-*`). |
| [`docs export-graph`](docgraph/architecture.md) | validate flags + `--docs-root`, `-o\|--out <DIR>` (default `./build/doc-graph`) | Export the documentation graph as `nodes.jsonl` and `edges.jsonl`. |
| [`docs catalog`](docgraph/governance.md#coverage--docs-catalog) | validate flags + `--docs-root` | Display doc-type coverage by component. |
| [`docs integrity-check`](docgraph/analysis.md#cli-and-exit-behavior) | validate flags + `--docs-root`, `--fail-on <SEVERITY>` (default `none`), `--base <REF>` | Find duplicate claims, potential conflicts, and ambiguous terminology. `--base` limits the report to duplicates and conflicts on lines changed since that ref. |
| [`docs review export`](docgraph/analysis.md#cli-and-exit-behavior) | integrity flags + `--out <PATH>` | Export pending analysis candidates for agent review. |
| [`docs review import`](docgraph/analysis.md#cli-and-exit-behavior) | integrity flags + `--in <PATH>` | Validate and atomically cache an agent verdict bundle. |
| [`docs glossary`](docgraph/analysis.md#managed-glossary) | validate flags + `--docs-root`, `--write` | Preview or merge managed glossary proposals. |

`docs review export` / `import` are the real review-exchange verbs. There is no
`skill review` branch; the `KW-SKILL-REVIEW-001` rule id has no CLI caller.

### `squad` — Kyber-Squad deployment

Owned by the [Kyber-Squad adoption and usage guide](kyber-squad/onboarding.md), with the
engine under [Kyber-Squad architecture](kyber-squad/architecture.md).

| Verb | Flags | What it does |
|---|---|---|
| [`squad install`](kyber-squad/onboarding.md#command-reference) | `[path]`, `--path <PATH>`, `-t\|--target <TARGETS>`, `-x\|--exclude <TARGETS>`, `-g\|--global`, `--dry-run`, `--adopt`, `--yes`, `-v\|--version <VERSION>`, `--no-capture-plugin` | Deploy canonical agents and skills to harness directories. With `--global` and a capture-plugin harness resolved (OpenCode or Factory), also runs the install step of that harness's KyberDash capture plugin (preserve mode). The Factory step installs or upgrades the Factory plugin; the OpenCode step still installs nothing ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696)); `--no-capture-plugin` skips that step. With `--global`, naming a target the existing global install lacks (`squad install --global --target opencode`) adds it: the existing targets are kept and refreshed with it, the confirmation lists every root written, and the receipt covers all of them. A request that drops an installed target, and any project-scope install with other targets, still stops with a conflict that points at `squad update`. |
| [`squad update`](kyber-squad/onboarding.md#command-reference) | `[path]`, `--path`, `-g\|--global`, `-t\|--target`, `-x\|--exclude`, `--dry-run`, `--replace-managed`, `--yes`, `-v\|--version`, `--projects <PROJECTS>`, `--no-capture-plugin` | Update an existing deployment while preserving managed local edits. Same capture-plugin step as `squad install`. |
| [`squad uninstall`](kyber-squad/onboarding.md#command-reference) | `[harness]`, `--project`, `--path`, `-g\|--global`, `--dry-run`, `--yes` | Remove files recorded in the ownership receipt, for one harness (global unless `--project`) or, with no harness, all of them. With a harness, `--path` is valid only together with `--project`. |
| [`squad status`](kyber-squad/onboarding.md#command-reference) | `[path]`, `--path`, `-g\|--global` | Verify deployed files and report drift against the receipt. |
| [`squad doctor`](kyber-squad/onboarding.md#command-reference) | `[path]`, `--path`, `-g\|--global` | Diagnose prerequisites, toolchain availability, and deployment health. |
| [`squad brief`](kyber-squad/architecture.md#briefs-only-the-reference-sections-a-run-uses) | `<agent>`, `--path <intake\|plan\|finalize\|spec\|escalation>`, `--autonomy <supervised\|autonomous>`, `--mode <test-first\|standard>`, `--plan <FILE>`, `--harness <TOKEN>`, `--from <DIR>`, `--format <text\|json>` | Print only the sections of an agent's installed reference files that apply to the run's facts, with a header naming the facts used and the headings left out. Read-only. Exit `0` printed, `2` refused input or reference files not found. |
| [`squad pack`](kyber-squad/onboarding.md#packaging-squad-pack) | `-f\|--format <FORMAT>` (`apm` \| `plugins` \| `all`; default `all`), `-o\|--out <DIR>`, `-v\|--version` | Package agents and skills into distribution archives. |
| [`squad copilot-prompt install`](kyber-squad/onboarding.md#copilot-system-prompt-override-opt-in) | `--flavour <stable\|insiders>`, `--dry-run`, `--yes` | Opt in to replacing Copilot's top-level system prompt in VS Code. Writes the prompt to `~/.kyber-weave/copilot/system-prompt.yaml` and one `*` entry in each build's user `settings.json`. Machine-wide: affects every Copilot chat on the machine. `--flavour` narrows to one build; `--dry-run` reports and writes nothing; `--yes` skips the confirmation. |
| [`squad copilot-prompt uninstall`](kyber-squad/onboarding.md#copilot-system-prompt-override-opt-in) | `--flavour <stable\|insiders>`, `--dry-run`, `--yes` | Remove only the `*` entry that names this prompt file, then delete the prompt file. A foreign `*` entry is left in place and refuses the run. |
| [`squad copilot-prompt status`](kyber-squad/onboarding.md#copilot-system-prompt-override-opt-in) | `--flavour <stable\|insiders>` | Report whether the prompt file is installed and whether each build's `*` entry points at it. Read-only. |
| [`squad preset use`](kyber-squad/model-profiles.md#apply-switch-and-revert) | `<name>`, `-t\|--target <TARGETS>`, `-g\|--global`, `--dry-run` | Apply a model preset to target harnesses, recording the selection. |
| [`squad preset clear`](kyber-squad/model-profiles.md#apply-switch-and-revert) | `-t\|--target <TARGETS>`, `-g\|--global` | Revert target harnesses to bundled model profiles. |
| [`squad preset list`](kyber-squad/model-profiles.md#apply-switch-and-revert) | — | List available presets and their active deployments. |
| [`squad preset show`](kyber-squad/model-profiles.md#apply-switch-and-revert) | `<name>`, `--target <TARGET>` | Inspect resolved models for a preset and target harness. |

### `run` — run start

Owned by [Run start: fetch and branch first](kyber-squad/architecture.md#run-start-fetch-and-branch-first),
with the settings it reads in [Configuration § Onboarding](configuration.md#onboarding) and
[§ Run controls](configuration.md#run-controls).

| Verb | Flags | What it does |
|---|---|---|
| [`run start`](kyber-squad/architecture.md#run-start-fetch-and-branch-first) | `--harness <TOKEN>` (required), `--type <TYPE>` (required), `--slug <SLUG>` (required), `--resume <BRANCH-OR-PR>`, `--failing-version <VERSION>`, `--json`, `--brief`, `--path <PATH>`, `--autonomy <MODE>` | The step before anyone investigates or plans: fetch `origin`, resolve the base, compare the failing build's version against `HEAD` and the base, and put the work on the branch it belongs on — in the checkout or in a worktree of its own. |
| [`run deliver`](docgraph/mcp-runbook.md#docs_push_run_branch_and_open_draft_pull_requestprojectpath-summary-notes-title-draft-documentationimpact-planfile) | `[path]`, `--summary <TEXT>` (required), `--notes <TEXT>`, `--title <TEXT>`, `--no-draft`, `--documentation-impact <TEXT>`, `--plan <FILE>`, `--docs-root` | The last step of a finished run: commit a still-staged plan archive, push the run branch (never forced), and create or update its draft pull request on GitHub with a description assembled from the run's records. Refuses, changing nothing, off a run branch, with uncommitted changes it does not own, with the plan not archived, or when `gh` is missing or signed out (`KW-DELIVER-*`). The docs server tool `docs_push_run_branch_and_open_draft_pull_request` runs the same step. |
| [`run integrate`](#run--run-integrate) | `--task <ID>` (required), `--run-worktree <PATH>`, `--path <PATH>` | The last step of a developer task: fast-forward the run branch when it is an ancestor of the task branch, otherwise cherry-pick the task's commits onto it, copy `.agent_scratchpad/<task-id>/` into the run worktree, remove the task worktree and delete its branch, and print `INTEGRATED: <sha>` for the worker's digest. Holds the run worktree's lock as an exclusive operating-system open, so parallel tasks integrate one at a time. |

```bash
kyber-weave run start --harness <token> --type <type> --slug <slug> \
  [--resume <branch-or-pr>] [--failing-version <version>] [--json] \
  [--brief --path <intake|plan|spec> [--autonomy <supervised|autonomous>]]
```

**What it does, in order.**

1. Names the branch from the three arguments, refusing input it cannot act on before it touches git
   (exit `2`).
2. Requires the current directory to be inside a git repository.
3. Loads the repository's configuration; a configuration failure is exit `1`, with the diagnostics
   printed the way every other command prints them.
4. **Stops if the onboarding question is unanswered** (exit `1`). A repository whose configuration
   sets no `onboarding:` value has never been asked which technologies, gates and standards it
   wants, so the run names the `kw-docs-onboarding` skill and
   [`docs onboarding`](configuration.md#onboarding), and creates no branch. This is the first check
   after the configuration, ahead of the tool checks and the fetch, because the gates the run will
   be held to are exactly what onboarding chooses; an autonomous run stops here too, asking nothing
   and writing nothing. See [Configuration § Onboarding](configuration.md#onboarding).
5. Requires the `codegraph` binary to resolve on `PATH`; absent is exit `3`, whose remedy is an
   install rather than a repair.
6. Fetches with `git fetch origin --prune`.
7. Resolves the base: `run.base-branch` when set, `origin/HEAD` otherwise. **`main` is never
   assumed**, so a repository whose default branch is `develop` is compared against `develop`.
8. Resolves `--resume` to a local branch, an `origin` branch, or a GitHub pull request number.
9. Reads the versions and the divergence *before* switching anything, so the report describes the
   checkout as the operator left it. `--failing-version` is what makes "the defect is not the
   commit you are looking at" visible.
10. Creates the branch with `--no-track`, in the checkout when it is clean and carries no other
    worktree, and in a worktree of its own otherwise.
11. Prepares the CodeGraph index of the tree the branch landed in, when the repository has governed
    docs: `codegraph init` when that tree has none, which is every new worktree, and `codegraph sync`
    otherwise. A tree it cannot index is exit `1` with the remedy `kyber-weave doctor --ensure <tree>`;
    the branch stays in place and needs no second `run start` once that command passes. With
    `stop-on-tool-failure: false` the failure is a warning and the run is ready.

**The branch and title shapes.** Both name the harness, because the diff does not:

| Part | Shape | Example |
|---|---|---|
| Branch | `[<owner>.<agent>.]<harness>/<type>/<slug>` | `claude/fix/arbiter-global-block-identity` |
| Title | `<type>(<scope>): <summary> [<harness>]` | `fix(arbiter): qualify the global block identity [claude]` |

`<type>` is a conventional-commit type (`build`, `chore`, `ci`, `docs`, `feat`, `fix`, `perf`,
`refactor`, `revert`, `style`, `test`). `<slug>` is lowercase hyphen-separated words. `<harness>`
is one of the thirteen catalogue tokens — `codex`, `cursor`, `claude`, `copilot`, `opencode`,
`kilo`, `antigravity`, `warp`, `factory`, `pi`, `zcode`, `devin`, `commandcode` — or `manual` for
work named after no harness. The branch and title shapes deliberately share one vocabulary with
`scripts/check-pr-name.sh`, which CI runs as the `pr-naming` job:
a branch the check rejects is a branch whose pull request cannot reach the default branch, so
creating one only moves the discovery to the end of the work.

**Where the branch lands.** A clean checkout with no other worktree attached is branched in place.
A dirty one, or one a second worktree already shares, gets a worktree at
`<repository parent>/<repo name>.worktrees/<UTC timestamp>-<branch with / replaced by ->` — for
example `…/kyber-weave.worktrees/20261110T150612Z-claude-fix-arbiter-global-block-identity` — so the
operator's edits stay on the branch they were made for, and no branch moves under another worker.
The timestamp (`yyyyMMddTHHmmssZ`) keeps a repeat run off an earlier folder and sorts by time; two
runs in one second take a `-2` suffix. Only the folder is stamped, never the branch. A resumed branch
keeps its own branch and is never renamed. When it needs a worktree, the run continues in the one
already holding the branch, and otherwise creates a new timestamped folder. A clean checkout with no
other worktree resumes in place. If the holding folder was deleted by hand, the run clears git's
stale entry with `git worktree prune` first.

**`--json` keys.** One object on stdout, for a caller that dispatches the step and reads its result:

| Key | Meaning |
|---|---|
| `base` | The base branch as reported, e.g. `develop` (resolved through `origin/HEAD` when unset). |
| `baseRef` | The ref the branch was created from, e.g. `origin/develop`. |
| `branch` | The branch now in place — the resumed one when `--resume` was given. |
| `worktree` | The worktree path, or `null` when it branched in place. |
| `location` | `in-place` or `worktree`. |
| `revision` | The commit the base resolved to, or `null` when it did not resolve. |
| `resumed` | Whether this run continued an existing branch. |
| `index` | The CodeGraph index of the tree the branch landed in: `created`, `ready` (synced), `not-governed` (no governed docs, so not checked), or `warning` (it could not be prepared and `stop-on-tool-failure` is `false`). A missing `codegraph` binary never reaches this key: the run has already ended with exit `3`. |
| `versions.failing` | `--failing-version` as given, or `null`. |
| `versions.head` | The nearest tag at `HEAD`, else its abbreviated commit. |
| `versions.base` | The nearest tag at the base ref, else its abbreviated commit. |
| `serverAlignment.remote` | The remote name every run starts from: `origin`. |
| `serverAlignment.host` | The host `origin` names, or `null` for a remote that is a local path. |
| `serverAlignment.remoteUrl` | What `git remote get-url origin` returned, or `null`. |
| `serverAlignment.head` | The commit of the compared ref — `HEAD`, or the resumed branch. |
| `serverAlignment.ahead` | Commits on the compared ref that the base lacks, or `null` when git cannot compare. |
| `serverAlignment.behind` | Commits on the base the compared ref lacks, or `null` when git cannot compare. |
| `serverAlignment.aligned` | Whether both counts are zero. |

**Exit codes.**

| Exit | Meaning |
|---|---|
| `0` | Ready: the branch, or the resumed branch, is in place. |
| `1` | A tool failure while `stop-on-tool-failure` is on — the fetch, the base, or the branch creation. With the setting off, a failed fetch only warns and the run continues from the base this checkout last fetched. |
| `2` | Refused input: an unknown harness token, type or slug, an existing branch for a new run, or an unresolved `--resume` target. |
| `3` | The `codegraph` binary is not on `PATH`. Its remedy is an install, so it is not reported as a failure (exit `1`). |

**Pull request numbers.** A positive number with no matching branch uses `gh` on the github.com `origin`.
The fetched source branch and any local branch of that name must match the pull request head.
Forks and unverified heads exit `2` before checkout.

**The no-shell route.** A harness that gives the conductor no shell cannot run the command, so the
conductor dispatches `devops` with the exact command and a `RUN-START: true` marker. The
marker exists because `KW-ARB-PLAN-001` escalates a `delegate` dispatch carrying no `PLAN_FILE`,
which would refuse the very route the marker exists for: the Arbiter's `TriggerClassifier`
classifies `RUN-START: true` as `investigate`, never `delegate`, so the roster check and
`KW-ARB-READONLY-001` still apply to the dispatch. See
[the three-step decision gates](adr/0053-kyber-arbiter-three-step-decision-gates.md).

### `run` — run integrate

A developer task works in its own git worktree, cut from the run worktree, and commits there. Nothing
carries that commit back to the run branch. `kyber-weave run integrate` is the deterministic last step
of a developer task: it moves the task's commits onto the run branch, keeps the task's gate report, and
disposes of the task worktree, so the conductor never spends a dispatch cherry-picking a commit.

| Verb | Flags | What it does |
|---|---|---|
| `run integrate` | `--task <ID>` (required), `--run-worktree <PATH>`, `--path <PATH>` | Integrate one task worktree into the run branch. `--task` names `.agent_scratchpad/<ID>/`, the folder copied into the run worktree. `--path` is the task worktree (default: the current directory). `--run-worktree` is the run's worktree (default: the live run record `run start` wrote for this repository). |

```bash
kyber-weave run integrate --task <id> [--run-worktree <run-worktree>] [--path <task-worktree>]
```

**What it does, in order.**

1. Resolves the task worktree from `--path` or the current directory, and the run worktree from
   `--run-worktree` or the live run record for this repository. The canonical check comes first in each
   worktree, before any other git command runs there: a worktree whose `git rev-parse --absolute-git-dir`
   equals its `git rev-parse --git-common-dir` (resolved to an absolute path) is the repository's
   canonical checkout, and a task never commits there and a run never integrates there. Both are refused
   (exit `2`). A linked worktree's own git directory differs from the common one, so the check never
   depends on how the folders are named.
2. When no `--run-worktree` is given and several live runs work in their own worktrees, the one whose run
   branch is an ancestor of the task branch is used — the branch the task was cut from. When none, or
   more than one, is an ancestor, it refuses (exit `2`), names every live run's branch and worktree, and
   says to pass `--run-worktree`. It never falls back to the most recent run.
3. Refuses (exit `2`) when the task worktree has uncommitted tracked changes, naming the paths, and when it has
   the run branch itself checked out rather than a task branch, so the cleanup below can never delete the run
   branch. When the task branch has no commit the run branch lacks, it exits `0` with
   `INTEGRATED: <run head sha> (nothing to integrate)` — but still finishes the cleanup: the scratchpad is
   copied, the task worktree removed and its branch deleted, so a retry after a partial first attempt
   leaves nothing behind.
4. Takes an exclusive lock for the run worktree: it opens a reused lock file in that worktree's git
   directory as an exclusive operating-system lock, and holds the open handle for the whole integration.
   The operating system releases the lock when the process exits or crashes, so there is no stale lock to
   detect or take over. It waits up to 120 seconds, retrying every 500 ms, then exits `1` naming the lock
   file. While the lock is held, the file holds the holder's process id, task id and open time for
   diagnosis only; nothing reads it to decide anything, and the file itself is never deleted.
5. Under the lock, before anything is applied, refuses (exit `2`) when the run worktree has uncommitted
   tracked changes, naming the paths. Then fast-forwards the run branch when it is an ancestor of the
   task branch. Otherwise it cherry-picks the task branch's commits that are not on the run branch, in
   order, with `--empty=drop`, so a commit the run branch already has under another sha is dropped
   instead of failing the step. Every git command runs against the task or run worktree, never the
   canonical checkout.
6. Copies `.agent_scratchpad/<task-id>/` from the task worktree into the same path in the run worktree,
   so the task gate report the conductor checks survives the cleanup.
7. After a successful integration, removes the task worktree and deletes the task branch.
8. Prints `INTEGRATED: <new run head sha>` as its last line; the worker copies that sha into its
   completion digest as `COMMIT`.

On a conflict it runs `git cherry-pick --abort` in the run worktree and exits `3` with
`CONFLICT: <files>`, leaving the task worktree and branch untouched. Every failed cherry-pick is ended
this way, not only a conflicting one — an untracked file the commit would overwrite fails the pick with
no conflict at all, yet still leaves `CHERRY_PICK_HEAD` or a `sequencer` directory that would refuse the
next integration as "already in progress". If `--abort` itself fails, `git cherry-pick --quit` ends the
sequence. The conductor then dispatches a conflict-reconciliation rework instead of losing the task's
work.

Once the commits are on the run branch, no later failure is reported as "could not be integrated". A cleanup
step that fails after the landing (removing the task worktree, deleting the task branch, or reading the run
head) exits `1` with a message that names the landed state: `the task is integrated at <sha>, but removing the
task worktree … failed: …` (or deleting the task branch), or `the task commits are on the run branch, but reading
its head failed: …` when the sha could not be read. That includes git itself failing to start because the process's
working directory was the task worktree it just removed; the adapter resolves the `git` executable to a full path
once, falling back to the bare name, so the launch no longer depends on the working directory. A worker that sees
exit `1` with such a message checks the run branch head and reports that commit. A failure before the commits land
keeps the message "the task could not be integrated: …".

When the commits are applied but copying the scratchpad fails, the task's work is already on the run
branch, so the command prints `INTEGRATED: <sha>`, then an error line naming the copy failure, and exits
`4`. The task worktree is left in place, because removing it would lose the evidence the copy could not
keep; the conductor saves that folder and removes the worktree itself.

**Exit codes.**

| Exit | Meaning |
|---|---|
| `0` | The run branch holds the task's commits, already held them, or the task worktree is the run worktree. |
| `1` | The lock was still held after 120 seconds, or git failed in a way that is not a conflict. |
| `2` | Refused input: an unresolvable or ambiguous worktree, the canonical checkout as either worktree, a different repository, no branch checked out, or uncommitted tracked changes in either worktree. |
| `3` | A conflict. The cherry-pick was aborted, the run branch is unchanged, and the task worktree survives. |
| `4` | The commits are on the run branch, but the scratchpad could not be copied. `INTEGRATED: <sha>` is printed first; the task worktree is left for the caller to remove. |

### `arbiter` — Kyber Arbiter decision gates

Owned by the [Kyber Arbiter runbook](kyber-arbiter/runbook.md), with the engine under
[Kyber Arbiter architecture](kyber-arbiter/architecture.md) and the decision record in
[ADR 0053](adr/0053-kyber-arbiter-three-step-decision-gates.md).

| Verb | Flags (beyond `[path]`) | What it does |
|---|---|---|
| [`arbiter install`](kyber-arbiter/runbook.md#setup-doctor-audit) | `--target <TARGET>` (required), `--provider <KIND>` (`none` \| `systemone`; omitted keeps the configured provider, `none` on a fresh machine; an explicit empty value is `none`), `--arbiter-key <KEY>`, `--key-stdin`, `--dry-run`, `--yes`, `-g\|--global`, `--project`, `--path <PATH>` (project only) | One-command install: defaults to global scope (`~/.kyber-weave/kyber-weave.yml` and `arbiter.global.targets`). It sets `arbiter.enabled: true` non-destructively, renders the target through the existing Squad install pipeline, applies the provider, stores the key in the OS credential store, verifies, and prints the target's trust step. `--project` opts into repo scope, `--path` is valid only with it, and `--global --project` exits `2` with `KW-ARB-INSTALL-001`. `--arbiter-key` prints an argv/shell-history warning; `--key-stdin` and `TYPESAFE_API_KEY` stay the safer paths. Idempotent: a second run is a no-op (exit `0`). At global scope one `--target` per run, and the run merges that target into the global receipt the earlier runs wrote: `--target cursor`, then `--target codex`, then `--target factory` leaves three owned blocks in one receipt, in any order, each exit `0`, because a global block is claimed by target and path (several formats record the same bare `hooks.json`). A genuine duplicate — the same target claiming one path twice — still exits `1`. |
| [`arbiter uninstall`](kyber-arbiter/runbook.md#setup-doctor-audit) | `--target <TARGET>` (required), `-g\|--global`, `--project`, `--path <PATH>` (project only), `--remove-key` | Remove only Squad-owned arbiter files/blocks for the target (owned plugin/extension files, owned hook blocks). Defaults to user/global scope (removes only global-receipt-owned files/blocks and target from `arbiter.global.targets`); `--project` opts into repo scope (`--path` valid only with it). At global scope it leaves every other target's block and files in place. The hooks that insert the task prompt stay, with their receipt records, so the receipt is deleted only when it owns nothing any more. `--remove-key` deletes the stored key and warns when another scope still shares the key. Hooks that also insert the task prompt stay in the cases [uninstall keeps prompt insertion](kyber-arbiter/architecture.md#uninstall-keeps-prompt-insertion) lists, which also says when `arbiter.disabled-targets` stops them judging. |
| [`arbiter setup`](kyber-arbiter/runbook.md#setup-doctor-audit) | provider choice; `--key-stdin` | Choose provider (`none`, TypeSafe cloud, local Ollama); stores the key in the OS credential store. |
| [`arbiter status`](kyber-arbiter/runbook.md#setup-doctor-audit) | — | Show provider, model, endpoint origin, whether a key resolves — never the value. |
| [`arbiter doctor`](kyber-arbiter/runbook.md#setup-doctor-audit) | — | Warn on switched-off model rules, untuned models, missing keys, un-ignored log dirs, missing binaries, and missing or stale model targets files (`KW-ARB-MODEL-001`). |
| [`arbiter validate`](kyber-arbiter/runbook.md#setup-doctor-audit) | `[path]` | Validate the `arbiter:` section, the user override, and the shipped rules. |
| [`arbiter rules`](kyber-arbiter/runbook.md#setup-doctor-audit) | `[--trigger <t>]` | List each rule's id, trigger, step, question, answers, effects, and facts. The table's columns are sized to their content. |
| [`arbiter plan`](kyber-arbiter/runbook.md#setup-doctor-audit) | `<plan>` | Print what the parser understood, with `KW-ARB-PARSE-00x` diagnostics. It also reports the plan's execution digest, the value a task file records, only for a plan with parsed tasks that drops no dependency token (`KW-ARB-PARSE-001`); `-f json` output is one JSON document. The argument may be a plan or a specification's `tasks.md`, written any natural way (see *Naming a plan* below). |
| [`arbiter eval`](kyber-arbiter/runbook.md#setup-doctor-audit) | `--trigger <t> --event <file> [--provider none]` | Evaluate a recorded event offline; writes nothing. |
| [`arbiter tune`](kyber-arbiter/runbook.md#tuning-thresholds-arbiter-tune) | `[path] [--rule <id>] [--thresholds <CSV>] [--json]` | Read-only. Score the step-1 answers in the decision log per rule: scored, shadow and enforced counts, a confidence histogram in tenths, and how many answers each candidate threshold would flip. Shows the worker's `RESULT:` beside each score; the `TASK_GATE` pairing is not wired yet. `--thresholds` defaults to `0.5,0.6,0.7,0.8,0.9`. Exits `1` on an invalid `--thresholds` or when the logs cannot be read whole; no scored answers exits `0`. |
| [`arbiter audit`](kyber-arbiter/runbook.md#setup-doctor-audit) | `[--plan <plan>] [--session <id>] [--since <ISO-8601>]` | Report decision-less events, unmarked dispatches, unpaired pre/post events, and implementation packets naming planning paths (`KW-ARB-AUDIT-001`…`-004`). `--plan` takes the plan written any natural way (see *Naming a plan* below) and matches events whose recorded plan file resolves to the same plan. |
| `arbiter sections` | `--path <FILE> --task <TEXT>` | List a markdown document's sections with id and line range. Uses no provider, so every section is listed. |
| `arbiter comment` | `[--root <DIR>] --path <FILE> --line <N> --body <TEXT> [--commit-sha <SHA>]` or `[--root <DIR>] --summary --body <TEXT> --author <LOGIN>` | Classify one bot review comment as `real`, `nitpick` or `already-fixed` against the cited line, and record the decision id. With `--summary`, `--body` is a bot's PR-level summary: each row of its findings table is classified, `--path` and `--line` are ignored, and only a login in `arbiter.comment-triage.bot-logins` or ending `[bot]` is classified (other rows are `real`). At most 50 rows are classified. Without a loadable configuration the answer is `real`. While the rule is in shadow the class printed is always `real`, and a `shadow:` line (or, per summary row, a bracketed note) gives the class the model would have given. |

### `utilities` — Kyber-owned utility artifacts

Owned by the [Kyber Utilities adoption and activation guide](kyber-utilities/onboarding.md).

| Verb | Flags | What it does |
|---|---|---|
| [`utilities statusline deploy`](kyber-utilities/onboarding.md#command-reference) | `-t\|--target <TARGET>` (`claude` \| `agy` \| `pi`), `--dry-run` | Stage the Kyber-owned status-line artifacts and print the activation snippet. |
| [`utilities statusline status`](kyber-utilities/onboarding.md#command-reference) | — | Report `ok`, `missing`, or `drift` for each owned file. |
| [`utilities statusline doctor`](kyber-utilities/onboarding.md#command-reference) | — | Check owned files, the executable bit, and runtime prerequisites. |
| [`utilities statusline remove`](kyber-utilities/onboarding.md#command-reference) | — | Delete receipt-owned, unmodified status-line files. |

### `review` — the deterministic review half

Owned by the [Review council overview](code-review/README.md#the-review-commands), with the
verdict engine under [Review council architecture](code-review/architecture.md#how-the-verdict-is-computed).

| Verb | Flags (beyond `[path]`) | What it does |
|---|---|---|
| [`review gates`](code-review/README.md#the-review-commands) | `-f\|--format`, `--no-info`, `-c\|--config`, `-o\|--out <PATH>`, `--stop-on-failure`, `--all`, `--gate <ID>` (repeatable), `--agent <NAME>`, `--paths <PATH>` (repeatable; one value may list several paths separated by commas), `--base <REF>`, `--task <SLUG>`, `--technology <NAME>`, `--fix`, `--red`, `--council`, `--deadline`, `--full` | Run the deterministic gates declared under `review.gates` (with `--all`, run all declared gates unscoped; with `--gate`, run only the gates named); with `--agent`, run that developer agent's `review.task-gates` against its change instead. `--deadline` bounds the run by `review.council-deadline-seconds` and reports a gate stopped for time as not run (`KW-REVIEW-039`) instead of failed; without it nothing changes for CI. It is refused with `--gate` and `--agent` (exit `2`). With `--council` the run detects the review cycle from the recorded review folders (`.agent_scratchpad/<task-id>/review`, found from the `--out` path): in a cycle after the first it prints `cycle: <n> mode: verifier`, the `recheck:` findings and the `rerun:`/`carry:` gates, runs only the `rerun:` gates and writes the `carry:` gates' earlier passing results into the report (`KW-REVIEW-048`); `--full` runs every gate. A recorded cycle counts as prior only when it belongs to this change (`cycle.json`: same branch and base, head an ancestor of `HEAD`); any other is listed as `ignored: <folder> — <reason>` and the run is cycle 1, full. The output starts with `cycle: <n> mode: full\|verifier`, a `next:` line naming the `code-review` skill reference that cycle reads (`references/first-review.md` or `references/verifier-cycle.md`), the absolute `folder:` to write the cycle's files in, any `worktree:` line, the `ignored:` lines and the verifier lines, all printed before the first gate starts, and ends with a one-line `cycle: … ran: … carried: … failed: …` summary, preceded by `evidence: <path>` when `--out` is in a cycle folder: the run then also writes `review-diff.patch`, `evidence.md` (base, head, diff path, changed files with their diff line ranges, every gate's result, the coverage and the `review.coverage` floor) and `duplicates.json` there for the council's seats, and prints a `not-seated:` line for each gate-proven skip (`static-analysis-triage` when every gate that ran passed, `duplicate-implementation` when no duplicate cluster names a changed file) and `after-gates: send <lenses>`. The review folder is read in the git work tree that contains `[path]` (a linked worktree's own `.agent_scratchpad`, never the canonical checkout's); `--out` is recorded as the cycle's folder, and the change's branch, base and head are written to its `cycle.json`. At most `review.parallelism` gates run at once. |
| `review catalogue` | `[PATH]`, `--technology <SLUG>` (repeatable) | Print the catalogue `review:` block for the declared (or named) technologies to stdout, without writing any file. Exit `0` on success (including `no gates shipped for <tech>`), `1` on a configuration failure, `2` for an unknown `--technology`. |
| [`review duplicates`](code-review/README.md#the-review-commands) | `-f\|--format`, `--no-info`, `-c\|--config`, `-o\|--out <PATH>` | Find duplicated symbol bodies from the CodeGraph index. |
| [`review suppressions`](code-review/architecture.md#the-suppression-gate) | `-f\|--format`, `--no-info`, `-c\|--config`, `--base <REF>` | Fail a change that adds a warning suppression without a `reason:` on the same or the immediately preceding added line. History is never re-litigated; an unreadable change fails rather than passing. Added AI-slop scanner ignores and scanner-configuration edits are listed as warnings (`KW-REVIEW-064`), as is an untracked file too large or unreadable to scan (`KW-REVIEW-065`). |
| [`review rules`](code-review/code-skeptic.md#structure-rules) | `-f\|--format`, `--no-info`, `-c\|--config`, `--base <REF>`, `--all`, `--pull-request` | Check the change against the structure rules in `.kyber-weave/review-rules.json` and `.kyber-weave/review-rules.generated.json`. Only a breach that the change adds fails the run; `--all` lists every breach and fails nothing. |
| [`review test-proof`](code-review/code-skeptic.md#proof-that-the-tests-passed) | `-c\|--config`, `--base <REF>`, `--skip-mistakes`, `-- <COMMAND>` | Run the tests with the given command, or `review.skeptic.test-command`, and keep a receipt that they passed on exactly this code. With `deliberate-mistakes`, it then makes small mistakes in the changed lines of a copy and keeps which ones no test noticed. |
| [`review skeptic check`](code-review/code-skeptic.md#what-code-checks) | `-c\|--config`, `--base <REF>`, `--pull-request` | Print what code alone finds in the change. No model runs. |
| [`review skeptic start`](code-review/code-skeptic.md#how-a-review-runs) | `-c\|--config`, `--base <REF>`, `--pull-request`, `--intent <TEXT_OR_FILE>`, `--no-intent` | Start a review: run the same checks, write the workers' assignments, and print a `start:` line for each and the command that comes after them. |
| [`review skeptic next`](code-review/code-skeptic.md#how-a-review-runs) | `<WORK>` instead of `[path]` | Read the workers' answers, and print the next `start:` lines or the report. |
| [`review skeptic tools`](code-review/code-skeptic.md#what-the-workers-can-look-up) | none | Say how often the workers of all reviews on this machine used each lookup, and which ones nobody used. |
| `review migrate-task-gates` | `-c\|--config <PATH>`, `--write` | Rewrite the host's agent-keyed `review.task-gates` entries as `review.technology-gates` entries, so the gates keep running once the agent that wrote them is deleted. The run prints every entry it moves, folds or keeps with the reason, then the change as removed and added lines. Two entries whose gate lists are equal collapse into one technology. An entry stays under its agent key when the shipped map names no technology for its agent, when the host already declares that technology, or when another entry claims the technology with a different gate list — each reported, because an entry left in place still resolves for two minor releases. Without `--write` nothing is written; a rewrite that would not load as a configuration, because it would leave a YAML alias without the entry that defined it, is refused with no byte written. |
| [`review seats`](code-review/architecture.md#modes) | `-f\|--format`, `--no-info`, `-c\|--config`, `--task <ID>`, `--base <REF>`, `--hand-back`, `--full` (a later cycle seats every applicable lens; a person's choice), `--no-decision-model` | The council's first step, in seconds and before any gate: sync the tree's CodeGraph index, open the next cycle folder of `.agent_scratchpad/<task-id>/review` (chosen as `review cycle` chooses it), write `review-diff.patch` and `evidence.md` with the gates marked as running and each changed file's diff line range, and write `packets/<lens>.md` for every seat with its lens charter inside. It prints `cycle:`, `folder:`, `evidence:` and `index:` lines, the `recheck:` lines in a verifier cycle, the `run:` gate command (with `--deadline`), one `not-seated: --not-seated "<lens>=<reason>"` line per lens a catalogue file pattern rules out (`dependency-supply-chain`, `infra-workflow`, `test-infrastructure`, and `correctness` and `test-adequacy` on a documentation-only change), then the `now:` dispatch blocks and the `after-gates:` blocks (`test-adequacy`, `static-analysis-triage`, `duplicate-implementation`), each between `--- seat <lens> agent=<agent> ---` and `--- end ---`. With a decision model configured (`arbiter.provider`), each seated judgement lens is asked `KW-ARB-LENS-001` and a confidently inapplicable one is printed as not seated with `decision model: not applicable (confidence x)`, then one `decision model:` line. Every not-seated lens is recorded in the cycle's `not-seated.json`, which `review verdict` reads, and the output ends with a `next:` line. `--hand-back` adds a `Seat file:` line to every block. Exit `0`; `1` when the config, the prior findings or a file write fails; `2` for an unsafe `--base` or an unusable `--task` |
| [`review cycle`](code-review/architecture.md#modes) | `-f\|--format`, `--no-info`, `-c\|--config`, `--task <ID>`, `--base <REF>` | Report which review cycle `.agent_scratchpad/<task-id>/review` is in (the id in any spelling is lower-cased and matched to the folder; without `--task` the only review folder, or the one named for the current branch, is used and named; several is exit `2` listing them), from its finished cycle folders (those holding the verdict's `findings.json`): `cycle`, `mode: full\|verifier`, the prior `findings:` file, the `recheck:` critical and major findings, the `rerun:` and `carry:` gates, and a last `run:` line (`command` in JSON) with the one `review gates --council --out <folder>/gates.json` command that runs every gate the cycle needs and writes the complete report, as absolute paths (`folder:` is where the next cycle's files go) with `ignored: <folder> — <reason>` for each recorded cycle that does not belong to this change and a `worktree:` line when run from the canonical checkout while a live run works in a worktree. The review folder is read in the git work tree that contains `[path]`. A gate is carried only when it passed and no file changed since the prior cycle's `head` matches its `include` and `applies-when` paths. Reads only; exit `0`, `2` for an id with no letters or digits or an ambiguous choice (`KW-REVIEW-028`). |
| [`review verdict`](code-review/architecture.md#how-the-verdict-is-computed) | `-f\|--format`, `--no-info`, `-c\|--config`, `--seats <DIR>`, `--findings <PATH>` (deprecated, `KW-REVIEW-045`), `--gates <PATH>`, `--drop <ID=REASON>` (repeatable), `--not-seated <LENS=REASON>` (repeatable), `--prior <DIR>`, `--base <REF>`, `--out <PATH>`, `--candidates`, `--task <ID>`, `--no-decision-model` | Compute approve / request-changes from findings and gates. With neither `--seats` nor `--findings` it uses the review's newest cycle folder: its `seats`, its `gates.json`, the not-seated lenses `review seats` and the gate run recorded in its `not-seated.json`, its `findings.json` as `--out` and the cycle before it as `--prior`; `--task` names the review folder when there are several. `--seats` reads one `<lens>.md` per council seat (`reviewer.md` is the reviewer's own seat) and cannot be combined with `--findings`. Every catalogue lens needs a seat file, a `--not-seated` reason, or coverage in `--prior <DIR>/findings.json` (`KW-REVIEW-041`). With `--prior`, a declared blocking gate missing from `--gates` keeps the result of the cycle that last ran it (`KW-REVIEW-048`); the verdict is refused when that gate had not passed or a file matching its inputs changed since (`KW-REVIEW-049`). A `--prior` folder that does not belong to this change (another branch or base, or a head that is not an ancestor of `HEAD`) is refused (`KW-REVIEW-050`); `--out` into a cycle folder records the change in its `cycle.json` when the folder has none. `--drop` removes a finding with a stated reason (`KW-REVIEW-042`). `--out` writes the findings document the verdict was computed from, with per-lens coverage. `--candidates` lists the refutation candidates (`KW-REVIEW-046`) from the seat files saved so far, reports lenses without one as Info, and writes no findings document and prints no verdict. With a decision model configured (`arbiter.provider`), duplicates are merged, minor nitpicks dropped, candidates whose cited code supports the claim left out, and severities noted (`KW-REVIEW-055`); the answers are kept in `decision-model.json` beside the seat folder. `--no-decision-model` asks nothing. A seat's `Budget reached, not examined:` line is reported as `KW-REVIEW-054`. |

`review gates --agent <NAME>` selects the [task gates](code-review/architecture.md#task-gates)
declared for that agent under `review.task-gates` and runs them against the files that agent
changed, instead of running the repository-wide `review.gates`. With `--task` and no `--paths`,
the files are the task's own from the plan in flight, or from this checkout's plan that has moved
into review, plus the test file its Test contract names, and the classes that contract names fill
`{tests}` ahead of the classes mapped from the files (the lookup `docs packet` prints from). The
run prints a `task:` line naming the plan and
files; when no plan here or in another worktree has the task it says why, and the files are the git change as before. Without `--out`, `--task` writes the
report to `.agent_scratchpad/<task>/task-gate.json`, or `task-gate-red.json` with `--red`; a `--fix` run writes it only when
its fix commands changed no task file, because that run is the verification run. Each test
gate and each failed gate is then printed in a few lines: pass or fail, the test totals, each
failing test with the first line of its error (or each compile error), at most 10 items of at most
200 characters, and the path of its full output under `.agent_scratchpad/<task>/logs/`. A test gate
that exits 0 having run no test prints `NO TESTS RAN`, never a pass. In human output it ends with a
`next:` line naming the worker's next step: after `--red`, the passing-run command; after a
`--fix` run whose fix commands changed a task file, the verification run; after a failure, the 3-cycle cap and the escalation lines with
the failing gate's id; after a passing verification run, the completion digest with `STATUS`,
`FILES` and the `TASK_GATE:` line filled in and `TESTS`, `COMMIT`, `REMOTE_HEAD` and `runs` left
as placeholders:

`review gates --agent <NAME> --red` judges a test-first task's failing run, after the worker writes its tests and before it implements, and its report is the one `KW-ARB-MODE-002` looks for beside the later passing report. It passes (`KW-REVIEW-051`) when tests ran and at least one failed, or when every failed gate failed only on missing-symbol compiler errors located in the files the task changed (`--paths`); it fails (`KW-REVIEW-052`, exit `1`) when a gate breaks for any other reason, when a missing symbol is in a file the task did not change, or when every test passed. The missing-symbol codes are data in `RedLanguages` (`src/KyberWeave.Application/Review/RedEvidence.cs`): C# `CS0103`, `CS0117`, `CS0234`, `CS0246`, `CS1061`, `CS0400`, `CS0426`; TypeScript `TS2304`, `TS2305`, `TS2307`, `TS2339`. Another language is one more record there (diagnostic line pattern, code-to-symbol patterns, test-summary reader). Without `--red`, a gate that fails only on missing symbols in files the task did not change adds `KW-REVIEW-053`, the line `NOT VERIFIED: <command> — sibling RED tests reference symbols no task has created yet: <symbols>` for a worker to report.

- `--all` runs all declared repository gates for the current OS unconditionally without
  include path filtering. Combining `--all` with `--agent`, `--base`, `--paths` or `--gate`
  is a client-input error (exit `2`, `KW-REVIEW-028`). Under `--all` a full-suite gate
  refused for lack of `--council` ends the run at once: no gate starts and the command
  exits `1`.
- `--gate <ID>` runs only the gates named, by the id the host declares under `review.gates`.
  It repeats, and a named run written to an existing `--out` report merges into it (its results replace the same gates' earlier ones; the others stay). The named list replaces the declared one before include matching, applicability,
  the full-suite admission rule and the report all read it, so a full-suite gate named without
  `--council` is refused exactly as it would be anywhere else. An id that names no declared
  gate is refused (`KW-REVIEW-028`, exit `1`) rather than reported as zero gates, which a
  reader could take as a pass. Exclusive with `--all` and with `--agent` (both exit `2`);
  combines with `--paths`, `--base` and `--council`.
- `--paths <PATH>` names a changed file, relative to the repository root. The option
  repeats, and one value may list several paths separated by commas. Each segment is
  trimmed; a path named more than once is kept once, in first-seen order. A comma always
  separates, so a file whose name holds a comma cannot be named here: leave `--paths` out and
  let git list the changed files. An empty
  value, a whitespace-only value, or an empty comma segment is refused
  (`KW-REVIEW-028`, exit `2`) before any gate starts. Without `--agent` the paths are
  the council gates' changed set; with `--agent` they are the agent's changed files.
  Without it the changed set is the diff against `--base` plus untracked files
  (`--agent`, default `HEAD`), or the diff from the merge base of `--base` to the
  working tree (council, default `origin/HEAD`). When git cannot list the changes,
  council gates with `include` run unscoped (`KW-REVIEW-034`). When `--paths` named
  files and no gate is admitted to run, the command fails with `KW-REVIEW-066` and
  exit `1` before any gate process starts. When `--out` names an existing report, the
  refusal updates that file through the same writer as a successful run: it drops stale
  results for every gate the caller requested and keeps unrelated results. A run without `--gate`
  requested every admitted gate; when no gate was admitted, it drops every result. Relative paths
  resolve from the invocation directory. A refused `--agent` run with explicit `--paths` clears every
  report path it would write: a custom `--out` (with or without `--task`), and the canonical passing report
  when `--task` names a slug and that path is not the same file as `--out`. Each path gets the same
  `.trust.json` sidecar and empty-report rewrite as a council refusal before the file is trusted again.
  `KW-REVIEW-067` is emitted when the report rewrite fails or the report still shows a stale pass; its hint says
  when the sidecar could not be written either. A sidecar that cannot be written is no error of its own, because
  the rewritten report then shows no stale pass. A retry whose report write fails leaves any earlier refusal state intact.
  A refusal also drops what an earlier one could not. The sidecar is deleted once the report shows no pass it covers
  except those of the run that wrote the report, so running the refused gate again clears it. Delivery,
  `gate.report.agrees`, `review verdict --gates` and the next review cycle treat a present unreadable or refused sidecar
  as untrusted (not absent). For the next cycle a result the sidecar covers counts as not passed, so its gate runs again.
  A run never deletes an unreadable one; remove it by hand after a good run. A symbolic link to a report shares the
  report's sidecar; a hard link does not. When neither sidecar nor report can be updated, consumers fail closed only if a sidecar was written on an
  earlier attempt — there is no other durable invalidation channel. A run whose changed set came from git may
  skip every gate (`KW-REVIEW-026`) and still exit `0`. An `--agent` run whose agent
  resolves no task gates still reports `KW-REVIEW-027`.
- `--base <REF>` is the ref the working tree is diffed against when `--paths` is absent.
- `--task <SLUG>` is substituted for `{task}` in the gate commands. It must be a lookup name:
  lowercase alphanumerics separated by single hyphens. Requires `--agent`.
- `--fix` runs each gate's `fix` command before its verify command. The verify command still
  decides the result. A run whose fix commands changed no task file counts as the verification
  run; one that changed a task file never does. Requires `--agent`.
- `--technology <NAME>` names the technology whose `review.technology-gates` apply when the task is in no
  plan. With `--task` and no `--paths`, the planned task's own technology wins. Requires `--agent`.
- `--task`, `--technology` and `--fix` given without `--agent` are a client-input error (exit `2`).
  `--paths` and `--base` scope the council gates too and are accepted without `--agent`.
- `--council` declares the run to be the review council or CI, the only callers that may run gates marked
  `full-suite: true` (`test`, `ts-test`, `cargo-test`). Without it, when stdin is not a terminal, each
  full-suite gate is not run: it is reported as a refused blocking failure (`KW-REVIEW-033`, severity Error, "a gate never started")
  that names `kyber-weave review gates . --agent <name> --paths <files>` and
  `scripts/fast-loop.sh --class 'KyberWeave.Tests.<Area>*'`. A refusal means "not run here", not a code
  finding. The other gates still run, unless the run is `--all` (see above), and `--agent` task-gate runs
  are unaffected. The command exits `1`.
  A pre-push self-review run never passes `--council`; CI runs the refused gates.
- Three tokens expand in the gate's argv: `{changed}`, which must be a whole argv element and
  becomes one argument per changed file the gate's `include` matches; `{task}`, which may sit
  inside an argument; and `{tests}`, which becomes the fully qualified test classes covering the
  change, resolved from `review.test-map` first and the `<Stem>Tests` naming convention second. A
  change no class covers skips the gate with `KW-REVIEW-026` rather than running a filter over
  nothing. None reaches a shell, and the program (the first element) is always a literal, never a
  token.

### `update` — replace the Release binaries

Owned by [Updating](install.md#updating).

| Verb | Flags | What it does |
|---|---|---|
| [`update`](install.md#updating) | `[version]`, `--release-candidate`, `--no-mcp`, `--no-arbiter`, `--no-kyberdash`, `--no-menubar`, `--no-restart` | Replace the installed CLI and MCP binaries (and an installed `kyber-weave-arbiter`, KyberDash and tray) from a GitHub Release, then hand the post-swap steps to the new binary: restart the KyberDash engine and tray, run the upgrade step of an installed OpenCode or Factory capture plugin (the OpenCode step still upgrades nothing; the Factory step runs `kyberdash kyber capture plugin install --harness factory --preserve --if-installed`), and re-render the arbiter hooks/scripts for global targets registered under `arbiter.global.targets` and registered projects with `arbiter.enabled`, using the new release's hook source (`--no-arbiter` or an absent arbiter skips the re-render). `--no-restart` skips the engine and tray restart. A hidden `--finish-update` option, passed only by the updater, runs those steps in the finishing process; it refuses a version other than its own, `--release-candidate`, and a missing version, and the failure messages and the pinned retry `kyber-weave update <version>` are in [Update](#update). |

### `doctor` — repository documentation tooling

A top-level verb scoped to one repository. It checks the CodeGraph index that `docs drift`
needs, and it proves that the Kyber-Weave docs MCP server answers for that checkout. It does
not diagnose a squad deployment; use [`squad doctor`](kyber-squad/onboarding.md#command-reference)
for that. The `kyberdash` binary has its own `doctor` verb, which reports the health of
KyberDash's store and is unrelated.

| Verb | Flags (beyond `[path]`) | What it does |
|---|---|---|
| [`doctor`](docgraph/mcp-runbook.md#the-live-check-doctor---check) | `[path]`, `--check`, `--provision`, `--ensure`, `--post-checkout`, `--index-timeout <SECONDS>` (default `600`), `--mcp-timeout <SECONDS>` (default `20`), `--json` | Check CodeGraph and the docs MCP server for the git repository that holds `[path]`, and provision or repair the CodeGraph index when asked. `--check`, `--provision`, `--ensure` and `--post-checkout` are mutually exclusive (exit `2`). `--ensure` also installs, refreshes or removes the git post-checkout hook block that indexes new worktrees; `--check` and `--provision` only report it ([runbook](docgraph/mcp-runbook.md#the-worktree-index-hook)). The docs MCP tool [`docs_run_tooling_check_and_repair_code_index`](docgraph/mcp-runbook.md#docs_run_tooling_check_and_repair_code_indexprojectpath) runs `--ensure` for a caller with no shell. |

Mode rule:

- `--check` is always read-only. It detects the `codegraph` binary and the index and runs the
  MCP proof. It never runs `codegraph init`, `codegraph sync` or `codegraph index`.
- `--provision` always provisions: `codegraph init .` when `.codegraph/` is absent,
  `codegraph sync .` otherwise, both at the git root.
- `--ensure` is the one command a worker runs first, in the tree it will work in. It runs
  `sync` (or `init`), restores any tracked file that preparation rewrote — never a file that was
  already dirty — proves the index with one `codegraph explore` call and the docs server with one
  call, and repairs **once** with `codegraph index .` and retries once when a step fails. A
  `sync` that fails only because CodeGraph's own lock is held is retried briefly and then passes
  with a `warning:` message and no repair. It
  reads `stop-on-tool-failure` itself: under the default a failed check exits `1`; under
  `stop-on-tool-failure: false` the same checks are reported as warnings and the exit is `0`,
  except a missing binary, which stays `3`. Its steps and check ids are in the
  [MCP runbook](docgraph/mcp-runbook.md#the-workers-first-command-doctor---ensure).
- A bare run provisions only when stdin is a terminal and `CI` is unset. Otherwise it behaves
  as `--check` and prints `provisioning skipped: non-interactive; rerun with --provision`. The
  hint is suppressed with `--json`, so stdout stays valid JSON.
- `--post-checkout [path]` is the mode the git post-checkout hook runs in the background when a
  new worktree is checked out. People do not run it by hand. It indexes the tree with the guard
  `--ensure` uses, skips the MCP and Copilot probes, and restores only the tracked files
  `codegraph init` writes. It reads `worktree-index-hook` and does nothing when it is `false`.
  The hook's details are in the [MCP runbook](docgraph/mcp-runbook.md#the-worktree-index-hook).

- With Copilot in use, every mode except `--post-checkout` also reports `copilot.large-output-limit`, an advisory check that always passes.
  It warns when `COPILOT_LARGE_OUTPUT_THRESHOLD_BYTES` is unset or below `32000`, and never changes the exit code
  ([runbook](docgraph/mcp-runbook.md#the-copilot-cli-large-output-limit)).
- Every mode except `--post-checkout` also reports `review.gate-programs` when a program the repository's review gates start is missing
  from this machine, or a pinned .NET tool was not restored. It always passes and is absent when nothing is missing
  ([runbook](docgraph/mcp-runbook.md#check-ids)).

Exit codes for `doctor` (the `kyber-weave` binary):

| Exit | Meaning |
|---|---|
| `0` | Every check passed, or `--ensure` ran with `stop-on-tool-failure: false` and only reported failures. `--post-checkout` exits `0` when the index is ready, when the repository has no governed docs, and when `worktree-index-hook: false` is set. A hook warning (`githook.post-checkout`) never changes the exit code. |
| `1` | A check failed: the index failed or timed out, the index lock is busy, `.codegraph/` is damaged or not writable, `--check` found no index, the `--ensure` explore proof still failed after its one repair, or the MCP server did not start, handshake, answer `docs_answer_question_from_repo_documentation` (check id `mcp.docs_explore`, which predates the rename), or answer for this repository. Under `--post-checkout`, the index failed. |
| `2` | A client-input error: two modes at once (`--check`, `--provision`, `--ensure` and `--post-checkout` are exclusive), a non-positive timeout, a path that is not usable or not inside a git repository, or a root that is the home directory. |
| `3` | A prerequisite is missing and installing it needs the user's approval: the `codegraph` executable is not on `PATH`. Nothing is installed, in any mode. |

The failure output contract, the check ids, and the provisioning rules are in the
[MCP runbook](docgraph/mcp-runbook.md#the-live-check-doctor---check).

## `kyberdash` reference

KyberDash's CLI is the shared engine behind its three surfaces. The KyberDash binary is a
**display-agnostic engine plus CLI**: the tray and the web dashboard hold no schedulers or
isolated feature logic, and every job they show is executed here or by `kyberdash web`. See
[KyberDash architecture](dash/architecture.md) for the boundary and the
[KyberDash runbook](dash/runbook.md) to run it.

`--db <path>` (the store file) and `--state-dir <dir>` (default: `KYBERDASH_STATE_DIR`, else `~/.kyberdash`) are shared options:
every command accepts them, except that the `engine` verbs use only `--state-dir`. `web`, `mcp`,
`otel`, `kyber otel`, `menubar`, `engine stop`, `engine verify`, `kyber clean` and `kyber import-history` refuse an option they do not
know with exit `2`. The other commands ignore it.

### Report, dashboard, tray, and diagnostics

Owned by the [KyberDash overview](dash/README.md) and the
[KyberDash adoption guide](dash/onboarding.md).

| Verb | Flags | What it does |
|---|---|---|
| [`report`](dash/README.md) (default) | `--format text\|markdown\|json` (default `text`), `--harness <id>`, `--session <id>`, `--run <id>`, `--limit <n>` (default `5`), `--db <path>` | Print a non-interactive context diagnosis of the store. |
| [`web`](dash/onboarding.md#first-run) | `--port <number>` (default: `KYBER_DASH_PORT`, else the persisted `dashboard.port`, `4747`), `--otlp-port <number>` (default: `KYBER_OTLP_PORT`, else `4318`; when neither is given and `4318` is busy, a free port), `--no-otlp`, `--otlp-only`, `--open` (default), `--no-open`, `--view <path>`, `--db <path>`, `--state-dir <dir>` | Start the engine with the local web dashboard and the OTLP receiver, or attach to the engine that is running. |
| [`mcp`](dash/runbook.md#2j-conversational-analytics-over-mcp-kyberdash-mcp) | `--server-url <url>` (literal loopback, wins), `--state-dir <dir>` (existing receipt), `--db <path>`, `--verbose`, `--timezone <zone>` (`--timezone` is accepted but has no effect today) | Serve the eight read-only analytics tools over MCP stdio; attaches to the running engine, never starts or stops it. |
| [`menubar`](dash/onboarding.md#install-the-tray) | `--force`, `--update`, `--version <version>`, `--quit`, `--launch`, `--running` | Install and launch the macOS/Windows tray; `--update` updates an existing install. `--quit` quits only the tray named in `tray.json` and waits for it to exit; `--launch` starts it; `--running` exits 0 only when exactly one tray process runs. Each prints one line. An unknown option exits 2, and so does joining two of these three, or one of them with an install option. |
| [`engine ensure`](dash/runbook.md) | `--if-running` (required), `--state-dir <dir>` | Replace a live engine of another version with this binary's version. Starts nothing when no engine runs. Prints one line: `engine: not-running`, `engine: attached <version>`, or `engine: replaced <old> -> <new>`; a replacement that reports another version fails with `engine: failed replacement reports <actual>, expected <expected>`. |
| [`engine stop`](dash/runbook.md) | `--state-dir <dir>` | Stop the running engine. Prints `engine: stopped <version>` or `engine: not-running`. It also accepts the `--version` and `--wait` of `engine verify`, which have no effect here, but a `--wait` out of range is still refused. |
| [`engine verify`](dash/runbook.md) | `--version <version>` (required), `--wait <seconds>` (`0` to `600`, default `20`), `--state-dir <dir>` | Check that the engine reports the version, waiting up to the wait. Prints `engine: running <version> (pid <n>)`, `engine: not-running`, `engine: running <actual>, expected <version>`, or `engine: unresponsive`. |
| [`doctor`](dash/runbook.md) | `--json`, `--db <path>` | Print the store's health: its path, record and session counts, the harnesses seen, the circuit breaker state, and the last store rebuild. |

### Canonical telemetry commands (`kyber`)

Owned by the [KyberDash runbook](dash/runbook.md) and
[Telemetry inventory](dash/telemetry-inventory.md).

| Verb | Flags | What it does |
|---|---|---|
| [`kyber otel`](dash/runbook.md#1-starting-the-otlp-ingest-receiver) | `--otlp-port <number>` (default as for `web`), `--db <path>`, `--state-dir <dir>` | Start only the OTLP trace receiver, on loopback, or attach to the engine that is running. It takes the options of `web`, but the ones about the dashboard have no effect here. Their values are still checked: a `--port` that is not a port or an unknown `--view` exits 2. |
| [`kyber capture`](dash/runbook.md#harness-opentelemetry-capture) | — | Print where the receiver runs, and exit `0`. Any word after it other than the two verbs below does the same, so it is not a check that a capture is on. |
| [`kyber capture plugin install`](dash/runbook.md#1c-factory-droid-capture-enable-and-verify) | `--harness opencode\|factory` (required), `--if-installed`, `--preserve`, `--state-dir <dir>`, `--config-dir <dir>` (OpenCode only: its config root, else `$OPENCODE_CONFIG_DIR`, else `~/.config/opencode`) | For `--harness factory`, publish the Kyber-owned marketplace tree under `--state-dir` (else the default state directory) and ask Droid to install `kyberdash-factory@kyberdash` at user scope. `--preserve` keeps a foreign, owner-edited or unreadable tree and exits 0; without it that tree is refused with exit 1. `--if-installed` acts only when Droid's plugin registry reports the plugin installed. A missing `droid` binary, a failed install, or a `droid` timeout exits 1. A tree with no ready receipt is foreign even when its bytes match the current bundle. A ready receipt outranks leftover staging. Incomplete recovery replaces a managed file only when it is absent or matches the staging receipt's prior or expected hash. Install never creates `factory-plugin.json`. For `--harness opencode`, the verb still only reports the plugin path and writes nothing ([issue 696](https://github.com/dpalfery/kyber-weave/issues/696)). `--state-dir` does not move the OpenCode plugin path. |
| [`kyber capture plugin consent`](dash/runbook.md#1c-factory-droid-capture-enable-and-verify) | `--harness factory` (required), `--on`, `--off`, `--state-dir <dir>` | Turn the content consent of the Factory capture on or off, in `factory-plugin.json` in the state directory. The harness name is not checked: any value writes the Factory consent. Exactly one of `--on` and `--off` is required. |
| [`kyber build`](dash/runbook.md#2-derived-projection-rebuilding-kyber-build) | `--db <path>` | Rebuild the derived tables from the stored records. |
| [`kyber antigravity-statusline`](dash/runbook.md) | `--state-dir <dir>` | Record an `agy` status-line payload from stdin. |
| `kyber vacuum` | `--db <path>`, `--json` | Checkpoint and compact the store file. With `--json` it compacts nothing and prints the same report as `doctor --json`. |
| [`otel`](dash/runbook.md#1-starting-the-otlp-ingest-receiver) (top-level alias) | same as `kyber otel` | Backwards-compatible alias for `kyber otel`. |

### Canonical store commands (`dash`)

Owned by the [KyberDash runbook](dash/runbook.md), with configure in the
[KyberDash adoption guide](dash/onboarding.md#configure).

| Verb | Flags | What it does |
|---|---|---|
| [`kyber refresh`](dash/runbook.md#2a-local-harness-source-refresh) | `--db <path>` | Rebuild the derived tables from stored records, as `kyber build` does. It imports nothing. |
| [`kyber clean`](dash/runbook.md#2b-database-clean-kyber-clean) | `--db`, `--state-dir <path>`, `--all`, `--harness <id>` (repeatable), `--reingest-weeks <n>` (max `52`), `--no-reingest`, `--yes` | Wipe a harness scope (or all); re-import only when asked. |
| [`kyber import-history`](dash/runbook.md#2c-import-folder-history-kyber-import-history) | `--db`, `--state-dir <path>`, `--weeks <n>` (default `1`), `--harness <id>` (repeatable) | Import history from local harness folders once. |
| [`kyber settings`](dash/runbook.md#2d-shared-settings-and-pause) | `--db <path>`, `--json` | Print every shared setting and its value. |

## Exit codes

The CLI's exit codes are deliberately not uniform, because the branches carry different
risk. The three rules below mirror the contract in
[`src/KyberWeave.Cli/AGENTS.md`](../src/KyberWeave.Cli/AGENTS.md).

### `kyber-weave`

| Command kind | Non-zero on |
|---|---|
| `validate`, `lint`, `sync-check`, `drift` | any error |
| `scan` | any critical, raised by `--fail-on warning\|error` (case-insensitive) |
| `route` | accuracy below `--min-accuracy` |
| `docs integrity-check` | a finding at or above `--fail-on` (default `none` gates nothing), or a `--base` whose change git cannot read |
| `docs init` | `1` on a scaffold failure or a configuration failure (`KW-CONFIG-001`). MCP wiring findings — missing, differing, unlaunchable, undetectable, declined, or refused — never fail the run |
| `docs mcp-wire` | `0` when every named target was written, already held every declared server and was reported as `nothing to write`, or nothing was named; `1` when any named target was refused or the configuration could not load. A refusal includes a configuration that is a symbolic link, which is refused before it is read, a configuration this process may not inspect, and a receipt that could not be persisted — the record lands before the file, so a write it cannot record is a write it does not make. `--dry-run` exits what the real run would have exited |
| `docs mcp-unwire` | `0` when every named file was restored or deleted, or when no target was named; `1` on any refusal — no receipt record, a file that is gone, a digest that differs from the recorded one, a file that is a symbolic link, or a file this process may not read. A record whose file still holds the pre-write bytes is an interrupted write, not drift, and is reported at `0` |
| `docs mcp-migrate` | `0` for a preview, a completed migration, or nothing to do; `1` when any named target was refused — a target slug the catalog does not know, a configuration that is a symbolic link, one this process may not inspect, a malformed or foreign document, an old and a new entry whose launches differ, or a receipt that could not be persisted. A refusal writes zero bytes to that file and the other named targets still proceed. `--dry-run` exits what the real run would have exited |
| `review verdict` | `0` approve, `1` request-changes |
| `review cycle` | `0`; `1` when the config or the prior `findings.json` is unreadable; `2` for an unusable or ambiguous `--task` |
| `review seats` | `0`; `1` when the config, the prior `findings.json` or a cycle-folder write fails; `2` for an unsafe `--base` or an unusable or ambiguous `--task` |
| `review gates`, `review duplicates` | `1` on report errors, else `0` |
| `review gates` | `--base` and `--paths` are accepted without `--agent`; an unsafe value refuses the run (`KW-REVIEW-028`, exit `1`) before any gate starts. An empty `--paths` value, a whitespace-only value, or an empty comma segment is a client-input error (`KW-REVIEW-028`, exit `2`). When `--paths` named files and no gate is admitted to run, the command fails with `KW-REVIEW-066` and exit `1`. `--all` runs all declared gates unscoped; combining `--all` with `--agent`, `--base`, `--paths` or `--gate` is a client-input error (`KW-REVIEW-028`, exit `2`). `--gate` naming no declared gate, or combining with `--agent`, is a client-input error (`KW-REVIEW-028`); an unknown id exits `1`, a bad combination exits `2`. A full-suite gate refused for lack of `--council` (`KW-REVIEW-033`, a gate that never started) is a blocking failure: exit `1`. Under `--all` that refusal ends the run with no gate started; in a scoped run the other gates still run. A gate whose `requires-paths` entry is absent is also `KW-REVIEW-033`, exitCode `-1`: exit `1` when blocking. |
| `review gates --agent` | `1` on a blocking gate failure, a refused changed set, task slug or token (`KW-REVIEW-028`), or explicit `--paths` that admit no gate (`KW-REVIEW-066`); `2` for `--task`, `--technology`, `--fix` or `--red` without `--agent`, and for an empty `--paths` value or empty comma segment (`KW-REVIEW-028`); else `0` |
| `review catalogue` | `0` on success, `1` on a configuration failure, `2` for an unknown `--technology` |
| [`review suppressions`](code-review/architecture.md#the-suppression-gate) | `0` when every suppression the change added states a reason, or the change adds none; `1` when one does not (`KW-REVIEW-036`) or the change against `--base` could not be read (`KW-REVIEW-037`), because an unreadable change is no evidence either way; `2` for a `--base` ref or a path refused before anything was read (`KW-REVIEW-028`) |
| `review rules` | `1` when the change adds a breach of a `critical` or `major` rule, a rule file cannot be used or the change cannot be read; else `0` |
| `review test-proof` | `0` when the tests ran and passed on code that did not change meanwhile; else `1` |
| `review skeptic check`, `review skeptic start`, `review skeptic next` | `1` when the report holds a critical or major finding, or the review is blocked or incomplete; else `0`, also while workers have to run first |
| `review skeptic tools` | `0` |
| `review migrate-task-gates` | `0` for a preview, a completed migration, or nothing to do; `1` when no configuration is found, when the configuration does not load (`KW-CONFIG-001`), or when the rewrite would not load as a configuration — in each case with no byte written |
| `squad install` | `2` for a non-interactive confirmation failure, `1` for other failures |
| `squad copilot-prompt install`, `squad copilot-prompt uninstall` | `2` for a client-input error (`--flavour` that is not `stable` or `insiders`, no `--yes` with no terminal attached, or no home directory); `1` for a refusal (a foreign `*` entry, a settings file that cannot be read, is not readable JSON or cannot be spliced, or, for `install`, no VS Code user data found) or a failed write, with no file changed by a refusal; `0` otherwise, including a declined confirmation and a `--dry-run` |
| `squad copilot-prompt status` | `2` for a `--flavour` that is not `stable` or `insiders`, or with no home directory; `1` when a settings file cannot be read or is not JSON; else `0` |
| `arbiter install`, `arbiter uninstall` | `2` for a client-input error (missing or unknown `--target`, combining `--global` and `--project` or `--path` without `--project` — `KW-ARB-INSTALL-001`, a keyed provider with no key — `KW-ARB-KEY-001`, an invalid `--provider`, a declined confirmation), `1` for an operational failure (unreadable/unwritable config or state, failed Squad render, failed verification, a receipt that refuses a block claim such as one target claiming one path twice); `0` for success or an idempotent no-op. The codes are the same at both scopes, and at global scope a second block-bearing target is neither a client-input error nor a duplicate: its block is claimed by target beside path, so each target installs and uninstalls on its own (`0`) |
| `squad preset use`, `squad preset clear` | `2` for a client-input error (unknown preset name, missing `--target` with no receipt roster, undeployed global target); `1` when canonical profiles cannot be resolved (checkout, version snapshot, then newest snapshot all missed) or preset validation fails (unknown category/harness key, reported with file path and line) — before any file or state change in dry-run and apply |
| `squad preset show` | `2` for a client-input error (unknown preset name, missing or invalid `--target`); `1` when canonical profiles cannot be resolved or preset validation fails |
| `doctor` | `0` all checks pass; `1` a check failed; `2` a client-input error or a refused root; `3` the `codegraph` prerequisite is missing and installing it needs user approval. Exit `3` is checked before `1`. See [`doctor`](#doctor--repository-documentation-tooling). |
| [`run start`](#run--run-start) | `0` the branch is in place; `1` a configuration failure, an unanswered onboarding setting, or a tool failure while `stop-on-tool-failure` is on; `2` refused input (harness token, type, slug, or an unresolved `--resume` branch or pull request); `3` the `codegraph` prerequisite is missing. Initial argument validation runs before the configuration is loaded, configuration before the onboarding check, and onboarding before the binary is probed, so initial bad input (`2`) outranks configuration and onboarding (`1`), which outrank missing codegraph (`3`); `--resume` validation runs after fetch on the branch resolution path. |
| `run deliver` | `0` the pull request was created or updated; `1` a refusal (`KW-DELIVER-*`) or a configuration failure. |
| [`run integrate`](#run--run-integrate) | `0` the run branch holds the task's commits, already held them, or the task worktree is the run worktree; `1` the lock was held for longer than 120 seconds or git failed without a conflict; `2` refused input (an unresolvable or ambiguous worktree, the canonical checkout as either worktree, different repositories, no branch checked out, or uncommitted tracked changes in either worktree); `3` a conflict, aborted so the run branch is unchanged; `4` the commits are integrated but the scratchpad could not be copied, so `INTEGRATED: <sha>` is printed and the task worktree is left for the caller to remove. |
| `docs onboarding` | `0` the answer is recorded (an answer already holding that value is a no-op at `0`); `2` an answer that is neither `done` nor `declined`, with nothing written; `1` no configuration to edit, or a file that could not be read or written |
| any command with a config failure | `KW-CONFIG-001`, never an unhandled exception |

### Repository scripts

The full-suite refusal now lives in the commands a run goes through, because the watchdog wrapper
(`scripts/proc-guard.sh`) was retired with the Node engine. Two places refuse:

- **`kyber-weave review gates`.** A gate marked `full-suite: true` in `.kyber-weave/kyber-weave.yml`
  is refused unless `--council` is given or stdin is a terminal. A refused gate is reported as a
  blocking failure `KW-REVIEW-033` with exit `1`, and starts nothing. Under `--all`, the run stops at
  once; a scoped run still runs the other gates.
- **`scripts/fast-loop.sh --full` and `--scoped`.** Exit `89` before any build when
  stdin is not a terminal, and print the targeted alternatives. `--class` and `--method` are the
  targeted, unchanged modes.

Exit `89` therefore means "this is a full test-suite run and the caller is not the council or CI"
for `fast-loop.sh`. The full-run definition (launchers, `dotnet test` targets, `--prefix` spellings,
`+toolchain`, ambiguous means full, `sh -c` not parsed) and the remaining limits are in the
[test standard, limits of the guard](standards/test/test.standards.md#limits-of-the-guard).

### `kyberdash`

| Command | Non-zero on |
|---|---|
| `kyber import-history` | `3` when the running engine owns imports; `2` for a usage error or a harness with no local history; `1` when the import failed or a source could not be read |
| `kyber clean` | `3` when the running engine owns the data; `2` for a usage error or without `--yes`; `1` on failure, when part of the scope may be gone |
| `web` | `2` for a non-port `--port` or an unknown `--view`; `1` when the port is refused; `0` when attaching to the already-running engine |
| `mcp` | `0` on clean EOF/SIGTERM shutdown (the engine keeps running); tool-domain errors are in-band (`isError: true`) with stable codes, not exit codes; `2` for an unknown option or a `--server-url` that is not literal loopback |
| `kyber otel`, `otel` | `2` for an unknown option, a value that is not a port, or an unknown `--view`; `1` when the port is refused, or when another engine holds the lock and does not answer; `0` when it attaches to the running engine or is stopped |
| `report` | `2` for an unknown `--format` |
| `kyber`, `kyber capture` | `kyber` alone exits `2`. `kyber capture` exits `0` for any word it does not know. |
| an unknown command | `1`, with `kyberdash: unknown command '<name>'` |
| `engine ensure` | `0` for `not-running`, `attached`, or `replaced`; `1` for `engine: unresponsive` (the endpoint holder never answers, nothing started) or `engine: failed` (including a replacement on the wrong version); `2` without `--if-running` |
| `engine stop` | `0` for `stopped` or `not-running`; `1` for `engine: failed` or `unresponsive`; `2` for an unknown option or a `--wait` that is not a whole number from 0 to 600 |
| `engine verify` | `0` on the version; `1` not running; `3` running another version; `4` unresponsive; `2` for a missing `--version` or a `--wait` that is not a whole number from 0 to 600 |
| `menubar --quit`, `--launch`, `--running` | `0` or `1` with one line; `2` for an unknown option, for two of the three together, or for one of them with `--force`, `--update` or `--version` |
| `kyber capture plugin install` | `0` on a successful Factory install, upgrade, unchanged tree, preserve keep, or `--if-installed` skip, and when OpenCode reports the plugin path; `1` when Factory install fails or strict mode refuses a foreign, edited or unreadable tree; `2` for a missing or unsupported `--harness`, or for `--config-dir` with `factory` |
| `kyber capture plugin consent` | `0` when the consent file was written; `2` for a missing `--harness`, or for both or neither of `--on` and `--off` |

## `install.sh` flags

Owned by [Installing Kyber-Weave](install.md) and
[Distribution and release flow](distribution.md) (maintainer-facing).

| Flag | Environment variable | Notes |
|---|---|---|
| `--version <v>` | `KYBER_WEAVE_VERSION` | Install a specific release. |
| `--prerelease` | `KYBER_WEAVE_PRERELEASE` | Include pre-release versions. |
| `--install-dir <d>` | `KYBER_WEAVE_INSTALL_DIR` | Default `~/.local/bin`. |
| `--no-mcp` | `KYBER_WEAVE_NO_MCP` | CLI only; skip the MCP server. |
| `--no-kyberdash` | `KYBER_WEAVE_NO_KYBERDASH` | CLI and MCP; skip the KyberDash binary. |
| `--with-menubar` | `KYBER_WEAVE_WITH_MENUBAR` | macOS only; install the signed menubar app. |
| `-h`, `--help` | — | Show help. |

`KYBER_WEAVE_RELEASE_ORIGIN` has no flag and is environment-only.

## Related

- [Installing Kyber-Weave](install.md) — the supported install path and its flags
- [Configuration](configuration.md) — the Kyber-Weave config surface
- [KyberDash adoption guide](dash/onboarding.md) — KyberDash install, update, and configure
- [`src/KyberWeave.Cli/AGENTS.md`](../src/KyberWeave.Cli/AGENTS.md) — the by-feature rule this page indexes
